// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;

using System.Security.Cryptography;
using PocketVault.Core.Cryptography;

namespace PocketVault.Web.Application.Auth;

public sealed record TotpEnrollmentStart(Guid EnrollmentId, string Secret, string OtpAuthUri, string[] QrRows);

public enum TotpSignInOutcome { Signed, Rejected, Locked }

public sealed record TotpSignIn(TotpSignInOutcome Outcome, string? Token, AuthSession? Session);
public sealed record TotpAuthentication(TotpSignInOutcome Outcome, Guid? AccountId);

/// <summary>
/// The account's TOTP (ADR-0033): registering an authenticator and signing in with its code. The
/// codes and the secret pass through here and are never logged; only the kind of failure is.
/// </summary>
public sealed class TotpAccountService(ITotpStore store, IAuthStore auth, ITotpSecretProtector protector, ITotpQrRenderer qr, ILogger<TotpAccountService> log, TimeProvider? time = null)
{
    private const int SecretBytes = 20;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public const string Issuer = "PocketVault";
    public const string AccountLabel = "Owner";

    /// <summary>Inscrição com o mesmo formato mas sem nada guardado: a confirmação falha como com um código errado.</summary>
    public TotpEnrollmentStart BeginDecoyRegistrationEnrollment()
    {
        var secret = RandomNumberGenerator.GetBytes(SecretBytes);
        try { return Describe(RandomIdentifier.NewGuid(), secret); }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private TotpEnrollmentStart Describe(Guid enrollmentId, byte[] secret)
    {
        var text = Base32.Encode(secret);
        var uri = $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(AccountLabel)}?secret={text}&issuer={Uri.EscapeDataString(Issuer)}&algorithm=SHA1&digits={TotpVerification.Digits}&period={TotpVerification.PeriodSeconds}";
        return new TotpEnrollmentStart(enrollmentId, text, uri, qr.Rows(uri));
    }

    public async Task<TotpEnrollmentStart> BeginRegistrationEnrollmentAsync(Guid registrationId, CancellationToken cancellationToken)
    {
        if (registrationId == Guid.Empty) throw new ArgumentException("A registration ID is required.", nameof(registrationId));
        var secret = RandomNumberGenerator.GetBytes(SecretBytes);
        byte[]? protectedSecret = null;
        try
        {
            protectedSecret = protector.Protect(secret);
            var enrollment = await store.CreateRegistrationEnrollmentAsync(registrationId, protectedSecret, cancellationToken).ConfigureAwait(false);
            return Describe(enrollment, secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret);
        }
    }

    public async Task<(string Token, AuthSession Session)?> ConfirmPendingRegistrationAsync(Guid registrationId, Guid enrollmentId,
        string? code, IAccountIdentityStore accounts, Guid initialVaultId, CancellationToken cancellationToken)
    {
        var protectedSecret = await store.FindRegistrationEnrollmentSecretAsync(registrationId, enrollmentId, cancellationToken).ConfigureAwait(false);
        var secret = protectedSecret is null ? null : protector.Unprotect(protectedSecret);
        try
        {
            var step = secret is null ? null : TotpVerification.FindMatchingStep(secret, code, _time.GetUtcNow().ToUnixTimeSeconds());
            if (step is null) { AuthEvents.TotpRejected(log, "EnrollmentCode"); return null; }
            var accountId = await accounts.CompletePendingRegistrationAsync(registrationId, enrollmentId, step.Value,
                initialVaultId, _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            if (accountId is null) { AuthEvents.TotpRejected(log, "EnrollmentNotAllowed"); return null; }
            AuthEvents.TotpEnrolled(log);
            return await auth.CreateSessionAsync(accountId.Value, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (secret is not null) CryptographicOperations.ZeroMemory(secret);
            if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret);
        }
    }

    /// <summary>Starts a registration, or returns null when this caller may not (the same answer as "no").</summary>
    public async Task<TotpEnrollmentStart?> BeginEnrollmentAsync(EnrollmentAuthority authority, CancellationToken cancellationToken)
    {
        if (!await store.CanBeginAsync(authority, cancellationToken)) return null;
        var secret = RandomNumberGenerator.GetBytes(SecretBytes);
        try
        {
            var enrollment = await store.CreateEnrollmentAsync((authority as EnrollmentAuthority.Session)?.AccountId, protector.Protect(secret), cancellationToken);
            var text = Base32.Encode(secret);
            var uri = $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(AccountLabel)}?secret={text}&issuer={Uri.EscapeDataString(Issuer)}&algorithm=SHA1&digits={TotpVerification.Digits}&period={TotpVerification.PeriodSeconds}";
            return new TotpEnrollmentStart(enrollment, text, uri, qr.Rows(uri));
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    /// <summary>Finishes a registration with a code from the authenticator just set up; success signs the caller in.</summary>
    public async Task<(string Token, AuthSession Session)?> ConfirmEnrollmentAsync(Guid enrollmentId, string? code, EnrollmentAuthority authority, CancellationToken cancellationToken)
    {
        var protectedSecret = await store.FindEnrollmentSecretAsync(enrollmentId, authority, cancellationToken);
        var secret = protectedSecret is null ? null : protector.Unprotect(protectedSecret);
        try
        {
            var step = secret is null ? null : TotpVerification.FindMatchingStep(secret, code, _time.GetUtcNow().ToUnixTimeSeconds());
            if (step is null) { AuthEvents.TotpRejected(log, "EnrollmentCode"); return null; }
            var session = await store.ConfirmEnrollmentAsync(enrollmentId, authority, step.Value, cancellationToken);
            if (session is null) { AuthEvents.TotpRejected(log, "EnrollmentNotAllowed"); return null; }
            AuthEvents.TotpEnrolled(log);
            return session;
        }
        finally { if (secret is not null) CryptographicOperations.ZeroMemory(secret); }
    }

    public async Task<TotpSignIn> SignInAsync(string? code, CancellationToken cancellationToken)
    {
        var authentication = await AuthenticateLegacyAsync(code, cancellationToken);
        if (authentication.Outcome != TotpSignInOutcome.Signed)
            return new TotpSignIn(authentication.Outcome, null, null);

        var createdSession = await auth.CreateLegacySessionAsync(authentication.AccountId!.Value, cancellationToken).ConfigureAwait(false);
        return createdSession is { } session
            ? new TotpSignIn(TotpSignInOutcome.Signed, session.Token, session.Session)
            : new TotpSignIn(TotpSignInOutcome.Rejected, null, null);
    }

    private async Task<TotpAuthentication> AuthenticateLegacyAsync(string? code, CancellationToken cancellationToken)
    {
        var unix = _time.GetUtcNow().ToUnixTimeSeconds();
        var attempt = await store.AttemptLegacyLoginAsync(protectedSecret =>
        {
            var secret = protector.Unprotect(protectedSecret);
            if (secret is null) return null;
            try { return TotpVerification.FindMatchingStep(secret, code, unix); }
            finally { CryptographicOperations.ZeroMemory(secret); }
        }, cancellationToken).ConfigureAwait(false);

        return attempt.Outcome switch
        {
            TotpAttemptOutcome.Signed => new TotpAuthentication(TotpSignInOutcome.Signed, attempt.AccountId),
            TotpAttemptOutcome.Locked or TotpAttemptOutcome.LockedNow => new TotpAuthentication(TotpSignInOutcome.Locked, null),
            _ => new TotpAuthentication(TotpSignInOutcome.Rejected, null)
        };
    }

    public async Task<TotpAuthentication> AuthenticateAccountAsync(Guid accountId, string? code, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return new TotpAuthentication(TotpSignInOutcome.Rejected, null);
        var unix = _time.GetUtcNow().ToUnixTimeSeconds();
        var attempt = await store.AttemptAccountLoginAsync(accountId, protectedSecret =>
        {
            var secret = protector.Unprotect(protectedSecret);
            if (secret is null) return null;
            try { return TotpVerification.FindMatchingStep(secret, code, unix); }
            finally { CryptographicOperations.ZeroMemory(secret); }
        }, cancellationToken).ConfigureAwait(false);
        return attempt.Outcome switch
        {
            TotpAttemptOutcome.Signed => new TotpAuthentication(TotpSignInOutcome.Signed, attempt.AccountId),
            TotpAttemptOutcome.Locked or TotpAttemptOutcome.LockedNow => new TotpAuthentication(TotpSignInOutcome.Locked, null),
            _ => new TotpAuthentication(TotpSignInOutcome.Rejected, null)
        };
    }

    /// <summary>
    /// Segundo fator de uma conta JÁ provada por uma sessão Web viva (extensão, atualização de conta legada): o contador de
    /// falhas é o desta conta, com ou sem password. Nunca escolhe a conta pelo cofre inicial.
    /// </summary>
    public Task<TotpAuthentication> AuthenticateSessionAccountAsync(Guid accountId, string? code, CancellationToken cancellationToken) =>
        AttemptAsync(accountId, code, (id, find, ct) => store.AttemptSessionAccountLoginAsync(id, find, ct), cancellationToken);

    private async Task<TotpAuthentication> AttemptAsync(Guid accountId, string? code,
        Func<Guid, Func<byte[], long?>, CancellationToken, Task<TotpAttempt>> attempt, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return new TotpAuthentication(TotpSignInOutcome.Rejected, null);
        var unix = _time.GetUtcNow().ToUnixTimeSeconds();
        var result = await attempt(accountId, protectedSecret =>
        {
            var secret = protector.Unprotect(protectedSecret);
            if (secret is null) return null;
            try { return TotpVerification.FindMatchingStep(secret, code, unix); }
            finally { CryptographicOperations.ZeroMemory(secret); }
        }, cancellationToken).ConfigureAwait(false);
        if (result.Outcome != TotpAttemptOutcome.Signed) AuthEvents.TotpRejected(log, result.Outcome.ToString());
        return result.Outcome switch
        {
            TotpAttemptOutcome.Signed when result.AccountId == accountId => new TotpAuthentication(TotpSignInOutcome.Signed, result.AccountId),
            TotpAttemptOutcome.Locked or TotpAttemptOutcome.LockedNow => new TotpAuthentication(TotpSignInOutcome.Locked, null),
            _ => new TotpAuthentication(TotpSignInOutcome.Rejected, null)
        };
    }
}
