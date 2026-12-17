// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountIsolationHttpTests : IAsyncLifetime
{
    private const string ExtensionId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ExtensionClient = "extension-test";
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _sessionA = null!;
    private string _sessionB = null!;
    private string _desktopA = null!;
    private string _desktopB = null!;
    private Guid _desktopClientA;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        _sessionA = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _sessionB = (await auth.CreateSessionAsync(_accounts.AccountB, CancellationToken.None))!.Value.Token;
        var desktop = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        _desktopClientA = Guid.NewGuid();
        _desktopA = (await desktop.CreateAsync(_accounts.AccountA, _accounts.VaultA, _desktopClientA, "Synthetic A", CancellationToken.None))!.Value.Token;
        _desktopB = (await desktop.CreateAsync(_accounts.AccountB, _accounts.VaultB, Guid.NewGuid(), "Synthetic B", CancellationToken.None))!.Value.Token;

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D"),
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
                services.RemoveAll<ExtensionAuthOptions>();
                services.AddSingleton(new ExtensionAuthOptions
                {
                    ClientId = ExtensionClient,
                    ExtensionId = ExtensionId,
                    RedirectUris = [$"https://{ExtensionId}.chromiumapp.org/"],
                    Scopes = ["vault.read"],
                    CorsOrigins = [$"chrome-extension://{ExtensionId}"]
                });
            });
        });
        var provider = _factory.Services.GetRequiredService<SqlServerConnectionProvider>();
        Assert.Equal(_fixture.Target.DataSource, new SqlConnectionStringBuilder(provider.ConnectionString).DataSource);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task AccountA_cannot_read_accountB_records_documents_changes_or_sync_snapshot()
    {
        using var client = _factory.CreateClient();
        using var records = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/records/entries/{_accounts.RecordB:D}", _sessionA);
        using var list = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/records/entries", _sessionA);
        using var document = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/documents/{_accounts.DocumentB:D}", _sessionA);
        using var chunk = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/documents/{_accounts.DocumentB:D}/chunks/0", _sessionA);
        using var changes = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/changes", _sessionA);
        using var snapshot = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/sync-snapshots/{_accounts.SnapshotB:D}", _sessionA);

        Assert.All(new[] { records, list, document, chunk, changes, snapshot }, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        using var own = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultB:D}/records/entries/{_accounts.RecordB:D}", _sessionB);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var ownBody = await own.Content.ReadAsStringAsync();
        Assert.Contains(Convert.ToBase64String(Enumerable.Repeat((byte)25, 32).ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_'), ownBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Desktop_and_extension_credentials_remain_scoped_and_incompatible()
    {
        using var client = _factory.CreateClient();
        using var desktopCrossVault = await SendBearerAsync(client, $"/api/vaults/{_accounts.VaultB:D}/records/entries", _desktopA);
        using var mixedCredentials = await SendCookieAndBearerAsync(client, $"/api/vaults/{_accounts.VaultA:D}/records/entries", _sessionA, _desktopB);
        using var extensionVaults = await SendBearerAsync(client, "/api/account/vaults", _accounts.ExtensionTokenA);
        using var extensionHeader = await SendBearerAsync(client, $"/api/vaults/{_accounts.VaultB:D}/header", _accounts.ExtensionTokenA);
        using var extensionRecords = await SendBearerAsync(client, $"/api/vaults/{_accounts.VaultA:D}/records/entries", _accounts.ExtensionTokenA);

        Assert.Equal(HttpStatusCode.NotFound, desktopCrossVault.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, mixedCredentials.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extensionVaults.StatusCode);
        var list = await extensionVaults.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, list.GetProperty("vaults").GetArrayLength());
        Assert.Equal(_accounts.VaultA.ToString("D"), list.GetProperty("vaults")[0].GetString());
        Assert.Equal(HttpStatusCode.NotFound, extensionHeader.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, extensionRecords.StatusCode);
    }

    [Fact]
    public async Task AccountA_cannot_mutate_accountB_records_or_sync_snapshot()
    {
        using var client = _factory.CreateClient();
        var recordsBefore = await CountVaultRowsAsync("encrypted_vault_records", _accounts.VaultB);
        var snapshotsBefore = await CountVaultRowsAsync("vault_sync_snapshots", _accounts.VaultB);
        var (token, antiforgeryCookie) = await GetAntiforgeryAsync(client, _sessionA);

        using var recordRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/vaults/{_accounts.VaultB:D}/records/entries")
        {
            Content = JsonContent.Create(new { recordId = Guid.NewGuid(), revision = "1", envelope = Convert.ToBase64String([1, 2, 3]) })
        };
        recordRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionA}; {antiforgeryCookie}");
        recordRequest.Headers.Add("RequestVerificationToken", token);
        using var recordResponse = await client.SendAsync(recordRequest);

        using var snapshotRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/vaults/{_accounts.VaultB:D}/sync-snapshots");
        snapshotRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionA}; {antiforgeryCookie}");
        snapshotRequest.Headers.Add("RequestVerificationToken", token);
        using var snapshotResponse = await client.SendAsync(snapshotRequest);

        Assert.Equal(HttpStatusCode.NotFound, recordResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, snapshotResponse.StatusCode);
        Assert.Equal(recordsBefore, await CountVaultRowsAsync("encrypted_vault_records", _accounts.VaultB));
        Assert.Equal(snapshotsBefore, await CountVaultRowsAsync("vault_sync_snapshots", _accounts.VaultB));
    }

    [Fact]
    public async Task Revoked_session_desktop_client_and_extension_grant_stop_authorizing_requests()
    {
        using var client = _factory.CreateClient();
        using var sessionBefore = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries", _sessionA);
        using var desktopBefore = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries", _desktopA);
        using var extensionBefore = await SendBearerAsync(client, "/api/account/vaults", _accounts.ExtensionTokenA);
        Assert.Equal(HttpStatusCode.OK, sessionBefore.StatusCode);
        Assert.Equal(HttpStatusCode.OK, desktopBefore.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extensionBefore.StatusCode);

        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        await auth.RevokeSessionAsync(_sessionA, CancellationToken.None);
        Assert.True(await auth.ResolveSessionAsync(_sessionA, CancellationToken.None) is null);

        var desktopStore = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        Assert.True(await desktopStore.RevokeAsync(_accounts.AccountA, _desktopClientA, CancellationToken.None));

        var extensionStore = new SqlServerExtensionAuthStore(_fixture.ConnectionString);
        Assert.True(await extensionStore.RevokeGrantAsync(_accounts.ExtensionGrantA, _accounts.AccountA, CancellationToken.None));

        using var sessionAfter = await SendCookieAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries", _sessionA);
        using var desktopAfter = await SendBearerAsync(client,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries", _desktopA);
        using var extensionAfter = await SendBearerAsync(client, "/api/account/vaults", _accounts.ExtensionTokenA);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionAfter.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, desktopAfter.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, extensionAfter.StatusCode);
    }

    private static Task<HttpResponseMessage> SendCookieAsync(HttpClient client, HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={token}");
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SendBearerAsync(HttpClient client, string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SendCookieAndBearerAsync(HttpClient client, string path, string cookie, string bearer)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={cookie}");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        return client.SendAsync(request);
    }

    private async Task<(string RequestToken, string AntiforgeryCookie)> GetAntiforgeryAsync(HttpClient client, string session)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={session}");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];
        return (json.GetProperty("requestToken").GetString()!, cookie);
    }

    private async Task<int> CountVaultRowsAsync(string table, Guid vaultId)
    {
        if (table is not ("encrypted_vault_records" or "vault_sync_snapshots")) throw new ArgumentOutOfRangeException(nameof(table));
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE vault_id=@vault;";
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = vaultId;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
