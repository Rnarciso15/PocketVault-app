// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Core.Accounts;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerRuntimeCloudSyncTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly SqlServerDisposableFixture _emptyFixture = new();
    private readonly string _documentsPath = Path.Combine(Path.GetTempPath(), "PocketVaultRuntimeSql_" + Guid.NewGuid().ToString("N"));
    private SqlServerRuntimePrincipal _runtime = null!;
    private CustomerAccountPair _accounts = null!;
    private WebApplicationFactory<Program>? _factory;
    private string _session = null!;
    private string _raceSession = null!;
    private string _staleSession = null!;
    private string _desktopToken = null!;
    private string _staleDesktopToken = null!;
    private Guid _desktopClientId;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _emptyFixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);

        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        _session = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _raceSession = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _staleSession = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;

        var desktop = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        _desktopClientId = Guid.NewGuid();
        _desktopToken = (await desktop.CreateAsync(_accounts.AccountA, _accounts.VaultA, _desktopClientId,
            "Synthetic restricted runtime", CancellationToken.None))!.Value.Token;
        _staleDesktopToken = (await desktop.CreateAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(),
            "Synthetic stale proof", CancellationToken.None))!.Value.Token;

        _runtime = await SqlServerRuntimePrincipal.CreateAsync(_fixture, _emptyFixture);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        if (Directory.Exists(_documentsPath)) Directory.Delete(_documentsPath, recursive: true);
        await _runtime.DisposeAsync();
        await _emptyFixture.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Restricted_runtime_sql_identity_serves_cloud_sync_without_schema_or_cross_scope_privileges()
    {
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_runtime.ForDatabase(_fixture)));
        var deniedBeforeGrant = await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true));
        Assert.Contains("SQL Server schema", deniedBeforeGrant.Message, StringComparison.Ordinal);

        var migrationFailure = await Record.ExceptionAsync(() => new SqlServerAuthSchemaMigrator(
            new SqlServerConnectionProvider(_runtime.ForDatabase(_emptyFixture))).MigrateAsync());
        Assert.IsType<SqlException>(migrationFailure);
        await using (var empty = await SqlServerTestConnection.OpenAsync(_emptyFixture))
        {
            await using var tables = empty.CreateCommand();
            tables.CommandText = "SELECT COUNT(*) FROM sys.tables;";
            Assert.Equal(0, Convert.ToInt32(await tables.ExecuteScalarAsync()));
        }

        await _runtime.GrantCombinedRuntimePermissionsAsync();
        await using (var lease = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true))
            Assert.True(lease.IsHealthy);

        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "UPDATE dbo.desktop_clients SET account_id=account_id WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "UPDATE dbo.web_sessions SET account_id=account_id WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "UPDATE dbo.transactional_email_outbox SET message_id=message_id WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "UPDATE dbo.admin_principals SET password_hash=password_hash WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "DELETE FROM dbo.admin_principals WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "ALTER TABLE dbo.accounts ADD runtime_probe int NULL;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), $"GRANT SELECT ON dbo.admin_principals TO [{_runtime.RoleName}];");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase("master"), $"CREATE DATABASE [{_runtime.ProbeDatabaseName}];");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase("master"), $"DROP DATABASE [{_emptyFixture.DatabaseName}];");

        await VerifyRuntimeSqlIdentityAsync();
        await StartHostAsync();
        using var client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using (var ownRecords = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _session))
            Assert.Equal(HttpStatusCode.OK, ownRecords.StatusCode);
        using (var otherAccount = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultB:D}/records/entries", _session))
            Assert.Equal(HttpStatusCode.NotFound, otherAccount.StatusCode);
        using (var desktopRecords = await SendBearerAsync(client,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _desktopToken))
            Assert.Equal(HttpStatusCode.OK, desktopRecords.StatusCode);
        using (var desktopCrossVault = await SendBearerAsync(client,
                   $"/api/vaults/{_accounts.VaultB:D}/records/entries", _desktopToken))
            Assert.Equal(HttpStatusCode.NotFound, desktopCrossVault.StatusCode);
        using (var extensionRecords = await SendBearerAsync(client,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _accounts.ExtensionTokenA))
            Assert.Equal(HttpStatusCode.Unauthorized, extensionRecords.StatusCode);
        using (var extensionVaults = await SendBearerAsync(client, "/api/account/vaults", _accounts.ExtensionTokenA))
            Assert.Equal(HttpStatusCode.OK, extensionVaults.StatusCode);

        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var deviceRequest = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('q', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic restricted runtime device");
        var deviceAuth = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_runtime.ForDatabase(_fixture)));
        var deviceCode = Assert.IsType<string>(await deviceAuth.IssueCodeAsync(_accounts.AccountA, _session, deviceRequest, CancellationToken.None));
        var accountToken = Assert.IsType<DesktopAccountToken>(await deviceAuth.ExchangeCodeAsync(deviceCode, deviceRequest.ClientId,
            deviceRequest.RedirectUri, deviceRequest.State, verifier, deviceId, CancellationToken.None));
        Assert.NotNull(await deviceAuth.ResolveTokenAsync(accountToken.Value, CancellationToken.None));
        Assert.NotNull(await _factory.Services.GetRequiredService<DesktopAccountAuthService>()
            .ResolveTokenAsync(accountToken.Value, CancellationToken.None));
        var hostIdentity = _factory.Services.GetRequiredService<IAccountIdentityStore>();
        Assert.True(await hostIdentity.HasCurrentEmailProofAsync(_accounts.AccountA, CancellationToken.None));
        Assert.NotNull(await hostIdentity.FindByAccountIdAsync(_accounts.AccountA, CancellationToken.None));
        using (var accountProfile = await SendBearerAsync(client, "/api/account/desktop/profile", accountToken.Value))
            Assert.True(accountProfile.StatusCode == HttpStatusCode.OK,
                $"Desktop account profile returned {(int)accountProfile.StatusCode}: {await accountProfile.Content.ReadAsStringAsync()}");
        using (var accountBearerCannotSync = await SendBearerAsync(client,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", accountToken.Value))
            Assert.Equal(HttpStatusCode.Unauthorized, accountBearerCannotSync.StatusCode);
        using (var revokeDevice = new HttpRequestMessage(HttpMethod.Delete, "/api/account/desktop/device"))
        {
            revokeDevice.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountToken.Value);
            using var revoked = await client.SendAsync(revokeDevice);
            Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        }
        using (var revokedAccountBearer = await SendBearerAsync(client, "/api/account/desktop/profile", accountToken.Value))
            Assert.Equal(HttpStatusCode.Unauthorized, revokedAccountBearer.StatusCode);

        var (cookie, antiForgeryToken) = await GetAntiforgeryAsync(client, _session);
        var recordId = Guid.NewGuid();
        using (var created = await SendCookieWriteAsync(client, HttpMethod.Post,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", cookie, antiForgeryToken,
                   JsonContent.Create(new { recordId, revision = "1", envelope = Convert.ToBase64String([41, 42, 43]) }), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using (var updated = await SendCookieWriteAsync(client, HttpMethod.Put,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries/{recordId:D}", cookie, antiForgeryToken,
                   JsonContent.Create(new { expectedRevision = "1", revision = "2", envelope = Convert.ToBase64String([44, 45, 46]) }), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using (var changes = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/changes?since=1", _session))
            Assert.Equal(HttpStatusCode.OK, changes.StatusCode);

        var contentId = Guid.NewGuid();
        using (var begin = await SendCookieWriteAsync(client, HttpMethod.Post,
                   $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, antiForgeryToken,
                   JsonContent.Create(new { totalChunks = 1, totalContentBytes = 1 }), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, begin.StatusCode);
        using (var chunk = await SendCookieWriteAsync(client, HttpMethod.Put,
                   $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, antiForgeryToken,
                   new ByteArrayContent(new byte[95])))
            Assert.Equal(HttpStatusCode.Created, chunk.StatusCode);
        using (var commit = await SendCookieWriteAsync(client, HttpMethod.Post,
                   $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/commit", cookie, antiForgeryToken,
                   JsonContent.Create(new { header = "AQ" }), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        using (var metadata = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", _session))
        {
            Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
            var body = await metadata.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("committed", body.GetProperty("state").GetString());
        }
        using (var downloaded = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", _session))
        {
            Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
            Assert.Equal(new byte[95], await downloaded.Content.ReadAsByteArrayAsync());
        }
        using (var crossAccountDocument = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultB:D}/documents/{contentId:D}", _session))
            Assert.Equal(HttpStatusCode.NotFound, crossAccountDocument.StatusCode);

        using var snapshotResponse = await SendCookieWriteAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/sync-snapshots", cookie, antiForgeryToken, null, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, snapshotResponse.StatusCode);
        var snapshot = await snapshotResponse.Content.ReadFromJsonAsync<JsonElement>();
        var snapshotId = snapshot.GetProperty("snapshotId").GetGuid();
        using (var snapshotRead = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/sync-snapshots/{snapshotId:D}", _session))
            Assert.Equal(HttpStatusCode.OK, snapshotRead.StatusCode);

        var runtimeAuth = new SqlServerAuthStore(_runtime.ForDatabase(_fixture));
        var racingRequest = SendCookieAsync(client, HttpMethod.Get, $"/api/vaults/{_accounts.VaultA:D}/records/entries", _raceSession);
        var racingRevoke = runtimeAuth.RevokeSessionAsync(_raceSession, CancellationToken.None);
        using (var racingResponse = await racingRequest)
        {
            await racingRevoke;
            Assert.Contains(racingResponse.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized });
        }
        using (var afterRevocation = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _raceSession))
            Assert.Equal(HttpStatusCode.Unauthorized, afterRevocation.StatusCode);

        Assert.True(await new SqlServerDesktopClientStore(_runtime.ForDatabase(_fixture))
            .RevokeAsync(_accounts.AccountA, _desktopClientId, CancellationToken.None));
        using (var revokedDesktop = await SendBearerAsync(client,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _desktopToken))
            Assert.Equal(HttpStatusCode.Unauthorized, revokedDesktop.StatusCode);
        Assert.True(await new SqlServerExtensionAuthStore(_runtime.ForDatabase(_fixture))
            .RevokeGrantAsync(_accounts.ExtensionGrantA, _accounts.AccountA, CancellationToken.None));
        using (var revokedExtension = await SendBearerAsync(client, "/api/account/vaults", _accounts.ExtensionTokenA))
            Assert.Equal(HttpStatusCode.Unauthorized, revokedExtension.StatusCode);

        await using (var admin = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var removeProof = admin.CreateCommand())
        {
            removeProof.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@account;";
            removeProof.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountA;
            Assert.Equal(1, await removeProof.ExecuteNonQueryAsync());
        }
        using (var staleSession = await SendCookieAsync(client, HttpMethod.Get,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _staleSession))
            Assert.Equal(HttpStatusCode.Forbidden, staleSession.StatusCode);
        using (var staleDesktop = await SendBearerAsync(client,
                   $"/api/vaults/{_accounts.VaultA:D}/records/entries", _staleDesktopToken))
            Assert.Equal(HttpStatusCode.Unauthorized, staleDesktop.StatusCode);
    }

    private async Task VerifyRuntimeSqlIdentityAsync()
    {
        await using var connection = new SqlConnection(_runtime.ForDatabase(_fixture));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT SUSER_SNAME(), USER_NAME(), IS_ROLEMEMBER(@role), IS_SRVROLEMEMBER(N'sysadmin');";
        command.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = _runtime.RoleName;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(_runtime.LoginName, reader.GetString(0));
        Assert.Equal(_runtime.UserName, reader.GetString(1));
        Assert.Equal(1, reader.GetInt32(2));
        Assert.Equal(0, reader.GetInt32(3));
    }

    private async Task StartHostAsync()
    {
        var connectionString = _runtime.ForDatabase(_fixture);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Vault:DocumentsPath", _documentsPath);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = connectionString,
                ["Vault:WritesEnabled"] = "true",
                ["Vault:ReplicaSource"] = "Store",
                ["Vault:DocumentsPath"] = _documentsPath,
                ["PocketVault:Email:DeliveryEnabled"] = "false",
                ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D"),
                ["PocketVault:ExtensionAuth:ClientId"] = "extension-test",
                ["PocketVault:ExtensionAuth:ExtensionId"] = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                ["PocketVault:ExtensionAuth:RedirectUris:0"] = "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.chromiumapp.org/",
                ["PocketVault:ExtensionAuth:Scopes:0"] = "vault.read",
                ["PocketVault:ExtensionAuth:CorsOrigins:0"] = "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource, SyntheticActiveCloudEntitlementSource>();
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(connectionString));
            });
        });
        var configured = new SqlConnectionStringBuilder(_factory.Services.GetRequiredService<SqlServerConnectionProvider>().ConnectionString);
        Assert.Equal(_runtime.LoginName, configured.UserID);
        Assert.Equal(_fixture.DatabaseName, configured.InitialCatalog);
        Assert.Equal(_documentsPath, _factory.Services.GetRequiredService<IConfiguration>()["Vault:DocumentsPath"]);
    }

    private static async Task AssertRuntimeDeniedAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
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
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task<(string Cookie, string Token)> GetAntiforgeryAsync(HttpClient client, string session)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={session}");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return ($"__Host-PocketVault-Session={session}; {Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0]}",
            json.GetProperty("requestToken").GetString()!);
    }

    private static Task<HttpResponseMessage> SendCookieWriteAsync(HttpClient client, HttpMethod method, string path,
        string antiforgeryCookie, string token, HttpContent? content, Guid? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("Cookie", antiforgeryCookie);
        request.Headers.Add("RequestVerificationToken", token);
        if (idempotencyKey is Guid key) request.Headers.Add("Idempotency-Key", key.ToString("D"));
        return client.SendAsync(request);
    }
}

internal sealed class SqlServerRuntimePrincipal : IAsyncDisposable
{
    private static readonly (string Table, string Permissions)[] TablePermissions =
    [
        ("accounts", "SELECT"), ("account_email_proofs", "SELECT"), ("web_sessions", "SELECT"),
        ("account_profile_photos", "SELECT, INSERT"), ("account_external_identities", "SELECT, INSERT"),
        ("totp_credentials", "SELECT"),
        ("vaults", "SELECT"), ("vault_memberships", "SELECT"),
        ("encrypted_vault_records", "SELECT, INSERT"), ("vault_state", "SELECT, INSERT"),
        ("vault_changes", "SELECT, INSERT"), ("vault_headers", "SELECT, INSERT"),
        ("vault_sync_snapshots", "SELECT, INSERT, DELETE"), ("vault_sync_snapshot_records", "SELECT, INSERT"),
        ("write_idempotency", "SELECT, INSERT, DELETE"),
        ("document_contents", "SELECT, INSERT"), ("cloud_quota_reservations", "SELECT, INSERT, DELETE"),
        ("cloud_storage_usage", "SELECT"),
        // Linha de lock por conta da quota (ADR-0066 c); criada na primeira utilização das contas posteriores à migração.
        ("account_quota_locks", "SELECT, INSERT"),
        // Leases dos uploads (ADR-0076): linha criada, reclamada/renovada por CAS e apagada na libertação/limpeza.
        ("document_upload_leases", "SELECT, INSERT, DELETE"),
        ("desktop_clients", "SELECT, INSERT"), ("desktop_account_devices", "SELECT, INSERT"),
        ("desktop_account_authorization_codes", "SELECT, INSERT"),
        ("extension_grants", "SELECT"), ("extension_access_tokens", "SELECT"),
        ("extension_auth_transactions", "SELECT"), ("extension_authorization_codes", "SELECT"),
        ("account_email_tokens", "SELECT, DELETE"), ("transactional_email_outbox", "SELECT, DELETE")
    ];

    private static readonly (string Table, string Permissions)[] AuthEmailTablePermissions =
    [
        ("accounts", "SELECT, INSERT"),
        ("account_email_proofs", "SELECT, INSERT"),
        ("account_email_tokens", "SELECT, INSERT, DELETE"),
        ("account_login_challenges", "SELECT, INSERT, DELETE"),
        ("account_recovery_codes", "SELECT, INSERT, DELETE"),
        ("bootstrap_state", "SELECT"),
        ("desktop_account_authorization_codes", "SELECT, INSERT"),
        ("desktop_account_devices", "SELECT, INSERT"),
        ("desktop_clients", "SELECT, INSERT"),
        ("extension_access_tokens", "SELECT, INSERT, DELETE"),
        ("extension_auth_transactions", "SELECT, INSERT, DELETE"),
        ("extension_authorization_codes", "SELECT, INSERT, DELETE"),
        ("extension_grants", "SELECT, INSERT"),
        ("passkey_credentials", "SELECT, INSERT, DELETE"),
        ("pending_account_registrations", "SELECT, INSERT, DELETE"),
        ("totp_credentials", "SELECT, INSERT"),
        ("totp_enrollments", "SELECT, INSERT, DELETE"),
        ("transactional_email_outbox", "SELECT, INSERT, DELETE"),
        ("vault_memberships", "SELECT, INSERT"),
        ("vaults", "SELECT, INSERT"),
        ("webauthn_challenges", "SELECT, INSERT, DELETE"),
        ("web_sessions", "SELECT, INSERT"),
        // ADR-0078: convites, limites do beta, auditoria append-only e prazo da demonstracao.
        ("account_invites", "SELECT, INSERT"),
        ("beta_access_settings", "SELECT"),
        ("beta_access_audit", "SELECT, INSERT"),
        ("pro_cloud_demo_terms", "SELECT, INSERT")
    ];

    private static readonly (string Table, string Columns)[] AuthEmailUpdateColumns =
    [
        ("accounts", "email_normalized,password_hash,email_verified,auth_revoked_utc"),
        ("account_profile_photos", "photo_data"),
        ("account_email_proofs", "email_normalized,verification_event_id,method,confirmed_utc"),
        ("account_email_tokens", "consumed_utc"),
        ("account_login_challenges", "consumed_utc"),
        ("account_recovery_codes", "consumed_utc"),
        ("bootstrap_state", "consumed_utc"),
        ("desktop_account_authorization_codes", "consumed_utc"),
        ("desktop_account_devices", "device_name,scope,token_hash,created_utc,expires_utc,revoked_utc"),
        ("desktop_clients", "revoked_utc"),
        ("extension_access_tokens", "revoked_utc"),
        ("extension_auth_transactions", "account_id,consumed_utc"),
        ("extension_authorization_codes", "consumed_utc"),
        ("extension_grants", "revoked_utc"),
        ("passkey_credentials", "public_key,user_handle,sign_count,credential_type,identity_passkey_json"),
        ("pending_account_registrations", "consumed_utc"),
        ("totp_credentials", "secret_protected,confirmed_utc,last_step,failed_attempts,locked_until"),
        ("totp_enrollments", "consumed_utc"),
        ("transactional_email_outbox", "payload,state,attempts,next_attempt_utc,lease_id,lease_until_utc,completed_utc,failure_code"),
        ("webauthn_challenges", "consumed_utc"),
        ("web_sessions", "revoked_utc"),
        ("account_invites", "used_utc,used_by_account_id,revoked_utc,revoked_by_admin_id"),
        ("beta_access_settings", "max_active_accounts,max_storage_bytes,emergency_stop,updated_utc,updated_by_admin_id"),
        ("pro_cloud_demo_terms", "expires_utc,renewals,updated_utc,updated_by_admin_id")
    ];

    private static readonly (string Table, string Columns)[] CloudSyncUpdateColumns =
    [
        ("cloud_storage_usage", "used_bytes"),
        ("encrypted_vault_records", "revision,envelope,updated_utc,is_deleted"),
        ("vault_headers", "format_version"), ("vault_state", "store_version,min_cursor"),
        ("write_idempotency", "response_status,response_body"),
        ("document_contents", "state,header,ciphertext_bytes,committed_utc,document_record_id,last_activity_utc,cleanup_attempted_utc"),
        ("cloud_quota_reservations", "expires_utc"),
        ("account_quota_locks", "touched_utc"),
        ("document_upload_leases", "lease_id,owner_id,acquired_utc,renewed_utc,expires_utc,version"),
        ("desktop_account_authorization_codes", "consumed_utc"),
        ("extension_auth_transactions", "account_id,consumed_utc")
    ];

    // Eliminação de conta (ADR-0080): DELETE só nas tabelas dependentes; nunca em accounts nem em billing_*.
    private static readonly (string Table, string Permissions)[] AccountDeletionTablePermissions =
    [
        ("web_sessions", "DELETE"), ("desktop_account_devices", "DELETE"), ("desktop_account_authorization_codes", "DELETE"),
        ("account_profile_photos", "SELECT, DELETE"), ("account_external_identities", "DELETE"),
        ("desktop_clients", "DELETE"), ("extension_grants", "DELETE"), ("totp_credentials", "DELETE"),
        ("account_email_proofs", "DELETE"), ("account_quota_locks", "DELETE"), ("vault_memberships", "DELETE"),
        ("vaults", "DELETE"), ("vault_headers", "DELETE"), ("vault_state", "DELETE"), ("vault_changes", "DELETE"),
        ("encrypted_vault_records", "DELETE"), ("document_contents", "DELETE"),
        ("document_content_purges", "SELECT, INSERT, DELETE"), ("pro_cloud_demo_terms", "DELETE")
    ];

    private static readonly (string Table, string Columns)[] AccountDeletionUpdateColumns =
    [
        ("accounts", "display_name,status,deleted_utc"),
        ("document_content_purges", "attempts,last_attempt_utc")
    ];

    // Administração, catálogo comercial e feedback (mesma ligação PocketVaultAuth). Derivado do que cada store faz:
    // auditorias só INSERT; nenhum UPDATE/DELETE de tabela inteira; administradores só são criados pelo comando de operador.
    private static readonly (string Table, string Permissions)[] AdminCatalogFeedbackTablePermissions =
    [
        ("admin_principals", "SELECT"), ("admin_sessions", "SELECT, INSERT"), ("admin_auth_audit", "INSERT"),
        ("commercial_catalog_versions", "SELECT, INSERT"), ("commercial_catalog_active", "SELECT"),
        ("commercial_catalog_drafts", "SELECT, INSERT, DELETE"), ("commercial_catalog_audit", "SELECT, INSERT"),
        ("feedback_submissions", "SELECT, INSERT, DELETE"), ("feedback_admin_audit", "INSERT")
    ];

    private static readonly (string Table, string Columns)[] AdminCatalogFeedbackUpdateColumns =
    [
        ("admin_principals", "last_totp_step,failed_attempts,locked_until_utc,updated_utc"),
        ("admin_sessions", "last_seen_utc,mfa_utc,revoked_utc"),
        ("commercial_catalog_active", "revision,version"),
        ("commercial_catalog_drafts", "revision,payload,administrator_id,updated_utc,published_version"),
        ("feedback_submissions", "status,published,consent_publish,consent_name,withdrawn_utc,forward_state")
    ];

    private static readonly (string Table, string Permissions)[] AcademicFamilyTablePermissions =
    [
        ("academic_account_onboarding", "SELECT, INSERT, DELETE"), ("family_groups", "SELECT, INSERT"),
        ("family_memberships", "SELECT, INSERT"), ("family_invites", "SELECT, INSERT"),
        ("family_quota_locks", "SELECT, INSERT"), ("family_member_caps", "SELECT, INSERT, DELETE"),
        ("family_audit", "SELECT, INSERT"), ("family_member_avatars", "SELECT, INSERT, DELETE"),
        ("feedback_invitations", "SELECT, INSERT, DELETE")
    ];

    private static readonly (string Table, string Columns)[] AcademicFamilyUpdateColumns =
    [
        ("family_member_avatars", "avatar_id,image,image_sha256,updated_utc"),
        ("feedback_invitations", "state,declined_utc"),
        ("family_member_caps", "cap_bytes"), ("family_quota_locks", "touched_utc"),
        ("family_invites", "accepted_utc,revoked_utc"), ("family_groups", "dissolved,dissolved_reason,revision"),
        ("academic_account_onboarding", "mfa_confirmed,email_confirmed,checkout_attempt_id,provider_session_id,payment_confirmed,activated_utc,revision,checkout_generation"),
        ("family_memberships", "is_active,ended_utc,ended_reason")
    ];

    // Partilha direta entre contas (ADR-0100): SELECT/INSERT/DELETE; UPDATE por coluna só onde os stores atualizam.
    private static readonly (string Table, string Permissions)[] SharingTablePermissions =
    [
        ("account_shares", "SELECT, INSERT, DELETE"), ("account_share_blocks", "SELECT, INSERT, DELETE"), ("account_sharing_identities", "SELECT, INSERT, DELETE")
    ];

    private static readonly (string Table, string Columns)[] SharingUpdateColumns =
    [
        ("account_shares", "state,revoked_utc,payload,accepted_utc"),
        ("account_sharing_identities", "signing_public,encapsulation_public,key_version,self_signature,created_utc,wrapped_private")
    ];

    private static readonly (string Table, string Permission)[] CombinedTablePermissions = TablePermissions
        .Concat(AuthEmailTablePermissions)
        .Concat(AccountDeletionTablePermissions)
        .Concat(AdminCatalogFeedbackTablePermissions)
        .Concat(AcademicFamilyTablePermissions)
        .Concat(SharingTablePermissions)
        .SelectMany(item => item.Permissions.Split(", ", StringSplitOptions.RemoveEmptyEntries)
            .Select(permission => (item.Table, permission)))
        .Distinct()
        .ToArray();

    private static readonly (string Table, string Column)[] CombinedUpdateColumns = AuthEmailUpdateColumns
        .Concat(CloudSyncUpdateColumns)
        .Concat(AccountDeletionUpdateColumns)
        .Concat(AdminCatalogFeedbackUpdateColumns)
        .Concat(AcademicFamilyUpdateColumns)
        .Concat(SharingUpdateColumns)
        .SelectMany(item => item.Columns.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(column => (item.Table, column)))
        .Distinct()
        .ToArray();

    /// <summary>Oráculo independente da matriz de produção: o que os testes de runtime concedem e verificam.</summary>
    internal static IReadOnlyList<(string Table, string Permission)> ExpectedTablePermissions => CombinedTablePermissions;
    internal static IReadOnlyList<(string Table, string Column)> ExpectedUpdateColumns => CombinedUpdateColumns;

    private readonly SqlServerDisposableFixture _main;
    private readonly SqlServerDisposableFixture _empty;
    private readonly string _manifestPath;
    private readonly Guid _principalGuid = Guid.NewGuid();
    private string? _loginSid;
    private DateTime? _loginCreated;
    private bool _loginCreatedInSql;
    private bool _disposed;

    private SqlServerRuntimePrincipal(SqlServerDisposableFixture main, SqlServerDisposableFixture empty)
    {
        _main = main;
        _empty = empty;
        LoginName = "pvrt_" + _principalGuid.ToString("N");
        UserName = LoginName;
        RoleName = "pvrt_role_" + _principalGuid.ToString("N");
        ProbeDatabaseName = "PocketVaultProbe_" + Guid.NewGuid().ToString("N");
        var runId = main.Target.RunId ?? throw new InvalidOperationException("A LocalDB run ID is required for runtime-principal ownership.");
        _manifestPath = Path.Combine(Path.GetTempPath(), "PocketVaultEmailProofRuns", runId, $"principal-{_principalGuid:N}.json");
    }

    public string LoginName { get; }
    public string UserName { get; }
    public string RoleName { get; }
    public string ProbeDatabaseName { get; }

    public static async Task<SqlServerRuntimePrincipal> CreateAsync(SqlServerDisposableFixture main, SqlServerDisposableFixture empty)
    {
        var principal = new SqlServerRuntimePrincipal(main, empty);
        try
        {
            await principal.CreateCoreAsync();
            return principal;
        }
        catch
        {
            try { await principal.DisposeAsync(); } catch { }
            throw;
        }
    }

    public string ForDatabase(SqlServerDisposableFixture fixture) => ForDatabase(fixture.DatabaseName);

    public string ForDatabase(string databaseName)
    {
        var source = string.Equals(databaseName, "master", StringComparison.OrdinalIgnoreCase)
            ? new SqlConnectionStringBuilder(_main.Target.MasterConnectionString) { InitialCatalog = "master" }.ConnectionString
            : _main.Target.ForDatabase(databaseName);
        var target = new SqlConnectionStringBuilder(source)
        {
            IntegratedSecurity = false,
            UserID = LoginName,
            Password = _password,
            Pooling = false,
            PersistSecurityInfo = false,
            ConnectTimeout = 5
        };
        return target.ConnectionString;
    }

    private string _password = string.Empty;

    public async Task GrantCombinedRuntimePermissionsAsync(SqlServerDisposableFixture? fixture = null)
    {
        var target = fixture ?? _main;
        await using var connection = await SqlServerTestConnection.OpenAsync(target);
        await target.AssertOpenConnectionIsFixtureOwnedAsync(connection);
        await using var command = connection.CreateCommand();
        // Aplica o script operacional real (scripts/sql): os testes de runtime passam a provar o artefacto entregue.
        command.CommandText = RuntimeGrantScriptDriftTests.ScriptFor(RoleName);
        await command.ExecuteNonQueryAsync();
        SetState("OwnedWithCombinedRuntimePermissions");
        await AssertExactCombinedRuntimePermissionsAsync(target);
    }

    private async Task AssertExactCombinedRuntimePermissionsAsync(SqlServerDisposableFixture fixture)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await fixture.AssertOpenConnectionIsFixtureOwnedAsync(connection);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT p.class_desc,CASE WHEN p.class=3 THEN SCHEMA_NAME(p.major_id) ELSE OBJECT_NAME(p.major_id) END,p.permission_name,COALESCE(COL_NAME(p.major_id,p.minor_id),N''),p.state FROM sys.database_permissions p JOIN sys.database_principals principal ON principal.principal_id=p.grantee_principal_id WHERE principal.name=@role AND p.state IN('G','W');";
        command.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = RoleName;
        var actual = new HashSet<string>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                actual.Add($"{reader.GetString(0)}|{reader.GetString(1)}|{reader.GetString(2)}|{reader.GetString(3)}|{reader.GetString(4)}");

        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            "SCHEMA|dbo|VIEW DEFINITION||G",
            "OBJECT_OR_COLUMN|web_schema_migrations|SELECT||G",
            "OBJECT_OR_COLUMN|__EFMigrationsHistory|SELECT||G"
        };
        foreach (var (table, permission) in CombinedTablePermissions)
            expected.Add($"OBJECT_OR_COLUMN|{table}|{permission}||G");
        foreach (var (table, column) in CombinedUpdateColumns)
            expected.Add($"OBJECT_OR_COLUMN|{table}|UPDATE|{column}|G");

        if (!actual.SetEquals(expected))
            throw new InvalidOperationException("The SQL runtime role permissions differ from the combined Auth/Email and Cloud/Sync grant matrix.");
    }

    private async Task CreateCoreAsync()
    {
        await using (var main = await SqlServerTestConnection.OpenAsync(_main))
            await _main.AssertOpenConnectionIsFixtureOwnedAsync(main);
        await using (var empty = await SqlServerTestConnection.OpenAsync(_empty))
            await _empty.AssertOpenConnectionIsFixtureOwnedAsync(empty);

        var passwordEntropy = RandomNumberGenerator.GetBytes(32);
        _password = "a!0" + Convert.ToHexString(passwordEntropy);
        CryptographicOperations.ZeroMemory(passwordEntropy);
        if (File.Exists(_manifestPath))
            throw new InvalidOperationException("The runtime-principal manifest already exists; no principal was changed.");
        SetState("CreateIntent");
        var masterConnectionString = _main.Target.MasterConnectionString;
        await using (var master = new SqlConnection(masterConnectionString))
        {
            _main.Target.AssertConnectionString(master.ConnectionString, "master");
            await master.OpenAsync();
            await using var check = master.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sys.server_principals WHERE name=@name;";
            check.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = LoginName;
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) != 0)
                throw new InvalidOperationException("The generated runtime login already exists; no principal was changed.");

            await using var create = master.CreateCommand();
            create.CommandText = $"CREATE LOGIN [{LoginName}] WITH PASSWORD='{_password}', CHECK_POLICY=ON, CHECK_EXPIRATION=OFF;";
            await create.ExecuteNonQueryAsync();
            _loginCreatedInSql = true;

            await using var identity = master.CreateCommand();
            identity.CommandText = "SELECT CONVERT(varchar(172),sid,1),create_date FROM sys.sql_logins WHERE name=@name;";
            identity.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = LoginName;
            await using var reader = await identity.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) throw new InvalidOperationException("The newly created runtime login identity could not be verified.");
            _loginSid = reader.GetString(0);
            _loginCreated = reader.GetDateTime(1);
        }
        SetState("LoginCreated");

        await CreateDatabaseUserAsync(_main, createRole: true);
        await CreateDatabaseUserAsync(_empty, createRole: true);
        SetState("OwnedWithoutPermissions");
    }

    private async Task CreateDatabaseUserAsync(SqlServerDisposableFixture fixture, bool createRole)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await fixture.AssertOpenConnectionIsFixtureOwnedAsync(connection);
        await using var command = connection.CreateCommand();
        command.CommandText = createRole
            ? $"CREATE USER [{UserName}] FOR LOGIN [{LoginName}]; CREATE ROLE [{RoleName}] AUTHORIZATION dbo; ALTER ROLE [{RoleName}] ADD MEMBER [{UserName}];"
            : $"CREATE USER [{UserName}] FOR LOGIN [{LoginName}];";
        await command.ExecuteNonQueryAsync();
    }

    private void SetState(string state)
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVaultEmailProofRuns"));
        var path = Path.GetFullPath(_manifestPath);
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The runtime-principal ownership manifest is outside the allowed temporary root.");
        var manifest = new
        {
            SchemaVersion = 1,
            RunId = _main.Target.RunId,
            State = state,
            OwnerSid = OperatingSystem.IsWindows() ? System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value : null,
            LoginName,
            LoginSid = _loginSid,
            LoginCreatedUtc = _loginCreated,
            DatabaseNames = new[] { _main.DatabaseName, _empty.DatabaseName },
            RoleName,
            PasswordPersisted = false
        };
        var json = System.Text.Json.JsonSerializer.Serialize(manifest, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        if (File.Exists(path))
        {
            using (var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)))
                if (document.RootElement.GetProperty("RunId").GetString() != _main.Target.RunId
                    || document.RootElement.GetProperty("LoginName").GetString() != LoginName)
                    throw new InvalidOperationException("The runtime-principal manifest belongs to another execution.");
            File.WriteAllText(path, json);
        }
        else if (state == "CreateIntent")
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
            writer.Write(json);
        }
        else
        {
            throw new InvalidOperationException("The runtime-principal ownership manifest is missing.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_loginCreatedInSql) return;

        await using var master = new SqlConnection(_main.Target.MasterConnectionString);
        _main.Target.AssertConnectionString(master.ConnectionString, "master");
        await master.OpenAsync();
        await using (var sessions = master.CreateCommand())
        {
            sessions.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE is_user_process=1 AND login_name=@login;";
            sessions.Parameters.Add("@login", System.Data.SqlDbType.NVarChar, 128).Value = LoginName;
            if (Convert.ToInt32(await sessions.ExecuteScalarAsync()) != 0)
                throw new InvalidOperationException("Runtime-principal cleanup refused while SQL sessions remain active.");
        }
        if (_loginSid is null || _loginCreated is null)
            throw new InvalidOperationException("Runtime-principal cleanup refused because the SQL login identity was not captured.");

        foreach (var fixture in new[] { _main, _empty })
        {
            await using var database = await SqlServerTestConnection.OpenAsync(fixture);
            await fixture.AssertOpenConnectionIsFixtureOwnedAsync(database);
            await using var verify = database.CreateCommand();
            verify.CommandText = "SELECT CONVERT(varchar(172),sid,1) FROM sys.database_principals WHERE name=@name AND type='S';";
            verify.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = UserName;
            var databaseUserSid = await verify.ExecuteScalarAsync();
            if (databaseUserSid is not null and not DBNull)
            {
                if (!string.Equals(Convert.ToString(databaseUserSid, System.Globalization.CultureInfo.InvariantCulture), _loginSid, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Runtime-principal cleanup refused because the database user SID changed.");
                await using var schemaOwner = database.CreateCommand();
                schemaOwner.CommandText = "SELECT COUNT(*) FROM sys.schemas WHERE principal_id=USER_ID(@name);";
                schemaOwner.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = UserName;
                if (Convert.ToInt32(await schemaOwner.ExecuteScalarAsync()) != 0)
                    throw new InvalidOperationException("Runtime-principal cleanup refused because the user owns a schema.");
                await using var dropUser = database.CreateCommand();
                dropUser.CommandText = $"DROP USER [{UserName}];";
                await dropUser.ExecuteNonQueryAsync();
            }

            await using var checkRole = database.CreateCommand();
            checkRole.CommandText = "SELECT COUNT(*) FROM sys.database_principals WHERE name=@role AND type='R' AND owning_principal_id=DATABASE_PRINCIPAL_ID(N'dbo');";
            checkRole.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = RoleName;
            if (Convert.ToInt32(await checkRole.ExecuteScalarAsync()) == 1)
            {
                await using var members = database.CreateCommand();
                members.CommandText = "SELECT COUNT(*) FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(@role);";
                members.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = RoleName;
                if (Convert.ToInt32(await members.ExecuteScalarAsync()) != 0)
                    throw new InvalidOperationException("Runtime-principal cleanup refused because the owned role has unexpected members.");
                await using var dropRole = database.CreateCommand();
                dropRole.CommandText = $"DROP ROLE [{RoleName}];";
                await dropRole.ExecuteNonQueryAsync();
            }
        }

        await using (var verifyLogin = master.CreateCommand())
        {
            verifyLogin.CommandText = "SELECT CONVERT(varchar(172),sid,1),create_date FROM sys.sql_logins WHERE name=@name;";
            verifyLogin.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = LoginName;
            await using var reader = await verifyLogin.ExecuteReaderAsync();
            if (!await reader.ReadAsync() || !string.Equals(reader.GetString(0), _loginSid, StringComparison.OrdinalIgnoreCase)
                || reader.GetDateTime(1) != _loginCreated)
                throw new InvalidOperationException("Runtime-principal cleanup refused because the SQL login identity changed.");
        }
        await using (var dropLogin = master.CreateCommand())
        {
            dropLogin.CommandText = $"DROP LOGIN [{LoginName}];";
            await dropLogin.ExecuteNonQueryAsync();
        }
        _loginCreatedInSql = false;
        _password = string.Empty;
        SetState("Dropped");
    }
}
