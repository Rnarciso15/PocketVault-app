// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>ADR-0080: pedido HTTP de eliminação da conta contra o SQL Server real, dados sintéticos.</summary>
public sealed class AccountDeletionHttpTests : IAsyncLifetime
{
    private const string Password = "Synthetic deletion password 2026!";
    private const string Phrase = "ELIMINAR A MINHA CONTA";
    private static readonly byte[] TotpSecret = [11, 21, 31, 41];
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _vaultId = Guid.NewGuid();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _logs = new();
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _accountId;
    private Guid _otherAccountId;
    private string _session = null!;
    private string _otherSession = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(new CapturingLoggerProvider(_logs)));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["PocketVault:WebAuthn:InitialVaultId"] = _vaultId.ToString("D")
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(new SqlServerAuthStore(_fixture.ConnectionString));
                services.RemoveAll<ITotpStore>();
                services.AddSingleton<ITotpStore>(new SqlServerTotpStore(_fixture.ConnectionString, _vaultId));
            });
        });
        var mine = await SeedAsync("DELETE-ME@EXAMPLE.TEST");
        var other = await SeedAsync("KEEP-ME@EXAMPLE.TEST");
        (_accountId, _session) = mine;
        (_otherAccountId, _otherSession) = other;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    private async Task<(Guid Account, string Session)> SeedAsync(string email)
    {
        var account = Guid.NewGuid();
        var vault = Guid.NewGuid();
        var identity = new AccountIdentity(account, email, null, true);
        var hash = new PasswordHasher<AccountIdentity>().HashPassword(identity, Password);
        var secret = _factory.Services.GetRequiredService<ITotpSecretProtector>().Protect(TotpSecret);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified) VALUES(@account,@email,1,@email,@hash,1);
            INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,@email,NEWID(),'verify',SYSDATETIMEOFFSET());
            INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step) VALUES(@account,@secret,SYSDATETIMEOFFSET(),0);
            INSERT INTO vaults(vault_id) VALUES(@vault);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);
            INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@vault,1,NEWID(),1,0x0102,0,SYSDATETIMEOFFSET());
            UPDATE cloud_storage_usage SET used_bytes=used_bytes+2 WHERE singleton=1;
            """;
        command.Parameters.AddWithValue("@account", account);
        command.Parameters.AddWithValue("@vault", vault);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@hash", hash);
        command.Parameters.AddWithValue("@secret", secret);
        await command.ExecuteNonQueryAsync();
        var session = (await new SqlServerAuthStore(_fixture.ConnectionString).CreateSessionAsync(account, CancellationToken.None))!.Value.Token;
        return (account, session);
    }

    private static string Code(DateTimeOffset? at = null) => Totp.Compute(TotpSecret, (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds());

    private HttpClient Client(string? session = null)
    {
        var client = _factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        if (session != null) client.DefaultRequestHeaders.Add("Cookie", $"__Host-PocketVault-Session={session}");
        return client;
    }

    private static async Task<string> AntiforgeryAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery")).GetProperty("requestToken").GetString()!;

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, object body, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/account/delete") { Content = JsonContent.Create(body) };
        if (token != null) request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    private static object Body(string? password = Password, string? totp = null, string? recovery = null, string? phrase = Phrase) =>
        new { currentPassword = password, totpCode = totp, recoveryCode = recovery, confirmation = phrase };

    private Task<int> ActiveAccountsAsync(Guid account) =>
        AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.accounts WHERE account_id=@a AND status=1 AND deleted_utc IS NULL;", ("@a", account));

    [Fact]
    public async Task Password_authenticator_and_phrase_delete_the_account_and_end_the_session()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);

        using var response = await DeleteAsync(client, Body(totp: Code()), token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 2);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("__Host-PocketVault-Session=;", StringComparison.Ordinal));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.accounts WHERE account_id=@a AND deleted_utc IS NOT NULL AND email_normalized IS NULL;", ("@a", _accountId)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vault_memberships WHERE account_id=@a;", ("@a", _accountId)));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL AND state='pending';"));

        using var again = Client(_session);
        var state = await again.GetFromJsonAsync<JsonElement>("/api/auth/session");
        Assert.False(state.GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Repeating_the_request_with_the_dead_session_is_refused_without_side_effects()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);
        using (var first = await DeleteAsync(client, Body(totp: Code()), token))
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        using var second = Client(_session);
        var secondToken = await AntiforgeryAsync(second);
        using var response = await DeleteAsync(second, Body(totp: Code()), secondToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
    }

    [Fact]
    public async Task A_request_without_the_antiforgery_token_or_session_is_refused()
    {
        using var noToken = Client(_session);
        using (var response = await DeleteAsync(noToken, Body(totp: Code()), token: null))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var anonymous = Client();
        var token = await AntiforgeryAsync(anonymous);
        using (var response = await DeleteAsync(anonymous, Body(totp: Code()), token))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
    }

    [Fact]
    public async Task A_desktop_or_extension_bearer_cannot_delete_the_account()
    {
        var desktop = await new SqlServerDesktopClientStore(_fixture.ConnectionString).CreateAsync(_accountId,
            await VaultOfAsync(_accountId), Guid.NewGuid(), "Synthetic Desktop", CancellationToken.None);
        using var client = Client();
        var token = await AntiforgeryAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/account/delete") { Content = JsonContent.Create(Body(totp: Code())) };
        request.Headers.Add("RequestVerificationToken", token);
        request.Headers.Authorization = new("Bearer", desktop!.Value.Token);

        using var response = await client.SendAsync(request);

        Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, response.StatusCode.ToString());
        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
    }

    private Task<Guid> VaultOfAsync(Guid account) => Task.Run(async () =>
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT vault_id FROM dbo.vault_memberships WHERE account_id=@a;";
        command.Parameters.AddWithValue("@a", account);
        return (Guid)(await command.ExecuteScalarAsync())!;
    });

    [Fact]
    public async Task Every_confirmation_failure_answers_the_same_and_deletes_nothing()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);
        var attempts = new object[]
        {
            Body(totp: Code(), phrase: "eliminar a minha conta por favor"),
            Body(password: "Synthetic wrong password 2026!", totp: Code()),
            Body(totp: "000000"),
            Body(totp: null),
        };
        var answers = new List<string>();
        foreach (var attempt in attempts)
        {
            using var response = await DeleteAsync(client, attempt, token);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            answers.Add(await response.Content.ReadAsStringAsync());
        }

        Assert.Single(answers.Distinct());
        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vaults v JOIN dbo.vault_memberships m ON m.vault_id=v.vault_id WHERE m.account_id=@a;", ("@a", _accountId)));
    }

    [Fact]
    public async Task Providing_both_factors_is_refused()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);
        using var response = await DeleteAsync(client, Body(totp: Code(), recovery: new string('a', 43)), token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
    }

    [Fact]
    public async Task An_authenticator_code_already_spent_cannot_be_replayed_to_delete_the_account()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);
        var code = Code();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/recovery-codes") { Content = JsonContent.Create(new { totpCode = code }) };
        request.Headers.Add("RequestVerificationToken", token);
        using (var spent = await client.SendAsync(request))
            Assert.Equal(HttpStatusCode.OK, spent.StatusCode);

        using var response = await DeleteAsync(client, Body(totp: code), token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
    }

    [Fact]
    public async Task A_locked_authenticator_answers_429_with_retry_after_and_deletes_nothing()
    {
        await AccountDeletionTestData.ScalarAsync(_fixture, "UPDATE dbo.totp_credentials SET locked_until=DATEADD(minute,10,SYSDATETIMEOFFSET()) WHERE account_id=@a; SELECT 1;", ("@a", _accountId));
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);

        using var response = await DeleteAsync(client, Body(totp: Code()), token);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter is not null);
        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
    }

    [Fact]
    public async Task A_recovery_code_can_confirm_the_deletion_once()
    {
        var codes = await new AccountRecoveryCodeService(new SqlServerAuthStore(_fixture.ConnectionString)).IssueAsync(_accountId, CancellationToken.None);
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);

        using var response = await DeleteAsync(client, Body(recovery: codes[0]), token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await ActiveAccountsAsync(_accountId));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.account_recovery_codes WHERE account_id=@a;", ("@a", _accountId)));
    }

    [Fact]
    public async Task Only_a_recently_consumed_code_of_an_active_account_can_be_restored()
    {
        var recovery = new AccountRecoveryCodeService(new SqlServerAuthStore(_fixture.ConnectionString));
        var codes = await recovery.IssueAsync(_accountId, CancellationToken.None);
        Assert.True(await recovery.ConsumeAsync(_accountId, codes[0], CancellationToken.None));
        Assert.True(await recovery.ConsumeAsync(_accountId, codes[1], CancellationToken.None));
        await AccountDeletionTestData.ScalarAsync(_fixture,
            "UPDATE c SET consumed_utc=DATEADD(HOUR,-1,SYSDATETIMEOFFSET()) FROM dbo.account_recovery_codes c WHERE account_id=@a AND code_hash=HASHBYTES('SHA2_256',CONVERT(varchar(43),@code)); SELECT 0;",
            ("@a", _accountId), ("@code", codes[1]));
        var window = DateTimeOffset.UtcNow.AddMinutes(-2);

        Assert.False(await recovery.RestoreRecentlyConsumedAsync(_accountId, codes[1], window, CancellationToken.None));
        Assert.False(await recovery.RestoreRecentlyConsumedAsync(Guid.NewGuid(), codes[0], window, CancellationToken.None));
        Assert.True(await recovery.RestoreRecentlyConsumedAsync(_accountId, codes[0], window, CancellationToken.None));
        Assert.True(await recovery.ConsumeAsync(_accountId, codes[0], CancellationToken.None));
        Assert.False(await recovery.ConsumeAsync(_accountId, codes[1], CancellationToken.None));
    }

    [Fact]
    public async Task A_code_of_an_account_that_is_not_active_is_never_restored()
    {
        var recovery = new AccountRecoveryCodeService(new SqlServerAuthStore(_fixture.ConnectionString));
        var codes = await recovery.IssueAsync(_accountId, CancellationToken.None);
        Assert.True(await recovery.ConsumeAsync(_accountId, codes[0], CancellationToken.None));
        await AccountDeletionTestData.ScalarAsync(_fixture, "UPDATE dbo.accounts SET status=2 WHERE account_id=@a; SELECT 0;", ("@a", _accountId));

        Assert.False(await recovery.RestoreRecentlyConsumedAsync(_accountId, codes[0], DateTimeOffset.UtcNow.AddMinutes(-2), CancellationToken.None));

        await AccountDeletionTestData.ScalarAsync(_fixture, "UPDATE dbo.accounts SET status=1 WHERE account_id=@a; SELECT 0;", ("@a", _accountId));
        Assert.True(await recovery.RestoreRecentlyConsumedAsync(_accountId, codes[0], DateTimeOffset.UtcNow.AddMinutes(-2), CancellationToken.None));
    }

    private const int CodesCount = AccountRecoveryCodeService.CodeCount;

    private sealed class SkewedTime : TimeProvider
    {
        public TimeSpan Skew { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Skew;
    }

    [Fact]
    public async Task The_account_comes_from_the_session_only_so_another_account_is_never_touched()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);
        var body = new { currentPassword = Password, totpCode = Code(), confirmation = Phrase, accountId = _otherAccountId, vaultId = Guid.NewGuid() };

        using var response = await DeleteAsync(client, body, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await ActiveAccountsAsync(_accountId));
        Assert.Equal(1, await ActiveAccountsAsync(_otherAccountId));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vault_memberships WHERE account_id=@a;", ("@a", _otherAccountId)));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.web_sessions WHERE account_id=@a AND revoked_utc IS NULL;", ("@a", _otherAccountId)));
        using var other = Client(_otherSession);
        Assert.True((await other.GetFromJsonAsync<JsonElement>("/api/auth/session")).GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Deletion_attempts_are_rate_limited_per_account()
    {
        using var client = Client(_session);
        var token = await AntiforgeryAsync(client);
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 7; attempt++)
        {
            using var response = await DeleteAsync(client, Body(totp: Code(), phrase: "x"), token);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal(5, statuses.Count(status => status == HttpStatusCode.BadRequest));
        Assert.Equal(2, statuses.Count(status => status == HttpStatusCode.TooManyRequests));
        Assert.Equal(1, await ActiveAccountsAsync(_accountId));
    }

    private sealed class CapturingLoggerProvider(System.Collections.Concurrent.ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Capture(sink);
        public void Dispose() { }

        private sealed class Capture(System.Collections.Concurrent.ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                sink.Enqueue(formatter(state, exception));
        }
    }
}
