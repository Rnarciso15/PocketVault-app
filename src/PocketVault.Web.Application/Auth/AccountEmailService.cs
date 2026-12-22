// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Application.Auth;

public sealed class AccountEmailService(
    IAccountIdentityStore identities,
    IAccountEmailStore store,
    IAccountPasswordResetRequestQueue passwordResetQueue,
    IPasswordHasher<AccountIdentity> passwordHasher,
    string publicOrigin,
    TimeProvider? time = null,
    ILogger<AccountEmailService>? logger = null,
    AccountEmailOptions? options = null)
{
    public Task RequestVerificationAsync(string? email, CancellationToken ct) => RequestVerificationAsync(email, EmailLanguage.PortuguesePortugal, ct);
    public Task RequestVerificationAsync(string? email, EmailLanguage language, CancellationToken ct) => SafelyAsync(async () => { await RequestVerificationCoreAsync(email, language, ct).ConfigureAwait(false); return true; }, ct);
    public Task RequestPasswordResetAsync(string? email, CancellationToken ct) => RequestPasswordResetAsync(email, EmailLanguage.PortuguesePortugal, ct);
    public Task RequestPasswordResetAsync(string? email, EmailLanguage language, CancellationToken ct) => SafelyAsync(async () =>
    {
        var normalized = AccountEmail.Normalize(email);
        if (normalized is null) return true;
        await passwordResetQueue.EnqueueAsync(new AccountPasswordResetWorkItem(normalized, language), _time.GetUtcNow(), ct).ConfigureAwait(false);
        return true;
    }, ct);
    public Task ProcessQueuedPasswordResetRequestAsync(AccountPasswordResetWorkItem request, CancellationToken ct)
    {
        if (AccountEmail.Normalize(request.EmailNormalized) != request.EmailNormalized
            || request.Language is not (EmailLanguage.PortuguesePortugal or EmailLanguage.English))
            throw new InvalidDataException("The queued account password reset request is invalid.");
        return RequestPasswordResetCoreAsync(request.EmailNormalized, request.Language, ct);
    }
    public Task<bool> ConfirmEmailAsync(string? token, CancellationToken ct) => SafelyAsync(() => ConfirmEmailCoreAsync(token, ct), ct);
    public Task<bool> ResetPasswordAsync(string? token, string? newPassword, CancellationToken ct) => ResetPasswordAsync(token, newPassword, EmailLanguage.PortuguesePortugal, ct);
    public Task<bool> ResetPasswordAsync(string? token, string? newPassword, EmailLanguage language, CancellationToken ct) => SafelyAsync(() => ResetPasswordCoreAsync(token, newPassword, language, ct), ct);
    public Task<bool> ChangePasswordAsync(Guid accountId, string? currentPassword, string? newPassword, CancellationToken ct) => SafelyAsync(() => ChangePasswordCoreAsync(accountId, currentPassword, newPassword, ct), ct);
    public Task<bool> VerifyCurrentPasswordAsync(Guid accountId, string? currentPassword, CancellationToken ct) => SafelyAsync(() => VerifyCurrentPasswordCoreAsync(accountId, currentPassword, ct), ct);
    public Task<bool> RequestEmailChangeAsync(Guid accountId, string? currentPassword, string? newEmail, CancellationToken ct) => SafelyAsync(() => RequestEmailChangeCoreAsync(accountId, currentPassword, newEmail, null, ct), ct);
    public Task<bool> RequestEmailChangeWithRecoveryCodeAsync(Guid accountId, string? currentPassword, string? newEmail, string? recoveryCode, CancellationToken ct) => SafelyAsync(async () =>
    {
        if (!AccountRecoveryCodeService.TryHash(recoveryCode, out var recoveryCodeHash)) return false;
        try { return await RequestEmailChangeCoreAsync(accountId, currentPassword, newEmail, recoveryCodeHash, ct).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(recoveryCodeHash); }
    }, ct);
    public Task<bool> ConfirmEmailChangeAsync(string? token, CancellationToken ct) => SafelyAsync(() => ConfirmEmailChangeCoreAsync(token, ct), ct);

    private async Task<bool> SafelyAsync(Func<Task<bool>> action, CancellationToken ct)
    {
        try { return await action().ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            logger?.LogWarning(new EventId(4521, "AccountEmailUnavailable"), "Account email operation unavailable.");
            return false;
        }
    }

    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(30);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly AccountEmailOptions _options = options ?? new();
    private readonly Uri _origin = ValidateOrigin(publicOrigin);

    private async Task RequestVerificationCoreAsync(string? email, EmailLanguage language, CancellationToken ct)
    {
        var account = await FindAsync(email, ct).ConfigureAwait(false);
        if (account is null || account.EmailNormalized is null
            || await identities.HasCurrentEmailProofAsync(account.AccountId, ct).ConfigureAwait(false)) return;
        await IssueAsync(account, "verify", null, AccountEmailKind.Verify, ct, language: language).ConfigureAwait(false);
    }

    private async Task RequestPasswordResetCoreAsync(string? email, EmailLanguage language, CancellationToken ct)
    {
        var account = await FindAsync(email, ct).ConfigureAwait(false);
        if (account is null || account.EmailNormalized is null || account.PasswordHash is null
            || !await identities.HasCurrentEmailProofAsync(account.AccountId, ct).ConfigureAwait(false)) return;
        await IssueAsync(account, "reset", null, AccountEmailKind.Reset, ct, language: language, validity: _options.ResetTokenLifetime).ConfigureAwait(false);
    }

    private Task<bool> ConfirmEmailCoreAsync(string? token, CancellationToken ct) => ApplyAsync(token, "verify", null, null, null, ct);

    private async Task<bool> ResetPasswordCoreAsync(string? token, string? newPassword, EmailLanguage language, CancellationToken ct)
    {
        if (!ValidPassword(newPassword) || !TryHash(token, out var digest)) return false;
        try
        {
            var pending = await store.FindEmailTokenAsync(digest, "reset", _time.GetUtcNow(), ct).ConfigureAwait(false);
            if (pending is null) return false;
            var identity = await identities.FindByAccountIdAsync(pending.AccountId, ct).ConfigureAwait(false);
            if (identity?.PasswordHash is null) return false;
            var hash = passwordHasher.HashPassword(identity, newPassword!);
            var applied = await store.ApplyEmailTokenAsync(digest, "reset", identity.PasswordHash, hash, _time.GetUtcNow(), ct,
                Notice(pending.Email, AccountEmailKind.PasswordChanged, language)).ConfigureAwait(false);
            if (applied) logger?.LogInformation(new EventId(4522, "AccountPasswordResetCompleted"), "Account password reset completed.");
            return applied;
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    private async Task<bool> ChangePasswordCoreAsync(Guid accountId, string? currentPassword, string? newPassword, CancellationToken ct)
    {
        if (accountId == Guid.Empty || !ValidPassword(newPassword)) return false;
        var identity = await identities.FindByAccountIdAsync(accountId, ct).ConfigureAwait(false);
        if (identity?.PasswordHash is null || string.IsNullOrEmpty(currentPassword) || currentPassword.Length > 256) return false;
        var result = passwordHasher.VerifyHashedPassword(identity, identity.PasswordHash, currentPassword);
        if (result is not (PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded)) return false;
        var hash = passwordHasher.HashPassword(identity, newPassword!);
        return await store.ChangePasswordAsync(accountId, identity.PasswordHash, hash, _time.GetUtcNow(), ct,
            Notice(identity.EmailNormalized!, AccountEmailKind.PasswordChanged)).ConfigureAwait(false);
    }

    private async Task<bool> VerifyCurrentPasswordCoreAsync(Guid accountId, string? currentPassword, CancellationToken ct)
    {
        if (accountId == Guid.Empty || string.IsNullOrEmpty(currentPassword) || currentPassword.Length > 256) return false;
        var identity = await identities.FindByAccountIdAsync(accountId, ct).ConfigureAwait(false);
        if (identity?.PasswordHash is null) return false;
        var result = passwordHasher.VerifyHashedPassword(identity, identity.PasswordHash, currentPassword);
        return result is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
    }

    private async Task<bool> RequestEmailChangeCoreAsync(Guid accountId, string? currentPassword, string? newEmail,
        byte[]? recoveryCodeHash, CancellationToken ct)
    {
        var normalized = AccountEmail.Normalize(newEmail);
        if (accountId == Guid.Empty || normalized is null) return false;
        var identity = await identities.FindByAccountIdAsync(accountId, ct).ConfigureAwait(false);
        if (identity?.PasswordHash is null || identity.EmailNormalized is null || string.IsNullOrEmpty(currentPassword) || currentPassword.Length > 256) return false;
        if (identity.EmailNormalized == normalized || passwordHasher.VerifyHashedPassword(identity, identity.PasswordHash, currentPassword)
            is not (PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded)) return false;
        return await IssueAsync(identity, "change-email", normalized, AccountEmailKind.VerifyNewAddress, ct, recoveryCodeHash).ConfigureAwait(false);
    }

    private async Task<bool> ConfirmEmailChangeCoreAsync(string? token, CancellationToken ct)
    {
        if (!TryHash(token, out var digest)) return false;
        try
        {
            var pending = await store.FindEmailTokenAsync(digest, "change-email", _time.GetUtcNow(), ct).ConfigureAwait(false);
            if (pending?.TargetEmail is null || AccountEmail.Normalize(pending.TargetEmail) != pending.TargetEmail) return false;
            return await store.ApplyEmailTokenAsync(digest, "change-email", null, null, _time.GetUtcNow(), ct,
                Notice(pending.Email, AccountEmailKind.AddressChanged)).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    private async Task<AccountIdentity?> FindAsync(string? email, CancellationToken ct)
    {
        var normalized = AccountEmail.Normalize(email);
        return normalized is null ? null : await identities.FindByEmailAsync(normalized, ct).ConfigureAwait(false);
    }

    private async Task<bool> IssueAsync(AccountIdentity identity, string purpose, string? targetEmail, AccountEmailKind kind, CancellationToken ct, byte[]? recoveryCodeHash = null, EmailLanguage language = EmailLanguage.PortuguesePortugal,
        TimeSpan? validity = null)
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        CryptographicOperations.ZeroMemory(bytes);
        var now = _time.GetUtcNow();
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(token));
        var query = purpose switch { "verify" => "verify", "reset" => "reset", _ => "change-email" };
        var path = purpose == "reset" && language == EmailLanguage.English ? "/en/account/password-reset"
            : purpose == "reset" ? "/account/password-reset" : "/account/recovery";
        var uri = new UriBuilder(_origin) { Path = path, Query = "", Fragment = $"{query}={Uri.EscapeDataString(token)}" }.Uri.ToString();
        var lifetime = validity ?? TokenLifetime;
        var template = PocketVaultEmailCopy.Render(kind, language, uri, lifetime);
        var message = new TransactionalEmail(purpose == "change-email" ? targetEmail! : identity.EmailNormalized!,
            template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo);
        try
        {
            return await store.CreateTokenAsync(identity.AccountId, purpose, targetEmail, hash, now, now.Add(lifetime), ct, message,
                purpose == "change-email" ? Notice(identity.EmailNormalized!, AccountEmailKind.AddressChangeRequested, language) : null,
                identity.EmailNormalized, identity.PasswordHash, recoveryCodeHash).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    private async Task<bool> ApplyAsync(string? token, string purpose, string? expectedHash, string? newHash, TransactionalEmail? notice, CancellationToken ct)
    {
        if (!TryHash(token, out var digest)) return false;
        try { return await store.ApplyEmailTokenAsync(digest, purpose, expectedHash, newHash, _time.GetUtcNow(), ct, notice).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    private static bool TryHash(string? token, out byte[] hash)
    {
        hash = [];
        if (token is not { Length: 43 } || token.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))) return false;
        hash = SHA256.HashData(Encoding.ASCII.GetBytes(token));
        return true;
    }

    private static TransactionalEmail Notice(string email, AccountEmailKind kind,
        EmailLanguage language = EmailLanguage.PortuguesePortugal)
    {
        var template = PocketVaultEmailCopy.Render(kind, language);
        return new(email, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo);
    }

    private static bool ValidPassword(string? password) => password is { Length: >= 12 and <= 256 };

    private static Uri ValidateOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, "pocketvault.pt", StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("The account email public origin must use the PocketVault HTTPS origin.");
        return uri;
    }
}
