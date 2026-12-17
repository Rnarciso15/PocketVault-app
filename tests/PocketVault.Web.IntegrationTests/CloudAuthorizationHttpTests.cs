// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CloudAuthorizationHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _session = null!;
    private string _sessionB = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private MutableSyntheticCloudEntitlementSource _entitlementSource = null!;
    private readonly string _documentsDirectory = Path.Combine(Path.GetTempPath(), "PocketVault-B1-Documents-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        var created = await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None);
        Assert.True(created.HasValue, "The synthetic active account must receive a SQL-backed Web session.");
        _session = created.Value.Token;
        _entitlementSource = new MutableSyntheticCloudEntitlementSource();
        var sessionB = await auth.CreateSessionAsync(_accounts.AccountB, CancellationToken.None);
        Assert.True(sessionB.HasValue, "The active synthetic account B must receive a Web session.");
        _sessionB = sessionB.Value.Token;

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", _accounts.VaultA.ToString("D"));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["Vault:DocumentsPath"] = _documentsDirectory,
                ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D"),
                ["PocketVault:ExtensionAuth:ClientId"] = "extension-test",
                ["PocketVault:ExtensionAuth:ExtensionId"] = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                ["PocketVault:ExtensionAuth:RedirectUris:0"] = "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.chromiumapp.org/",
                ["PocketVault:ExtensionAuth:Scopes:0"] = "vault.read",
                ["PocketVault:ExtensionAuth:CorsOrigins:0"] = "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(_entitlementSource);
            });
        });
    }

    [Fact]
    public async Task Cloud_record_reads_require_active_entitlement_and_all_source_states_fail_closed()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultA:D}/records/entries");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");

        foreach (var status in new[] { CloudEntitlementStatus.Expired, CloudEntitlementStatus.Revoked,
                     CloudEntitlementStatus.Unknown, CloudEntitlementStatus.Unavailable })
        {
            _entitlementSource.Status = status;
            using var denied = await client.SendAsync(Clone(request));
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("no-store", Assert.Single(denied.Headers.GetValues("Cache-Control")));
        }

        _entitlementSource.ReturnNull = true;
        using (var nullState = await client.SendAsync(Clone(request)))
            Assert.Equal(HttpStatusCode.Forbidden, nullState.StatusCode);
        _entitlementSource.ReturnNull = false;
        _entitlementSource.ReturnActiveWithoutEntitlement = true;
        _entitlementSource.Status = CloudEntitlementStatus.Active;
        using (var missingEntitlement = await client.SendAsync(Clone(request)))
            Assert.Equal(HttpStatusCode.Forbidden, missingEntitlement.StatusCode);
        _entitlementSource.ReturnActiveWithoutEntitlement = false;
        _entitlementSource.ReturnExpiredActiveEntitlement = true;
        using (var expiredPeriod = await client.SendAsync(Clone(request)))
            Assert.Equal(HttpStatusCode.Forbidden, expiredPeriod.StatusCode);
        _entitlementSource.ReturnExpiredActiveEntitlement = false;
        _entitlementSource.Throw = true;
        using (var sourceFailure = await client.SendAsync(Clone(request)))
            Assert.Equal(HttpStatusCode.Forbidden, sourceFailure.StatusCode);
        _entitlementSource.Throw = false;
        _entitlementSource.Status = CloudEntitlementStatus.Active;
        var callsBeforeAllowed = _entitlementSource.CallCount;
        using var allowed = await client.SendAsync(Clone(request));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal("no-store", Assert.Single(allowed.Headers.GetValues("Cache-Control")));
        Assert.Equal(callsBeforeAllowed + 1, _entitlementSource.CallCount);
    }

    [Fact]
    public async Task Denied_record_sync_and_document_writes_leave_disposable_sql_unchanged()
    {
        Assert.Equal(_accounts.VaultA.ToString("D"), _factory.Services.GetRequiredService<IConfiguration>()
            ["PocketVault:WebAuthn:InitialVaultId"]);
        var desktop = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var desktopToken = await desktop.CreateAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(),
            "Synthetic B1 writer", CancellationToken.None);
        Assert.True(desktopToken.HasValue);
        var before = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture);
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var contentId = Guid.NewGuid();
        var denied = new List<HttpResponseMessage>();

        denied.Add(await SendDesktopAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries",
            new { recordId = Guid.NewGuid(), revision = "1", envelope = "AQ" }, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}",
            new { expectedRevision = "1", revision = "2", envelope = "Ag" }, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Delete,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{_accounts.RecordA:D}",
            new { expectedRevision = "1", revision = "2" }, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/sync-snapshots", null, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}",
            new { totalChunks = 1, totalContentBytes = 1 }, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", new byte[] { 1 }, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/commit",
            new { header = "AQ" }, desktopToken.Value.Token));
        denied.Add(await SendDesktopAsync(client, HttpMethod.Delete,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", null, desktopToken.Value.Token));

        try
        {
            Assert.All(denied, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
            Assert.All(denied, response => Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control"))));
            Assert.Equal(before, await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture));
            Assert.False(Directory.Exists(_documentsDirectory));
        }
        finally
        {
            foreach (var response in denied) response.Dispose();
            await desktop.RevokeAsync(_accounts.AccountA, desktopToken.Value.Session.ClientId, CancellationToken.None);
        }
    }

    private static Task<HttpResponseMessage> SendDesktopAsync(HttpClient client, HttpMethod method, string path,
        object? body, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        if (body is byte[] bytes) request.Content = new ByteArrayContent(bytes);
        else if (body is not null) request.Content = System.Net.Http.Json.JsonContent.Create(body);
        return client.SendAsync(request);
    }

    private static HttpRequestMessage Clone(HttpRequestMessage source)
    {
        var clone = new HttpRequestMessage(source.Method, source.RequestUri);
        foreach (var header in source.Headers) clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return clone;
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        if (Directory.Exists(_documentsDirectory)) Directory.Delete(_documentsDirectory, recursive: true);
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Owner_without_cloud_entitlement_is_denied_from_cloud_records()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultA:D}/records/entries");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(1, _entitlementSource.CallCount);
    }

    [Fact]
    public async Task Disabled_account_session_is_rejected_before_entitlement_or_snapshot_access()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE accounts SET status=2 WHERE account_id=@account;";
            command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountA;
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultA:D}/records/entries");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _entitlementSource.CallCount);
    }

    [Fact]
    public async Task Cloud_entitlement_is_scoped_to_the_authenticated_account_and_vault_membership()
    {
        _entitlementSource.EntitledAccountId = _accounts.AccountA;
        _entitlementSource.Status = CloudEntitlementStatus.Active;
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var accountARequest = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultA:D}/records/entries");
        accountARequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var accountAResponse = await client.SendAsync(accountARequest);
        Assert.Equal(HttpStatusCode.OK, accountAResponse.StatusCode);

        using var accountBRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultB:D}/records/entries");
        accountBRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionB}");
        using var accountBResponse = await client.SendAsync(accountBRequest);
        Assert.Equal(HttpStatusCode.Forbidden, accountBResponse.StatusCode);

        var callsBeforeCrossVault = _entitlementSource.CallCount;
        using var crossVaultRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultB:D}/records/entries");
        crossVaultRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var crossVaultResponse = await client.SendAsync(crossVaultRequest);
        Assert.Equal(HttpStatusCode.NotFound, crossVaultResponse.StatusCode);
        Assert.Equal(callsBeforeCrossVault, _entitlementSource.CallCount);
    }

    [Fact]
    public async Task Extension_bearer_requires_a_valid_account_scoped_cloud_entitlement()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var deniedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/account/vaults");
        deniedRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accounts.ExtensionTokenA);
        using var denied = await client.SendAsync(deniedRequest);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        _entitlementSource.EntitledAccountId = _accounts.AccountA;
        _entitlementSource.Status = CloudEntitlementStatus.Active;
        using var allowedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/account/vaults");
        allowedRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accounts.ExtensionTokenA);
        using var allowed = await client.SendAsync(allowedRequest);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Legacy_initialize_route_requires_account_ownership_and_active_cloud_entitlement()
    {
        Assert.Equal(_accounts.VaultA.ToString("D"), _factory.Services.GetRequiredService<IConfiguration>()
            ["PocketVault:WebAuthn:InitialVaultId"]);
        Assert.True(await _factory.Services.GetRequiredService<IAuthStore>()
            .HasOwnerAccessAsync(_accounts.AccountA, _accounts.VaultA, CancellationToken.None));
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        using var anonymous = await client.GetAsync("/api/vault/initialize");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        foreach (var status in new[] { CloudEntitlementStatus.Expired, CloudEntitlementStatus.Revoked, CloudEntitlementStatus.Unavailable })
        {
            _entitlementSource.Status = status;
            using var deniedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/vault/initialize");
            deniedRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
            using var denied = await client.SendAsync(deniedRequest);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.True(_entitlementSource.CallCount > 0);
            Assert.Equal("no-store", Assert.Single(denied.Headers.GetValues("Cache-Control")));
        }

        _entitlementSource.Status = CloudEntitlementStatus.Active;
        _entitlementSource.EntitledAccountId = _accounts.AccountA;
        // ADR-0078: a rota sem identificador serve o cofre da própria conta. A conta B nunca chega ao cofre A: resolve o cofre B
        // e fica sujeita ao seu próprio direito Cloud (aqui só a conta A o tem).
        using var wrongOwnerRequest = new HttpRequestMessage(HttpMethod.Get, "/api/vault/initialize");
        wrongOwnerRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionB}");
        using var wrongOwner = await client.SendAsync(wrongOwnerRequest);
        Assert.Equal(HttpStatusCode.Forbidden, wrongOwner.StatusCode);
        _entitlementSource.EntitledAccountId = _accounts.AccountB;
        using var ownVaultRequest = new HttpRequestMessage(HttpMethod.Get, "/api/vault/initialize");
        ownVaultRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_sessionB}");
        using var ownVault = await client.SendAsync(ownVaultRequest);
        Assert.Equal(HttpStatusCode.Conflict, ownVault.StatusCode); // cofre B já inicializado: nunca o A
        _entitlementSource.EntitledAccountId = _accounts.AccountA;

        using var allowedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/vault/initialize");
        allowedRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var allowed = await client.SendAsync(allowedRequest);
        Assert.Equal(HttpStatusCode.Conflict, allowed.StatusCode); // Cabeçalho/dados já existem na fixture.
        Assert.Equal("no-store", Assert.Single(allowed.Headers.GetValues("Cache-Control")));
    }

    [Fact]
    public async Task Legacy_initialize_post_checks_entitlement_and_rejects_a_tampered_vault_id()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        var antiforgery = await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        var requestToken = antiforgery.GetProperty("requestToken").GetString()!;

        _entitlementSource.Status = CloudEntitlementStatus.Unknown;
        using (var deniedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/vault/initialize") { Content = JsonContent.Create(InitializationRequest(_accounts.VaultA)) })
        {
            deniedRequest.Headers.Add("RequestVerificationToken", requestToken);
            using var denied = await client.SendAsync(deniedRequest);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        _entitlementSource.Status = CloudEntitlementStatus.Active;
        _entitlementSource.EntitledAccountId = _accounts.AccountA;
        var before = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture);
        using var tamperedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/vault/initialize")
        {
            Content = JsonContent.Create(InitializationRequest(_accounts.VaultB))
        };
        tamperedRequest.Headers.Add("RequestVerificationToken", requestToken);
        using var tampered = await client.SendAsync(tamperedRequest);
        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        Assert.Equal(before, await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture));
        Assert.Equal("no-store", Assert.Single(tampered.Headers.GetValues("Cache-Control")));
    }

    private static object InitializationRequest(Guid vaultId) => new
    {
        formatVersion = (byte)2,
        schemaVersion = 1u,
        vaultId = Base64UrlBigEndian(vaultId),
        kdfAlgorithm = (byte)1,
        kdfMemoryKiB = 262_144,
        kdfIterations = 3,
        kdfParallelism = 4,
        salt = Base64Url(new byte[16]),
        vaultKeyId = Base64UrlBigEndian(Guid.NewGuid()),
        wrappedVaultKey = Base64Url(new byte[126])
    };

    private static string Base64UrlBigEndian(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Base64Url(bytes.ToArray());
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

}
