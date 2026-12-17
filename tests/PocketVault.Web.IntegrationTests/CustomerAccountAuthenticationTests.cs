// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountAuthenticationTests : IAsyncLifetime
{
    private const string PasswordA = "Synthetic account A password 2026!";
    private const string PasswordB = "Synthetic account B password 2026!";
    private const string PasswordWithoutVault = "Synthetic empty-account password 2026!";
    private static readonly byte[] SecretA = [11, 21, 31, 41];
    private static readonly byte[] SecretB = [12, 22, 32, 42];
    private static readonly byte[] SecretWithoutVault = [13, 23, 33, 43];

    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private IdentityAccounts _accounts = null!;
    private SqlServerAuthStore _store = null!;
    private PasswordHasher<AccountIdentity> _hasher = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _accounts = await SeedAccountsAsync();
        _store = new SqlServerAuthStore(_fixture.ConnectionString);
        _hasher = new PasswordHasher<AccountIdentity>();
        await SetPasswordAsync(_accounts.AccountA, "ACCOUNT-A@EXAMPLE.INVALID", PasswordA);
        await SetPasswordAsync(_accounts.AccountB, "ACCOUNT-B@EXAMPLE.INVALID", PasswordB);
        await SetPasswordAsync(_accounts.AccountWithoutVault, "ACCOUNT-EMPTY@EXAMPLE.INVALID", PasswordWithoutVault);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Password_and_Totp_authenticate_active_account_without_vault_membership()
    {
        var login = CreateLoginService();
        var start = await login.BeginAsync("account-empty@example.invalid", PasswordWithoutVault, CancellationToken.None);
        var code = Totp.Compute(SecretWithoutVault, _now.ToUnixTimeSeconds());

        var result = await login.CompleteTotpAsync(start.ChallengeId, code, CancellationToken.None);

        Assert.Equal(TotpSignInOutcome.Signed, result.Outcome);
        Assert.NotNull(result.Token);
        Assert.Equal(_accounts.AccountWithoutVault, result.Session?.AccountId);
        Assert.False(await _store.HasOwnerAccessAsync(_accounts.AccountWithoutVault, _accounts.VaultA, CancellationToken.None));
        Assert.Equal(_accounts.AccountWithoutVault, (await _store.ResolveSessionAsync(result.Token!, CancellationToken.None))?.AccountId);
    }

    [Fact]
    public async Task Totp_authentication_is_scoped_to_the_password_challenge_account()
    {
        var login = CreateLoginService();
        var startForB = await login.BeginAsync("account-b@example.invalid", PasswordB, CancellationToken.None);
        var codeFromA = Totp.Compute(SecretA, _now.ToUnixTimeSeconds());
        Assert.NotEqual(codeFromA, Totp.Compute(SecretB, _now.ToUnixTimeSeconds()));

        var wrongAccountCode = await login.CompleteTotpAsync(startForB.ChallengeId, codeFromA, CancellationToken.None);

        Assert.Equal(TotpSignInOutcome.Rejected, wrongAccountCode.Outcome);
        Assert.Null(wrongAccountCode.Token);

        var correctAccountCode = Totp.Compute(SecretB, _now.ToUnixTimeSeconds());
        var retry = await login.CompleteTotpAsync(startForB.ChallengeId, correctAccountCode, CancellationToken.None);

        Assert.Equal(TotpSignInOutcome.Signed, retry.Outcome);
        Assert.Equal(_accounts.AccountB, retry.Session?.AccountId);
    }

    [Fact]
    public async Task Suspended_account_cannot_create_a_session()
    {
        var activeSession = await _store.CreateSessionAsync(_accounts.AccountA, CancellationToken.None);
        Assert.True(activeSession.HasValue, "An active synthetic account must receive a session.");
        await SetAccountStatusAsync(_accounts.AccountA, AccountStatus.Disabled);

        object? session = await _store.CreateSessionAsync(_accounts.AccountA, CancellationToken.None);

        Assert.True(session is null, "Suspended accounts must not receive a session.");
        Assert.Null(await _store.ResolveSessionAsync(activeSession.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Session_creation_rechecks_account_status_atomically()
    {
        await SetAccountStatusAsync(_accounts.AccountWithoutVault, AccountStatus.Disabled);
        var before = await CountSessionsAsync(_accounts.AccountWithoutVault);

        object? session = await _store.CreateSessionAsync(_accounts.AccountWithoutVault, CancellationToken.None);

        Assert.True(session is null, "No session row may be inserted for a suspended account.");
        Assert.Equal(before, await CountSessionsAsync(_accounts.AccountWithoutVault));
    }

    private AccountPasswordService CreateLoginService()
    {
        var time = new FrozenTimeProvider(_now);
        var totpStore = new SqlServerTotpStore(_fixture.ConnectionString, _accounts.VaultB);
        var totp = new TotpAccountService(totpStore, _store, new SyntheticTotpSecretProtector(),
            new EmptyQrRenderer(), NullLogger<TotpAccountService>.Instance, time);
        return new AccountPasswordService(_store, _hasher, totp, time);
    }

    private async Task<IdentityAccounts> SeedAccountsAsync()
    {
        var accounts = new IdentityAccounts(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts(account_id,display_name,status)
            VALUES(@accountA,N'Synthetic account A',1),
                  (@accountB,N'Synthetic account B',1),
                  (@accountWithoutVault,N'Synthetic account without vault',1);
            INSERT INTO vaults(vault_id) VALUES(@vaultA),(@vaultB);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@accountA,@vaultA,1),(@accountB,@vaultB,1);
            INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step)
            VALUES(@accountA,@secretA,@now,0),(@accountB,@secretB,@now,0),(@accountWithoutVault,@secretWithoutVault,@now,0);
            """;
        command.Parameters.Add("@accountA", System.Data.SqlDbType.UniqueIdentifier).Value = accounts.AccountA;
        command.Parameters.Add("@accountB", System.Data.SqlDbType.UniqueIdentifier).Value = accounts.AccountB;
        command.Parameters.Add("@accountWithoutVault", System.Data.SqlDbType.UniqueIdentifier).Value = accounts.AccountWithoutVault;
        command.Parameters.Add("@vaultA", System.Data.SqlDbType.UniqueIdentifier).Value = accounts.VaultA;
        command.Parameters.Add("@vaultB", System.Data.SqlDbType.UniqueIdentifier).Value = accounts.VaultB;
        command.Parameters.Add("@secretA", System.Data.SqlDbType.VarBinary, 256).Value = SecretA;
        command.Parameters.Add("@secretB", System.Data.SqlDbType.VarBinary, 256).Value = SecretB;
        command.Parameters.Add("@secretWithoutVault", System.Data.SqlDbType.VarBinary, 256).Value = SecretWithoutVault;
        command.Parameters.Add("@now", System.Data.SqlDbType.DateTimeOffset).Value = _now;
        await command.ExecuteNonQueryAsync();
        return accounts;
    }

    private async Task SetPasswordAsync(Guid accountId, string email, string password)
    {
        var identity = new AccountIdentity(accountId, email, null, true);
        var hash = _hasher.HashPassword(identity, password);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE accounts SET email_normalized=@email,password_hash=@hash WHERE account_id=@account AND status=@active;";
        command.Parameters.Add("@email", System.Data.SqlDbType.NVarChar, 320).Value = email;
        command.Parameters.Add("@hash", System.Data.SqlDbType.NVarChar, 2048).Value = hash;
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        command.Parameters.Add("@active", System.Data.SqlDbType.SmallInt).Value = (short)AccountStatus.Active;
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private async Task SetAccountStatusAsync(Guid accountId, AccountStatus status)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE accounts SET status=@status WHERE account_id=@account;";
        command.Parameters.Add("@status", System.Data.SqlDbType.SmallInt).Value = (short)status;
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private async Task<int> CountSessionsAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM web_sessions WHERE account_id=@account;";
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private sealed record IdentityAccounts(Guid AccountA, Guid AccountB, Guid AccountWithoutVault, Guid VaultA, Guid VaultB);

    private sealed class SyntheticTotpSecretProtector : ITotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> value) => value.ToArray();
        public byte[]? Unprotect(byte[] protectedValue) => protectedValue.ToArray();
    }

    private sealed class EmptyQrRenderer : ITotpQrRenderer
    {
        public string[] Rows(string text) => [];
    }

    private sealed class FrozenTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
