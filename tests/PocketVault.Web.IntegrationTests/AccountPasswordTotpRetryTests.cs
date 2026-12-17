// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountPasswordTotpRetryTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _vaultId = Guid.NewGuid();
    private SqlServerAuthStore _store = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _store = new SqlServerAuthStore(_fixture.ConnectionString);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task WrongTotpDoesNotConsumeLoginChallengeAndCorrectCodeCanBeRetried()
    {
        var now = DateTimeOffset.UtcNow;
        var clock = new FrozenTimeProvider(now);
        const string email = "totp-retry@example.test";
        const string password = "Synthetic account password 2026!";
        var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(20);
        var protector = new IdentityTotpSecretProtector();
        try
        {
            var hasher = new PasswordHasher<AccountIdentity>();
            var hash = hasher.HashPassword(new AccountIdentity(Guid.NewGuid(), email, null, false), password);
            var pending = await _store.CreatePendingRegistrationAsync(_vaultId, AccountEmail.Normalize(email)!, hash,
                now, now.AddMinutes(10), CancellationToken.None);
            Assert.NotNull(pending);

            var totpStore = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
            var protectedSecret = protector.Protect(secret);
            var enrollmentId = await totpStore.CreateRegistrationEnrollmentAsync(pending!.RegistrationId, protectedSecret, CancellationToken.None);
            var enrollmentStep = TotpVerification.StepOf(now.ToUnixTimeSeconds()) - 2;
            var accountId = await _store.CompletePendingRegistrationAsync(pending.RegistrationId, enrollmentId,
                enrollmentStep, _vaultId, now, CancellationToken.None);
            Assert.NotNull(accountId);

            var totp = new TotpAccountService(totpStore, _store, protector, new EmptyQrRenderer(),
                NullLogger<TotpAccountService>.Instance, clock);
            var recoveryCodes = new AccountRecoveryCodeService(_store);
            var login = new AccountPasswordService(_store, hasher, totp, clock);
            var challenge = await login.BeginAsync(email, password, CancellationToken.None);
            var unix = now.ToUnixTimeSeconds();
            var validSteps = Enumerable.Range(-1, 3)
                .Select(offset => Totp.Compute(secret, unix + offset * TotpVerification.PeriodSeconds))
                .ToHashSet(StringComparer.Ordinal);
            var wrongCode = Enumerable.Range(0, 1_000_000)
                .Select(value => value.ToString("D6", System.Globalization.CultureInfo.InvariantCulture))
                .First(code => !validSteps.Contains(code));

            var rejected = await login.CompleteTotpAsync(challenge.ChallengeId, wrongCode, CancellationToken.None);
            Assert.Equal(TotpSignInOutcome.Rejected, rejected.Outcome);
            var accepted = await login.CompleteTotpAsync(challenge.ChallengeId,
                Totp.Compute(secret, unix), CancellationToken.None);
            Assert.Equal(TotpSignInOutcome.Signed, accepted.Outcome);

            var lockChallenge = await login.BeginAsync(email, password, CancellationToken.None);
            AccountPasswordLoginResult? lastAttempt = null;
            for (var attempt = 0; attempt < TotpPolicy.MaximumFailures; attempt++)
                lastAttempt = await login.CompleteTotpAsync(lockChallenge.ChallengeId, wrongCode, CancellationToken.None);
            Assert.Equal(TotpSignInOutcome.Locked, lastAttempt?.Outcome);

            var challengeWhileLocked = await login.BeginAsync(email, password, CancellationToken.None);
            var lockedAttempt = await login.CompleteTotpAsync(challengeWhileLocked.ChallengeId,
                Totp.Compute(secret, unix), CancellationToken.None);
            Assert.Equal(TotpSignInOutcome.Locked, lockedAttempt.Outcome);

            var recoverySet = await recoveryCodes.IssueAsync(accountId.Value, CancellationToken.None);
            var recoveryChallenge = await login.BeginAsync(email, password, CancellationToken.None);
            var recovered = await login.CompleteRecoveryCodeAsync(recoveryChallenge.ChallengeId, recoverySet[0], CancellationToken.None);
            Assert.Equal(TotpSignInOutcome.Signed, recovered.Outcome);
            var reusedChallenge = await login.BeginAsync(email, password, CancellationToken.None);
            var reusedCode = await login.CompleteRecoveryCodeAsync(reusedChallenge.ChallengeId, recoverySet[0], CancellationToken.None);
            Assert.Equal(TotpSignInOutcome.Rejected, reusedCode.Outcome);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(secret);
        }
    }

    private sealed class IdentityTotpSecretProtector : ITotpSecretProtector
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
