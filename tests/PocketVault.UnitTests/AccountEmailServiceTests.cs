// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.UnitTests;

public sealed class AccountEmailServiceTests
{
    [Fact]
    public void Password_reset_token_lifetime_must_stay_between_five_and_thirty_minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(7), new AccountEmailOptions(7).ResetTokenLifetime);
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccountEmailOptions(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccountEmailOptions(31));
    }

    [Fact]
    public void New_account_identity_defaults_to_unverified()
    {
        var identity = new AccountIdentity(Guid.NewGuid(), null, null, false);

        Assert.False(identity.EmailVerified);
    }

    [Fact]
    public async Task Historical_verified_account_without_current_proof_can_request_reverification()
    {
        var store = new FakeStore
        {
            Identity = new AccountIdentity(Guid.NewGuid(), AccountEmail.Normalize("legacy@example.test"), null, true, true)
        };
        var service = new AccountEmailService(store, store, store, new PasswordHasher<AccountIdentity>(),
            "https://pocketvault.pt", new FixedTimeProvider(DateTimeOffset.Parse("2026-11-02T12:00:00Z")));

        await service.RequestVerificationAsync("legacy@example.test", CancellationToken.None);

        Assert.Single(store.Messages);
        Assert.Contains("#verify=", store.Messages[0].HtmlBody);
        Assert.True(store.Messages[0].IncludeBrandLogo);
    }

    [Fact]
    public async Task Password_reset_request_only_queues_normalized_input_without_looking_up_the_account()
    {
        var store = new FakeStore { Identity = new AccountIdentity(Guid.NewGuid(),
            AccountEmail.Normalize("user@example.test"), "synthetic-hash", false, true) };
        var clock = new FixedTimeProvider(DateTimeOffset.Parse("2026-11-05T12:00:00Z"));
        var service = new AccountEmailService(store, store, store, new PasswordHasher<AccountIdentity>(),
            "https://pocketvault.pt", clock);

        await service.RequestPasswordResetAsync("User@example.test", EmailLanguage.English, CancellationToken.None);
        await service.RequestPasswordResetAsync("not-an-email", EmailLanguage.English, CancellationToken.None);

        var queued = Assert.Single(store.ResetRequests);
        Assert.Equal("USER@EXAMPLE.TEST", queued.Request.EmailNormalized);
        Assert.Equal(EmailLanguage.English, queued.Request.Language);
        Assert.Equal(clock.GetUtcNow(), queued.At);
        Assert.Equal(0, store.FindByEmailCalls);
        Assert.Equal(0, store.ProofCheckCalls);
        Assert.Empty(store.Messages);
    }

    [Fact]
    public async Task Recovery_code_is_hashed_and_passed_to_the_atomic_email_change_write()
    {
        var store = new FakeStore();
        var account = new AccountIdentity(Guid.NewGuid(), AccountEmail.Normalize("user@example.test"), null, true, true);
        var hasher = new PasswordHasher<AccountIdentity>();
        const string password = "Synthetic account password 123!";
        store.Identity = account with { PasswordHash = hasher.HashPassword(account, password) };
        var service = new AccountEmailService(store, store, store, hasher, "https://pocketvault.pt",
            new FixedTimeProvider(DateTimeOffset.Parse("2026-11-02T12:00:00Z")));
        const string recoveryCode = "RRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRRR";

        Assert.True(await service.RequestEmailChangeWithRecoveryCodeAsync(store.Identity.AccountId, password,
            "new@example.test", recoveryCode, CancellationToken.None));

        Assert.Equal(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(recoveryCode)), store.LastRecoveryCodeHash);
        Assert.Single(store.Messages);
        Assert.True(store.Messages[0].IncludeBrandLogo);
    }

    [Fact]
    public async Task Recovery_is_non_enumerating_and_reset_token_is_hashed_expiring_and_single_use()
    {
        var store = new FakeStore { CurrentEmailProof = true };
        var account = new AccountIdentity(Guid.NewGuid(), AccountEmail.Normalize("user@example.test"), null, true, true);
        var hasher = new PasswordHasher<AccountIdentity>();
        account = account with { PasswordHash = hasher.HashPassword(account, "Synthetic account password 123!") };
        store.Identity = account;
        var sender = store;
        var clock = new FixedTimeProvider(DateTimeOffset.Parse("2026-11-02T12:00:00Z"));
        var service = new AccountEmailService(store, store, store, hasher, "https://pocketvault.pt", clock);

        await service.RequestPasswordResetAsync("missing@example.test", CancellationToken.None);
        Assert.Empty(sender.Messages);
        await service.RequestPasswordResetAsync("user@example.test", CancellationToken.None);
        Assert.Equal(2, store.ResetRequests.Count);
        await service.ProcessQueuedPasswordResetRequestAsync(store.ResetRequests[0].Request, CancellationToken.None);
        await service.ProcessQueuedPasswordResetRequestAsync(store.ResetRequests[1].Request, CancellationToken.None);
        Assert.Single(sender.Messages);
        var html = sender.Messages[0].HtmlBody;
        Assert.Equal(TimeSpan.FromMinutes(30), store.ExpiresUtc - clock.GetUtcNow());
        Assert.Contains("válida durante 30 minutos", System.Net.WebUtility.HtmlDecode(html));
        Assert.Contains("pede outra na página de recuperação da password", sender.Messages[0].TextBody, StringComparison.OrdinalIgnoreCase);
        var resetLink = sender.Messages[0].TextBody.Split("Redefinir password: ", 2)[1].Split('\n')[0];
        Assert.StartsWith("https://pocketvault.pt/account/password-reset#reset=", resetLink, StringComparison.Ordinal);
        Assert.Contains("não altera nem recupera a password principal ou a chave do teu cofre", sender.Messages[0].TextBody, StringComparison.OrdinalIgnoreCase);
        var token = html.Split("#reset=", StringSplitOptions.None)[1].Split('"')[0];
        Assert.Equal(43, token.Length);
        Assert.True(CryptographicOperations.FixedTimeEquals(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token)), store.LastHash!));

        Assert.True(await service.ResetPasswordAsync(token, "Synthetic new account password 456!", CancellationToken.None));
        Assert.False(await service.ResetPasswordAsync(token, "Synthetic next account password 789!", CancellationToken.None));
        var changed = store.Identity!;
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(changed, changed.PasswordHash!, "Synthetic new account password 456!"));
        Assert.Equal(2, sender.Messages.Count);
        Assert.True(sender.Messages[0].IncludeBrandLogo);
        Assert.True(sender.Messages[1].IncludeBrandLogo);
        Assert.False(sender.Messages[1].TextBody.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Account_password_reset_requires_current_email_proof_not_the_historical_flag()
    {
        var store = new FakeStore();
        var identity = new AccountIdentity(Guid.NewGuid(), AccountEmail.Normalize("user@example.test"), null, true, true);
        var hasher = new PasswordHasher<AccountIdentity>();
        store.Identity = identity with { PasswordHash = hasher.HashPassword(identity, "Synthetic account password 123!") };
        var service = new AccountEmailService(store, store, store, hasher, "https://pocketvault.pt",
            new FixedTimeProvider(DateTimeOffset.Parse("2026-11-02T12:00:00Z")));

        await service.RequestPasswordResetAsync("user@example.test", CancellationToken.None);
        Assert.Empty(store.Messages);

        store.CurrentEmailProof = true;
        await service.ProcessQueuedPasswordResetRequestAsync(store.ResetRequests[0].Request, CancellationToken.None);
        Assert.Single(store.Messages);
        Assert.Contains("#reset=", store.Messages[0].HtmlBody);
    }

    [Fact]
    public async Task English_password_reset_uses_localized_copy_and_configured_lifetime()
    {
        var store = new FakeStore { CurrentEmailProof = true };
        var identity = new AccountIdentity(Guid.NewGuid(), AccountEmail.Normalize("user@example.test"), null, true, true);
        var hasher = new PasswordHasher<AccountIdentity>();
        store.Identity = identity with { PasswordHash = hasher.HashPassword(identity, "Synthetic account password 123!") };
        var service = new AccountEmailService(store, store, store, hasher, "https://pocketvault.pt",
            new FixedTimeProvider(DateTimeOffset.Parse("2026-11-02T12:00:00Z")), options: new AccountEmailOptions(12));

        await service.RequestPasswordResetAsync("user@example.test", EmailLanguage.English, CancellationToken.None);
        Assert.Empty(store.Messages);
        await service.ProcessQueuedPasswordResetRequestAsync(store.ResetRequests[0].Request, CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(12), store.ExpiresUtc - DateTimeOffset.Parse("2026-11-02T12:00:00Z"));
        Assert.Contains("only changes your account password", store.Messages[0].TextBody, StringComparison.Ordinal);
        Assert.Contains("vault master password", store.Messages[0].TextBody, StringComparison.Ordinal);
        Assert.Contains("https://pocketvault.pt/en/account/password-reset#reset=", store.Messages[0].TextBody, StringComparison.Ordinal);
        var token = store.Messages[0].TextBody.Split("#reset=", 2)[1].Split('\n')[0];
        Assert.True(await service.ResetPasswordAsync(token, "Synthetic replacement account password 2026!", EmailLanguage.English,
            CancellationToken.None));
        Assert.Contains("password you use to sign in to PocketVault has changed", store.Messages[1].TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Expired_reset_token_is_rejected_without_changing_the_account_password()
    {
        var store = new FakeStore { CurrentEmailProof = true };
        var hasher = new PasswordHasher<AccountIdentity>();
        var identity = new AccountIdentity(Guid.NewGuid(), AccountEmail.Normalize("expiry@example.test"), null, true, true);
        const string current = "Synthetic current account password 123!";
        identity = identity with { PasswordHash = hasher.HashPassword(identity, current) };
        store.Identity = identity;
        var queue = store;
        var clock = new FixedTimeProvider(DateTimeOffset.Parse("2026-11-02T12:00:00Z"));
        var service = new AccountEmailService(store, store, store, hasher, "https://pocketvault.pt", clock);

        await service.RequestPasswordResetAsync("expiry@example.test", CancellationToken.None);
        await service.ProcessQueuedPasswordResetRequestAsync(store.ResetRequests[0].Request, CancellationToken.None);
        var token = queue.Messages[0].HtmlBody.Split("#reset=", StringSplitOptions.None)[1].Split('"')[0];
        clock.Advance(TimeSpan.FromMinutes(31));

        Assert.False(await service.ResetPasswordAsync(token, "Synthetic next account password 456!", CancellationToken.None));
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(store.Identity!, store.Identity!.PasswordHash!, current));
        Assert.Single(queue.Messages);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }

    private sealed class FakeStore : IAccountIdentityStore, IAccountEmailStore, IAccountPasswordResetRequestQueue
    {
        public List<TransactionalEmail> Messages { get; } = [];
        public List<(AccountPasswordResetWorkItem Request, DateTimeOffset At)> ResetRequests { get; } = [];
        public DateTimeOffset ExpiresUtc => _expires;
        public AccountIdentity? Identity { get; set; }
        public bool CurrentEmailProof { get; set; }
        public byte[]? LastHash { get; private set; }
        public byte[]? LastRecoveryCodeHash { get; private set; }
        public int FindByEmailCalls { get; private set; }
        public int ProofCheckCalls { get; private set; }
        private AccountEmailToken? _token;
        private DateTimeOffset _expires;
        private bool _consumed;
        public Task EnqueueAsync(AccountPasswordResetWorkItem request, DateTimeOffset now, CancellationToken cancellationToken)
        { ResetRequests.Add((request, now)); return Task.CompletedTask; }
        public Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken)
        { FindByEmailCalls++; return Task.FromResult(Identity?.EmailNormalized == emailNormalized ? Identity : null); }
        public Task<AccountIdentity?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(Identity?.AccountId == accountId ? Identity : null);
        public Task<bool> HasCurrentEmailProofAsync(Guid accountId, CancellationToken cancellationToken)
        { ProofCheckCalls++; return Task.FromResult(Identity?.AccountId == accountId && CurrentEmailProof); }
        public Task<bool> CreateTokenAsync(Guid accountId, string purpose, string? targetEmail, byte[] tokenHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken, TransactionalEmail message, TransactionalEmail? notice = null, string? expectedEmail = null, string? expectedPasswordHash = null, byte[]? recoveryCodeHash = null)
        {
            Messages.Add(message);
            LastHash = tokenHash.ToArray(); LastRecoveryCodeHash = recoveryCodeHash?.ToArray(); _token = new AccountEmailToken(accountId, purpose, targetEmail, Identity!.EmailNormalized!); _expires = expiresUtc; _consumed = false; return Task.FromResult(true);
        }
        public Task<AccountEmailToken?> FindEmailTokenAsync(byte[] tokenHash, string purpose, DateTimeOffset now, CancellationToken cancellationToken)
        {
            var valid = !_consumed && _token?.Purpose == purpose && _expires > now && CryptographicOperations.FixedTimeEquals(LastHash!, tokenHash);
            return Task.FromResult(valid ? _token : null);
        }
        public Task<bool> ChangePasswordAsync(Guid accountId, string? expectedHash, string newHash, DateTimeOffset now, CancellationToken cancellationToken, TransactionalEmail? notice = null)
        {
            var identity = Identity;
            if (identity is null || identity.PasswordHash != expectedHash) return Task.FromResult(false);
            Identity = identity with { PasswordHash = newHash };
            if (notice is not null) Messages.Add(notice);
            return Task.FromResult(true);
        }
        public async Task<bool> ApplyEmailTokenAsync(byte[] tokenHash, string purpose, string? expectedHash, string? newHash, DateTimeOffset now, CancellationToken cancellationToken, TransactionalEmail? notice = null)
        {
            if (await FindEmailTokenAsync(tokenHash, purpose, now, cancellationToken) is null) return false;
            if (purpose == "reset" && !await ChangePasswordAsync(Identity!.AccountId, expectedHash, newHash!, now, cancellationToken, notice)) return false;
            if (purpose == "verify") Identity = Identity! with { EmailVerified = true };
            _consumed = true;
            return true;
        }
        public Task<Guid?> CreatePasswordLoginChallengeAsync(Guid accountId, string expectedPasswordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized, string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep, Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> UpgradeLegacyAccountAsync(Guid accountId, Guid initialVaultId, string emailNormalized, string passwordHash, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Guid?> CreateLoginChallengeAsync(Guid accountId, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
