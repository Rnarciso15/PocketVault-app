// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountFactorReauthenticationHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _vaultId = Guid.NewGuid();
    private WebApplicationFactory<Program> _factory = null!;
    private string _session = null!;
    private const string Password = "Synthetic factor password 2026!";

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["PocketVault:WebAuthn:InitialVaultId"] = _vaultId.ToString("D")
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                // O anfitrião isolado usa um armazém de identidade sintético; estes cenários exercitam o SQL real.
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(new SqlServerAuthStore(_fixture.ConnectionString));
                services.RemoveAll<ITotpStore>();
                services.AddSingleton<ITotpStore>(new SqlServerTotpStore(_fixture.ConnectionString, _vaultId));
                services.RemoveAll<AccountRegistrationService>();
                services.AddSingleton(provider => new AccountRegistrationService(
                    provider.GetRequiredService<IAccountIdentityStore>(),
                    provider.GetRequiredService<IPasswordHasher<AccountIdentity>>(),
                    provider.GetRequiredService<TotpAccountService>(), _vaultId, null));
            });
        });
        var identity = new AccountIdentity(_accountId, "FACTOR@EXAMPLE.TEST", null, true);
        var hash = new PasswordHasher<AccountIdentity>().HashPassword(identity, Password);
        var secret = _factory.Services.GetRequiredService<ITotpSecretProtector>().Protect([11, 21, 31, 41]);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash)
            VALUES(@account,N'Synthetic factor account',1,N'FACTOR@EXAMPLE.TEST',@hash);
            INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc)
            VALUES(@account,N'FACTOR@EXAMPLE.TEST',NEWID(),'verify',SYSDATETIMEOFFSET());
            INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step)
            VALUES(@account,@secret,SYSDATETIMEOFFSET(),0);
            INSERT INTO vaults(vault_id) VALUES(@vault);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);
            """;
        command.Parameters.AddWithValue("@account", _accountId);
        command.Parameters.AddWithValue("@vault", _vaultId);
        command.Parameters.AddWithValue("@hash", hash);
        command.Parameters.AddWithValue("@secret", secret);
        await command.ExecuteNonQueryAsync();
        _session = (await new SqlServerAuthStore(_fixture.ConnectionString).CreateSessionAsync(_accountId, CancellationToken.None))!.Value.Token;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Session_alone_cannot_replace_the_existing_authenticator()
    {
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        using var begin = await PostAsync(client, "/api/auth/totp/enroll/begin", new { }, token);
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        var enrollment = await begin.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(Base32.TryDecode(enrollment.GetProperty("secret").GetString()!, out var secret));
        try
        {
            using var response = await PostAsync(client, "/api/auth/totp/enroll/confirm", new
            {
                enrollmentId = enrollment.GetProperty("enrollmentId").GetGuid(),
                code = Totp.Compute(secret!, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            }, token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(secret!); }
    }

    [Fact]
    public async Task Session_and_password_alone_cannot_change_the_email()
    {
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        // Catálogo consolidado: a rota do email-proof é /email/change/request e responde 400 (não 401) quando falta o fator.
        using var response = await PostAsync(client, "/api/auth/email/change/request", new
        { currentPassword = Password, newEmail = "new-factor@example.test" }, token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND purpose='change-email';";
        count.Parameters.AddWithValue("@account", _accountId);
        Assert.Equal(0, Convert.ToInt32(await count.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task Session_alone_cannot_register_a_passkey()
    {
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        using var response = await PostAsync(client, "/api/auth/passkey/register/complete", new
        { challengeId = Guid.NewGuid(), credentialJson = "{}" }, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Session_alone_cannot_assign_credentials_to_a_legacy_account()
    {
        await MakeLegacyAsync();
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        using var response = await PostAsync(client, "/api/auth/legacy/upgrade", new
        { email = "legacy-upgrade@example.test", password = Password }, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null((await new SqlServerAuthStore(_fixture.ConnectionString).FindByAccountIdAsync(_accountId, CancellationToken.None))!.PasswordHash);
    }

    [Fact]
    public async Task Existing_authenticator_can_authorize_legacy_account_upgrade()
    {
        await MakeLegacyAsync();
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        using var response = await PostAsync(client, "/api/auth/legacy/upgrade", new
        {
            email = "legacy-owner@example.test", password = Password,
            currentTotpCode = Totp.Compute([11, 21, 31, 41], DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        }, token);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var identity = await new SqlServerAuthStore(_fixture.ConnectionString).FindByAccountIdAsync(_accountId, CancellationToken.None);
        Assert.Equal("LEGACY-OWNER@EXAMPLE.TEST", identity!.EmailNormalized);
        Assert.False(identity.EmailVerified);
    }

    [Fact]
    public async Task Password_change_invalidates_a_previously_issued_login_challenge()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var now = DateTimeOffset.UtcNow;
        var challenge = await store.CreateLoginChallengeAsync(_accountId, now, now.AddMinutes(5), CancellationToken.None);
        var identity = await store.FindByAccountIdAsync(_accountId, CancellationToken.None);
        Assert.NotNull(challenge);
        var hasher = new PasswordHasher<AccountIdentity>();
        Assert.True(await store.ChangePasswordAsync(_accountId, identity!.PasswordHash,
            hasher.HashPassword(identity, "Synthetic replacement password 2026!"), now, CancellationToken.None));
        Assert.Null(await store.ConsumeLoginChallengeAsync(challenge.Value, now, CancellationToken.None));
    }

    [Fact]
    public async Task Recovery_code_can_authorize_replacing_a_lost_authenticator_and_cannot_be_reused()
    {
        var codes = await new AccountRecoveryCodeService(new SqlServerAuthStore(_fixture.ConnectionString))
            .IssueAsync(_accountId, CancellationToken.None);
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        using var begin = await PostAsync(client, "/api/auth/totp/enroll/begin", new { }, token);
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        var enrollment = await begin.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(Base32.TryDecode(enrollment.GetProperty("secret").GetString()!, out var secret));
        try
        {
            var body = new { enrollmentId = enrollment.GetProperty("enrollmentId").GetGuid(),
                code = Totp.Compute(secret!, DateTimeOffset.UtcNow.ToUnixTimeSeconds()), recoveryCode = codes[0] };
            using var accepted = await PostAsync(client, "/api/auth/totp/enroll/confirm", body, token);
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
            using var reused = await PostAsync(client, "/api/auth/totp/enroll/confirm", body, token);
            Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(secret!); }
    }

    private HttpClient Client()
    {
        var client = _factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        return client;
    }

    private async Task MakeLegacyAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@account; UPDATE accounts SET email_normalized=NULL,password_hash=NULL WHERE account_id=@account";
        command.Parameters.AddWithValue("@account", _accountId);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> AntiforgeryAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery")).GetProperty("requestToken").GetString()!;

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        return client.SendAsync(request);
    }
}
