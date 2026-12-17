// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountAuthenticationRevocationRaceTests : IAsyncLifetime
{
    private const string Email = "race@example.invalid";
    private const string Password = "Synthetic race password 2026!";
    private static readonly byte[] Secret = [31, 42, 53, 64, 75, 86, 97, 108, 119, 21, 32, 43, 54, 65, 76, 87, 98, 109, 120, 22];

    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _vaultId = Guid.NewGuid();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private readonly PasswordHasher<AccountIdentity> _hasher = new();
    private SqlServerAuthStore _store = null!;
    private string _passwordHash = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _store = new SqlServerAuthStore(_fixture.ConnectionString);
        _passwordHash = _hasher.HashPassword(new AccountIdentity(_accountId, Email, null, true), Password);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account,N'Synthetic race account',1,@email,@hash); INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1); INSERT INTO totp_credentials(account_id,secret_protected,confirmed_utc,last_step) VALUES(@account,@secret,@now,0);";
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accountId;
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = _vaultId;
        command.Parameters.Add("@email", System.Data.SqlDbType.NVarChar, 320).Value = AccountEmail.Normalize(Email)!;
        command.Parameters.Add("@hash", System.Data.SqlDbType.NVarChar, 2048).Value = _passwordHash;
        command.Parameters.Add("@secret", System.Data.SqlDbType.VarBinary, 256).Value = Secret;
        command.Parameters.Add("@now", System.Data.SqlDbType.DateTimeOffset).Value = _now;
        await command.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Password_change_after_password_validation_prevents_challenge_creation()
    {
        var identities = new GatedIdentityStore(_store);
        var gate = new AsyncGate();
        identities.BeforeCreateChallenge = gate.PauseAsync;
        var login = CreateLogin(identities);

        var begin = login.BeginAsync(Email, Password, CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        await ChangePasswordAsync();
        gate.Release();
        var result = await begin;

        Assert.NotEqual(Guid.Empty, result.ChallengeId);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM account_login_challenges WHERE account_id=@account AND consumed_utc IS NULL;"));
    }

    [Fact]
    public async Task Revocation_completed_during_totp_completion_prevents_session_creation()
    {
        var identities = new GatedIdentityStore(_store);
        var login = CreateLogin(identities);
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);
        var gate = new AsyncGate();
        identities.BeforeCompleteChallenge = gate.PauseAsync;
        identities.AfterConsumeChallenge = gate.PauseAsync;

        var completion = login.CompleteTotpAsync(challenge.ChallengeId, CurrentTotp(), CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        await ChangePasswordAsync();
        gate.Release();
        var result = await completion;

        Assert.Equal(TotpSignInOutcome.Rejected, result.Outcome);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task Session_committed_before_revocation_is_then_revoked()
    {
        var identities = new GatedIdentityStore(_store);
        var gate = new AsyncGate();
        identities.AfterCompleteChallenge = gate.PauseAsync;
        var login = CreateLogin(identities);
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);

        var completion = login.CompleteTotpAsync(challenge.ChallengeId, CurrentTotp(), CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        await ChangePasswordAsync();
        gate.Release();
        var result = await completion;

        Assert.Equal(TotpSignInOutcome.Signed, result.Outcome);
        Assert.NotNull(result.Token);
        Assert.Null(await _store.ResolveSessionAsync(result.Token!, CancellationToken.None));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task A_challenge_created_before_password_change_cannot_be_reused_after_revocation()
    {
        var login = CreateLogin(new GatedIdentityStore(_store));
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);
        await ChangePasswordAsync();

        var result = await login.CompleteTotpAsync(challenge.ChallengeId, CurrentTotp(), CancellationToken.None);

        Assert.Equal(TotpSignInOutcome.Rejected, result.Outcome);
        Assert.Null(result.Token);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task Concurrent_totp_requests_for_two_challenges_create_at_most_one_session()
    {
        var login = CreateLogin(new GatedIdentityStore(_store));
        var challenges = await Task.WhenAll(
            login.BeginAsync(Email, Password, CancellationToken.None),
            login.BeginAsync(Email, Password, CancellationToken.None));

        var results = await Task.WhenAll(
            login.CompleteTotpAsync(challenges[0].ChallengeId, CurrentTotp(), CancellationToken.None),
            login.CompleteTotpAsync(challenges[1].ChallengeId, CurrentTotp(), CancellationToken.None));

        Assert.Single(results, result => result.Outcome == TotpSignInOutcome.Signed);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task Recovery_code_and_session_are_not_consumed_after_a_completed_revocation()
    {
        var identities = new GatedIdentityStore(_store);
        var login = CreateLogin(identities);
        var codes = new AccountRecoveryCodeService(_store);
        var recoveryCode = (await codes.IssueAsync(_accountId, CancellationToken.None))[0];
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);
        var gate = new AsyncGate();
        identities.BeforeCompleteChallenge = gate.PauseAsync;
        identities.AfterConsumeChallenge = gate.PauseAsync;

        var completion = login.CompleteRecoveryCodeAsync(challenge.ChallengeId, recoveryCode, CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        await ChangePasswordAsync();
        gate.Release();
        var result = await completion;

        Assert.Equal(TotpSignInOutcome.Rejected, result.Outcome);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account AND consumed_utc IS NOT NULL;"));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task Concurrent_recovery_requests_consume_the_code_and_create_one_session()
    {
        var login = CreateLogin(new GatedIdentityStore(_store));
        var codes = new AccountRecoveryCodeService(_store);
        var recoveryCode = (await codes.IssueAsync(_accountId, CancellationToken.None))[0];
        var challenges = await Task.WhenAll(
            login.BeginAsync(Email, Password, CancellationToken.None),
            login.BeginAsync(Email, Password, CancellationToken.None));

        var results = await Task.WhenAll(
            login.CompleteRecoveryCodeAsync(challenges[0].ChallengeId, recoveryCode, CancellationToken.None),
            login.CompleteRecoveryCodeAsync(challenges[1].ChallengeId, recoveryCode, CancellationToken.None));

        Assert.Single(results, result => result.Outcome == TotpSignInOutcome.Signed);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account AND consumed_utc IS NOT NULL;"));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task Session_insert_failure_rolls_back_challenge_and_recovery_code_consumption()
    {
        var login = CreateLogin(new GatedIdentityStore(_store));
        var codes = new AccountRecoveryCodeService(_store);
        var recoveryCode = (await codes.IssueAsync(_accountId, CancellationToken.None))[0];
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);
        var codeBytes = System.Text.Encoding.ASCII.GetBytes(recoveryCode);
        var codeHash = SHA256.HashData(codeBytes);
        CryptographicOperations.ZeroMemory(codeBytes);
        try
        {
            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TRIGGER dbo.pv_test_fail_auth_session ON dbo.web_sessions AFTER INSERT AS BEGIN ;THROW 51099, 'synthetic session failure', 1; END;";
                await command.ExecuteNonQueryAsync();
            }

            try
            {
                await Assert.ThrowsAsync<SqlException>(() => _store.CompleteRecoveryLoginChallengeAsync(challenge.ChallengeId,
                    codeHash, _now.AddSeconds(1), CancellationToken.None));
                Assert.Equal(_accountId, await _store.FindLoginChallengeAsync(challenge.ChallengeId, _now.AddSeconds(1), CancellationToken.None));
                Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account AND consumed_utc IS NOT NULL;"));
                Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account;"));
            }
            finally
            {
                await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
                await using var command = connection.CreateCommand();
                command.CommandText = "DROP TRIGGER IF EXISTS dbo.pv_test_fail_auth_session;";
                await command.ExecuteNonQueryAsync();
            }
        }
        finally { CryptographicOperations.ZeroMemory(codeHash); }
    }

    [Fact]
    public async Task Session_insert_failure_rolls_back_totp_challenge_consumption()
    {
        var login = CreateLogin(new GatedIdentityStore(_store));
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);
        await ExecuteAsync("CREATE TRIGGER dbo.pv_test_fail_auth_session ON dbo.web_sessions AFTER INSERT AS BEGIN ;THROW 51099, 'synthetic session failure', 1; END;");
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => _store.CompleteLoginChallengeAsync(challenge.ChallengeId,
                _now.AddSeconds(1), CancellationToken.None));
            Assert.Equal(_accountId, await _store.FindLoginChallengeAsync(challenge.ChallengeId, _now.AddSeconds(1), CancellationToken.None));
            Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account;"));
        }
        finally { await ExecuteAsync("DROP TRIGGER IF EXISTS dbo.pv_test_fail_auth_session;"); }
    }

    [Fact]
    public async Task Legacy_totp_login_waiting_on_upgrade_cannot_create_a_session_after_upgrade()
    {
        await SetLegacyAccountAsync();
        var gate = new AsyncGate();
        var auth = new GatedAuthStore(_store) { BeforeCreateLegacySession = gate.PauseAsync };
        var totp = CreateTotp(auth);

        var signIn = totp.SignInAsync(CurrentTotp(), CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        await UpgradeLegacyAccountAsync();
        gate.Release();
        var result = await signIn;

        Assert.Equal(TotpSignInOutcome.Rejected, result.Outcome);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account;"));
    }

    [Fact]
    public async Task Legacy_session_created_before_upgrade_is_revoked_by_the_upgrade_transaction()
    {
        await SetLegacyAccountAsync();
        var gate = new AsyncGate();
        var auth = new GatedAuthStore(_store) { AfterCreateLegacySession = gate.PauseAsync };
        var totp = CreateTotp(auth);

        var signIn = totp.SignInAsync(CurrentTotp(), CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        await UpgradeLegacyAccountAsync();
        gate.Release();
        var result = await signIn;

        Assert.Equal(TotpSignInOutcome.Signed, result.Outcome);
        Assert.NotNull(result.Token);
        Assert.Null(await _store.ResolveSessionAsync(result.Token!, CancellationToken.None));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task TOTP_replacement_revokes_a_password_login_challenge_before_session_creation()
    {
        var identities = new GatedIdentityStore(_store);
        var login = CreateLogin(identities);
        var challenge = await login.BeginAsync(Email, Password, CancellationToken.None);
        var gate = new AsyncGate();
        identities.BeforeCompleteChallenge = gate.PauseAsync;
        identities.AfterConsumeChallenge = gate.PauseAsync;
        var completion = login.CompleteTotpAsync(challenge.ChallengeId, CurrentTotp(), CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(10));
        var initiatingSession = await _store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.NotNull(initiatingSession);

        var replacementSecret = RandomNumberGenerator.GetBytes(20);
        var protectedReplacement = new IdentitySecretProtector().Protect(replacementSecret);
        try
        {
            var totpStore = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
            var enrollmentId = await totpStore.CreateEnrollmentAsync(_accountId, protectedReplacement, CancellationToken.None);
            var unix = _now.ToUnixTimeSeconds();
            var replacementCode = Totp.Compute(replacementSecret, unix);
            var acceptedStep = TotpVerification.FindMatchingStep(replacementSecret, replacementCode, unix);
            Assert.NotNull(acceptedStep);
            var enrollmentSession = await totpStore.ConfirmEnrollmentAsync(enrollmentId,
                new EnrollmentAuthority.Session(_accountId, initiatingSession!.Value.Token), acceptedStep!.Value, CancellationToken.None);
            Assert.NotNull(enrollmentSession);
            Assert.Equal(_accountId, enrollmentSession.Value.Session.AccountId);
            Assert.NotNull(await _store.ResolveSessionAsync(enrollmentSession.Value.Token, CancellationToken.None));
            Assert.Null(await _store.ResolveSessionAsync(initiatingSession.Value.Token, CancellationToken.None));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(replacementSecret);
            CryptographicOperations.ZeroMemory(protectedReplacement);
        }

        gate.Release();
        var result = await completion;

        Assert.Equal(TotpSignInOutcome.Rejected, result.Outcome);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task A_revoked_session_cannot_complete_a_pending_totp_enrollment()
    {
        var session = await _store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.NotNull(session);
        var replacementSecret = RandomNumberGenerator.GetBytes(20);
        var protectedReplacement = new IdentitySecretProtector().Protect(replacementSecret);
        try
        {
            var totpStore = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
            var enrollmentId = await totpStore.CreateEnrollmentAsync(_accountId, protectedReplacement, CancellationToken.None);
            var unix = _now.ToUnixTimeSeconds();
            var acceptedStep = TotpVerification.FindMatchingStep(replacementSecret,
                Totp.Compute(replacementSecret, unix), unix);
            Assert.NotNull(acceptedStep);
            await _store.RevokeSessionAsync(session!.Value.Token, CancellationToken.None);

            var result = await totpStore.ConfirmEnrollmentAsync(enrollmentId,
                new EnrollmentAuthority.Session(_accountId, session.Value.Token), acceptedStep!.Value, CancellationToken.None);

            Assert.Null(result);
            Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(replacementSecret);
            CryptographicOperations.ZeroMemory(protectedReplacement);
        }
    }

    [Fact]
    public async Task Removed_passkey_cannot_be_reinserted_by_an_assertion_that_was_already_validated()
    {
        var identity = new AccountIdentity(_accountId, AccountEmail.Normalize(Email), _passwordHash, true);
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var passkey = new Microsoft.AspNetCore.Identity.UserPasskeyInfo(credentialId, [1, 2, 3], _now, 1,
            [], true, false, false, [], []);
        var challengeId = await ConsumeAuthenticationChallengeAsync();
        try
        {
            await _store.AddOrUpdatePasskeyAsync(identity, passkey, CancellationToken.None);
            await _store.RemovePasskeyAsync(identity, credentialId, CancellationToken.None);

            var session = await _store.UpdatePasskeyAndCreateSessionAsync(identity, passkey, challengeId, CancellationToken.None);

            Assert.Null(session);
            Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM passkey_credentials WHERE account_id=@account;"));
            Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account;"));
        }
        finally { CryptographicOperations.ZeroMemory(credentialId); }
    }

    [Fact]
    public async Task Passkey_authentication_pending_before_password_revocation_cannot_create_a_session_afterward()
    {
        var identity = new AccountIdentity(_accountId, AccountEmail.Normalize(Email), _passwordHash, true);
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var passkey = new Microsoft.AspNetCore.Identity.UserPasskeyInfo(credentialId, [7, 8, 9], _now, 1,
            [], true, false, false, [], []);
        var challengeId = await ConsumeAuthenticationChallengeAsync();
        try
        {
            await _store.AddOrUpdatePasskeyAsync(identity, passkey, CancellationToken.None);
            Assert.True(await ChangePasswordAsync());

            var session = await _store.UpdatePasskeyAndCreateSessionAsync(identity, passkey, challengeId, CancellationToken.None);

            Assert.Null(session);
            Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
        }
        finally { CryptographicOperations.ZeroMemory(credentialId); }
    }

    [Fact]
    public async Task A_passkey_authentication_challenge_can_create_only_one_session()
    {
        var identity = new AccountIdentity(_accountId, AccountEmail.Normalize(Email), _passwordHash, true);
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var passkey = new Microsoft.AspNetCore.Identity.UserPasskeyInfo(credentialId, [10, 11, 12], _now, 1,
            [], true, false, false, [], []);
        var challengeId = await ConsumeAuthenticationChallengeAsync();
        try
        {
            await _store.AddOrUpdatePasskeyAsync(identity, passkey, CancellationToken.None);
            var challengeStore = new SqlServerPasskeyChallengeStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
            Assert.True(await challengeStore.CreateAsync(new PasskeyChallenge(Guid.NewGuid(), null,
                PasskeyCeremonyPurpose.Authentication, "second-synthetic-state", DateTimeOffset.UtcNow.AddMinutes(5)), CancellationToken.None));
            var first = await _store.UpdatePasskeyAndCreateSessionAsync(identity, passkey, challengeId, CancellationToken.None);
            var replay = await _store.UpdatePasskeyAndCreateSessionAsync(identity, passkey, challengeId, CancellationToken.None);

            Assert.NotNull(first);
            Assert.Null(replay);
            Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM web_sessions WHERE account_id=@account AND revoked_utc IS NULL;"));
        }
        finally { CryptographicOperations.ZeroMemory(credentialId); }
    }

    [Fact]
    public async Task Passkey_registration_is_rejected_when_its_initiating_session_was_revoked()
    {
        var session = await _store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.NotNull(session);
        var identity = new AccountIdentity(_accountId, AccountEmail.Normalize(Email), _passwordHash, true);
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var passkey = new Microsoft.AspNetCore.Identity.UserPasskeyInfo(credentialId, [4, 5, 6], _now, 1,
            [], true, false, false, [], []);
        try
        {
            await _store.RevokeSessionAsync(session!.Value.Token, CancellationToken.None);

            var added = await _store.AddPasskeyForSessionAsync(identity, passkey, session.Value.Token, CancellationToken.None);

            Assert.False(added);
            Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM passkey_credentials WHERE account_id=@account;"));
        }
        finally { CryptographicOperations.ZeroMemory(credentialId); }
    }

    private AccountPasswordService CreateLogin(IAccountIdentityStore identities)
    {
        var clock = new FrozenTimeProvider(_now);
        var totp = CreateTotp(_store, clock);
        return new AccountPasswordService(identities, _hasher, totp, clock);
    }

    private TotpAccountService CreateTotp(IAuthStore auth, TimeProvider? clock = null) =>
        new(new SqlServerTotpStore(_fixture.ConnectionString, _vaultId), auth, new IdentitySecretProtector(),
            new EmptyQrRenderer(), NullLogger<TotpAccountService>.Instance, clock ?? new FrozenTimeProvider(_now));

    private Task SetLegacyAccountAsync() => ExecuteAsync("UPDATE accounts SET email_normalized=NULL,password_hash=NULL WHERE account_id=@account;");

    private async Task UpgradeLegacyAccountAsync()
    {
        var hash = _hasher.HashPassword(new AccountIdentity(_accountId, AccountEmail.Normalize(Email), null, true), "Synthetic upgraded password 2026!");
        Assert.True(await _store.UpgradeLegacyAccountAsync(_accountId, _vaultId, AccountEmail.Normalize(Email)!, hash, CancellationToken.None));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("@account", StringComparison.Ordinal))
            command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accountId;
        await command.ExecuteNonQueryAsync();
    }

    private Task<bool> ChangePasswordAsync()
    {
        var newHash = _hasher.HashPassword(new AccountIdentity(_accountId, Email, null, true), "Synthetic replacement password 2026!");
        return _store.ChangePasswordAsync(_accountId, _passwordHash, newHash, _now.AddSeconds(1), CancellationToken.None);
    }

    private async Task<Guid> ConsumeAuthenticationChallengeAsync()
    {
        var challengeId = Guid.NewGuid();
        var challenges = new SqlServerPasskeyChallengeStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
        Assert.True(await challenges.CreateAsync(new PasskeyChallenge(challengeId, null,
            PasskeyCeremonyPurpose.Authentication, "synthetic-state", DateTimeOffset.UtcNow.AddMinutes(5)), CancellationToken.None));
        Assert.NotNull(await challenges.ConsumeAsync(challengeId, PasskeyCeremonyPurpose.Authentication,
            null, DateTimeOffset.UtcNow, CancellationToken.None));
        return challengeId;
    }

    private string CurrentTotp() => Totp.Compute(Secret, _now.ToUnixTimeSeconds());

    private async Task<int> CountAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accountId;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private sealed class AsyncGate
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Entered => _entered.Task;
        public async Task PauseAsync()
        {
            _entered.TrySetResult();
            await _release.Task;
        }
        public void Release() => _release.TrySetResult();
    }

    private sealed class GatedIdentityStore(IAccountIdentityStore inner) : IAccountIdentityStore
    {
        public Func<Task>? BeforeCreateChallenge { get; set; }
        public Func<Task>? AfterConsumeChallenge { get; set; }
        public Func<Task>? BeforeCompleteChallenge { get; set; }
        public Func<Task>? AfterCompleteChallenge { get; set; }

        public Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken ct) => inner.CanClaimInitialOwnerAsync(initialVaultId, now, ct);
        public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid vault, string email, string hash, DateTimeOffset now, DateTimeOffset expires, CancellationToken ct) => inner.CreatePendingRegistrationAsync(vault, email, hash, now, expires, ct);
        public Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid id, DateTimeOffset now, CancellationToken ct) => inner.FindPendingRegistrationAsync(id, now, ct);
        public Task<Guid?> CompletePendingRegistrationAsync(Guid id, Guid enrollment, long step, Guid vault, DateTimeOffset now, CancellationToken ct) => inner.CompletePendingRegistrationAsync(id, enrollment, step, vault, now, ct);
        public Task<AccountIdentity?> FindByEmailAsync(string email, CancellationToken ct) => inner.FindByEmailAsync(email, ct);
        public Task<AccountIdentity?> FindByAccountIdAsync(Guid id, CancellationToken ct) => inner.FindByAccountIdAsync(id, ct);
        public Task<bool> HasCurrentEmailProofAsync(Guid id, CancellationToken ct) => inner.HasCurrentEmailProofAsync(id, ct);
        public Task<bool> UpgradeLegacyAccountAsync(Guid id, Guid vault, string email, string hash, CancellationToken ct) => inner.UpgradeLegacyAccountAsync(id, vault, email, hash, ct);
        public async Task<Guid?> CreateLoginChallengeAsync(Guid id, DateTimeOffset now, DateTimeOffset expires, CancellationToken ct)
        {
            if (BeforeCreateChallenge is { } pause) await pause();
            return await inner.CreateLoginChallengeAsync(id, now, expires, ct);
        }
        public async Task<Guid?> CreatePasswordLoginChallengeAsync(Guid id, string hash, DateTimeOffset now, DateTimeOffset expires, CancellationToken ct)
        {
            if (BeforeCreateChallenge is { } pause) await pause();
            return await inner.CreatePasswordLoginChallengeAsync(id, hash, now, expires, ct);
        }
        public async Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid id, DateTimeOffset now, CancellationToken ct)
        {
            if (BeforeCompleteChallenge is { } before) await before();
            var result = await inner.CompleteLoginChallengeAsync(id, now, ct);
            if (AfterCompleteChallenge is { } after) await after();
            return result;
        }
        public async Task<(string Token, AuthSession Session)?> CompleteRecoveryLoginChallengeAsync(Guid id, byte[] hash, DateTimeOffset now, CancellationToken ct)
        {
            if (BeforeCompleteChallenge is { } before) await before();
            var result = await inner.CompleteRecoveryLoginChallengeAsync(id, hash, now, ct);
            if (AfterCompleteChallenge is { } after) await after();
            return result;
        }
        public Task<Guid?> FindLoginChallengeAsync(Guid id, DateTimeOffset now, CancellationToken ct) => inner.FindLoginChallengeAsync(id, now, ct);
        public async Task<Guid?> ConsumeLoginChallengeAsync(Guid id, DateTimeOffset now, CancellationToken ct)
        {
            var result = await inner.ConsumeLoginChallengeAsync(id, now, ct);
            if (AfterConsumeChallenge is { } after) await after();
            return result;
        }
    }

    private sealed class GatedAuthStore(IAuthStore inner) : IAuthStore
    {
        public Func<Task>? BeforeCreateLegacySession { get; set; }
        public Func<Task>? AfterCreateLegacySession { get; set; }
        public Task<bool> IsActiveAccountAsync(Guid id, CancellationToken ct) => inner.IsActiveAccountAsync(id, ct);
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid id, CancellationToken ct) => inner.CreateSessionAsync(id, ct);
        public async Task<(string Token, AuthSession Session)?> CreateLegacySessionAsync(Guid id, CancellationToken ct)
        {
            if (BeforeCreateLegacySession is { } before) await before();
            var result = await inner.CreateLegacySessionAsync(id, ct);
            if (AfterCreateLegacySession is { } after) await after();
            return result;
        }
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken ct) => inner.ResolveSessionAsync(token, ct);
        public Task RevokeSessionAsync(string token, CancellationToken ct) => inner.RevokeSessionAsync(token, ct);
        public Task<int> RevokeOtherSessionsAsync(Guid id, string token, CancellationToken ct) => inner.RevokeOtherSessionsAsync(id, token, ct);
        public Task<bool> HasOwnerAccessAsync(Guid id, Guid vault, CancellationToken ct) => inner.HasOwnerAccessAsync(id, vault, ct);
        public Task<bool> HasAnyOwnerAccessAsync(Guid id, CancellationToken ct) => inner.HasAnyOwnerAccessAsync(id, ct);
    }

    private sealed class IdentitySecretProtector : ITotpSecretProtector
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
