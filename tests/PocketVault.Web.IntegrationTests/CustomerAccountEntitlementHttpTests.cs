// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountEntitlementHttpTests : IAsyncLifetime
{
    private const string ExtensionId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ExtensionClient = "extension-test";
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _sessionA = null!;
    private string _desktopA = null!;
    private SyntheticMutableCloudEntitlementSource _entitlements = null!;
    private SyntheticCloudQuotaReservationStore _quota = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        _sessionA = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        var desktop = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        _desktopA = (await desktop.CreateAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(), "Synthetic entitlement test", CancellationToken.None))!.Value.Token;
        _entitlements = new SyntheticMutableCloudEntitlementSource();
        _quota = new SyntheticCloudQuotaReservationStore();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                    ["Vault:WritesEnabled"] = "true",
                    ["PocketVault:ExtensionAuth:ClientId"] = ExtensionClient,
                    ["PocketVault:ExtensionAuth:ExtensionId"] = ExtensionId,
                    ["PocketVault:ExtensionAuth:RedirectUris:0"] = $"https://{ExtensionId}.chromiumapp.org/",
                    ["PocketVault:ExtensionAuth:Scopes:0"] = "vault.read",
                    ["PocketVault:ExtensionAuth:CorsOrigins:0"] = $"chrome-extension://{ExtensionId}"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(_entitlements);
                services.RemoveAll<ICloudQuotaReservationStore>();
                services.AddSingleton<ICloudQuotaReservationStore>(_quota);
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(new SyntheticSnapshotReader(_accounts.VaultA));
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Account_without_cloud_entitlement_cannot_read_cloud_records()
    {
        using var client = _factory.CreateClient();
        var snapshotsBefore = await CountSnapshotsAsync();
        using var response = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}", _sessionA);
        using var write = await SendWebSnapshotAsync(client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(snapshotsBefore, await CountSnapshotsAsync());
    }

    [Fact]
    public async Task Quota_rejection_does_not_begin_a_document_upload()
    {
        _entitlements.Set(_accounts.AccountA, ActiveState());
        _quota.AllowReservations = false;
        using var client = _factory.CreateClient();
        var contentId = Guid.NewGuid();
        using var antiforgeryRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        antiforgeryRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionA}");
        using var antiforgeryResponse = await client.SendAsync(antiforgeryRequest);
        antiforgeryResponse.EnsureSuccessStatusCode();
        var antiforgeryJson = await antiforgeryResponse.Content.ReadFromJsonAsync<JsonElement>();
        var antiforgeryCookie = Assert.Single(antiforgeryResponse.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}")
        {
            Content = JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 })
        };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionA}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", antiforgeryJson.GetProperty("requestToken").GetString());
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, await CountDocumentContentsAsync(contentId));
    }

    [Fact]
    public async Task Active_cloud_entitlement_allows_member_access()
    {
        _entitlements.Set(_accounts.AccountA, ActiveState());
        using var client = _factory.CreateClient();

        using var web = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}", _sessionA);
        using var desktop = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/changes", _desktopA);
        using var extension = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/header", _accounts.ExtensionTokenA);
        using var replica = await SendCookieAsync(client, $"/api/vaults/{_accounts.VaultA:D}/replica", _sessionA);
        using var initialization = await SendCookieAsync(client, $"/api/vaults/{_accounts.VaultA:D}/initialize", _sessionA);

        Assert.Equal(HttpStatusCode.OK, web.StatusCode);
        Assert.Equal(HttpStatusCode.OK, desktop.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extension.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replica.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, initialization.StatusCode);
    }

    [Fact]
    public async Task Expired_entitlement_denies_all_cloud_operations()
    {
        _entitlements.Set(_accounts.AccountA, new EntitlementState(false,
            new CloudSubscriptionPeriod(DateTimeOffset.UtcNow.AddDays(-40), DateTimeOffset.UtcNow.AddDays(-1)), 5_000_000_000));
        using var client = _factory.CreateClient();

        using var webRead = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}", _sessionA);
        using var desktopSync = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/changes", _desktopA);
        using var extension = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/header", _accounts.ExtensionTokenA);
        using var documentMetadata = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{_accounts.DocumentA:D}", _sessionA);
        using var replica = await SendCookieAsync(client, $"/api/vaults/{_accounts.VaultA:D}/replica", _sessionA);
        using var initialize = await SendCookieAsync(client, $"/api/vaults/{_accounts.VaultA:D}/initialize", _sessionA);
        using var webSync = await SendWebSnapshotAsync(client);

        Assert.Equal(HttpStatusCode.Forbidden, webRead.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, desktopSync.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, extension.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, documentMetadata.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, replica.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, initialize.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, webSync.StatusCode);
    }

    [Fact]
    public async Task Entitlement_revocation_blocks_already_issued_credentials()
    {
        _entitlements.Set(_accounts.AccountA, ActiveState());
        using var client = _factory.CreateClient();
        using var webBefore = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}", _sessionA);
        using var desktopBefore = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/changes", _desktopA);
        using var extensionBefore = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/header", _accounts.ExtensionTokenA);
        Assert.All(new[] { webBefore, desktopBefore, extensionBefore }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));

        _entitlements.Set(_accounts.AccountA, null);
        using var webAfter = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}", _sessionA);
        using var desktopAfter = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/changes", _desktopA);
        using var extensionAfter = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/header", _accounts.ExtensionTokenA);
        Assert.All(new[] { webAfter, desktopAfter, extensionAfter }, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
    }

    [Fact]
    public async Task Entitlement_source_failure_fails_closed_without_leaking_details()
    {
        _entitlements.Failure = new InvalidOperationException("synthetic-entitlement-source-detail");
        using var client = _factory.CreateClient();
        using var response = await SendCookieAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}", _sessionA);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("synthetic-entitlement-source-detail", body, StringComparison.Ordinal);
    }

    private static EntitlementState ActiveState()
    {
        var now = DateTimeOffset.UtcNow;
        return new EntitlementState(false, new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), 5_000_000_000);
    }

    private async Task<HttpResponseMessage> SendWebSnapshotAsync(HttpClient client)
    {
        using var antiforgeryRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        antiforgeryRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionA}");
        using var antiforgeryResponse = await client.SendAsync(antiforgeryRequest);
        antiforgeryResponse.EnsureSuccessStatusCode();
        var json = await antiforgeryResponse.Content.ReadFromJsonAsync<JsonElement>();
        var antiforgeryCookie = Assert.Single(antiforgeryResponse.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/vaults/{_accounts.VaultA:D}/sync-snapshots");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionA}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", json.GetProperty("requestToken").GetString());
        return await client.SendAsync(request);
    }

    private async Task<int> CountSnapshotsAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM vault_sync_snapshots WHERE vault_id=@vault;";
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.VaultA;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<int> CountRecordsAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM encrypted_vault_records WHERE vault_id=@vault;";
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.VaultA;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<int> CountDocumentContentsAsync(Guid contentId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_contents WHERE vault_id=@vault AND content_id=@content;";
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.VaultA;
        command.Parameters.Add("@content", System.Data.SqlDbType.UniqueIdentifier).Value = contentId;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<HttpResponseMessage> SendCookieAsync(HttpClient client, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={token}");
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendBearerAsync(HttpClient client, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private sealed class SyntheticMutableCloudEntitlementSource : ICloudEntitlementSource
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, EntitlementState> _states = new();
        public Exception? Failure { get; set; }

        public void Set(Guid accountId, EntitlementState? state)
        {
            if (state is null) _states.TryRemove(accountId, out _);
            else _states[accountId] = state;
        }

        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            if (Failure is not null) throw Failure;
            _states.TryGetValue(accountId, out var state);
            return Task.FromResult<CloudEntitlementSnapshot?>(state is null ? null : new CloudEntitlementSnapshot(CloudEntitlementStatus.Active, state));
        }
    }

    private sealed class SyntheticSnapshotReader(Guid vaultId) : IEncryptedVaultSnapshotReader
    {
        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid requestedVaultId, CancellationToken cancellationToken = default)
        {
            if (requestedVaultId != vaultId) throw new EncryptedVaultReplicaUnavailableException();
            var header = new EncryptedVaultHeader(2, 1, vaultId, 1, 262_144, 3, 4,
                new byte[16], Guid.NewGuid(), new byte[126]);
            return Task.FromResult(new EncryptedVaultReplicaSnapshot(2, header,
                [new EncryptedVaultEntry(Guid.NewGuid(), [1, 2, 3])], []));
        }
    }
}
