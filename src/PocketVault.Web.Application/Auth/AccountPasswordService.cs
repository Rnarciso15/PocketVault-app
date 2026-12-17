// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace PocketVault.Web.Application.Auth;

public sealed record AccountPasswordLoginStart(Guid ChallengeId);
public sealed record AccountPasswordLoginResult(TotpSignInOutcome Outcome, string? Token = null, AuthSession? Session = null);

/// <summary>Autenticação por password da conta seguida de TOTP, sem ligar à password principal do cofre.</summary>
public sealed class AccountPasswordService(
    IAccountIdentityStore identities,
    IPasswordHasher<AccountIdentity> passwordHasher,
    TotpAccountService totp,
    TimeProvider? time = null,
    PasswordFailureDelay? failureDelay = null,
    IPasswordVerificationLimiter? limiter = null)
{
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly string _dummyHash = passwordHasher.HashPassword(new AccountIdentity(Guid.Empty, null, null, false),
        "PocketVault synthetic dummy password hash workload");

    public async Task<AccountPasswordLoginStart> BeginAsync(string? email, string? password, CancellationToken cancellationToken)
    {
        var identity = await VerifyAsync(email, password, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var challenge = identity is not null
            ? await identities.CreatePasswordLoginChallengeAsync(identity.AccountId, identity.PasswordHash!, now,
                now.Add(ChallengeLifetime), cancellationToken).ConfigureAwait(false)
            : null;
        return new AccountPasswordLoginStart(challenge ?? NewRandomGuid());
    }

    /// <summary>
    /// Prova a password da conta (e que a conta já tem segundo fator) sem emitir desafio nem sessão. Para fluxos sem sessão Web,
    /// como o registo Desktop, em que a password é o que escolhe a conta. Devolve <c>null</c> sem distinguir o motivo.
    /// </summary>
    public async Task<Guid?> VerifyPasswordAsync(string? email, string? password, CancellationToken cancellationToken) =>
        (await VerifyAsync(email, password, cancellationToken).ConfigureAwait(false))?.AccountId;

    private async Task<AccountIdentity?> VerifyAsync(string? email, string? password, CancellationToken cancellationToken)
    {
        var normalized = AccountEmail.Normalize(email);
        // Atraso crescente por email (sem bloqueio duro): tentativas seguidas erradas esperam mais, a certa continua a passar.
        if (failureDelay is not null && normalized is not null)
            await failureDelay.WaitAsync(normalized, cancellationToken).ConfigureAwait(false);
        var identity = normalized is null ? null : await identities.FindByEmailAsync(normalized, cancellationToken).ConfigureAwait(false);
        var candidate = password is { Length: <= 256 } ? password : string.Empty;
        var hasModernCredentials = identity is { PasswordHash: not null, HasTotp: true };
        var verificationUser = identity?.PasswordHash is not null ? identity : new AccountIdentity(Guid.Empty, null, null, false);
        var verificationHash = identity?.PasswordHash ?? _dummyHash;
        PasswordVerificationResult verification;
        if (limiter is null) verification = passwordHasher.VerifyHashedPassword(verificationUser!, verificationHash, candidate);
        else
        {
            // Só o cálculo do hash ocupa vaga; uma recusa não depende da conta nem da password (não revela nada).
            if (!await limiter.TryEnterAsync(cancellationToken).ConfigureAwait(false)) throw new PasswordVerificationBusyException();
            try { verification = passwordHasher.VerifyHashedPassword(verificationUser!, verificationHash, candidate); }
            finally { limiter.Exit(); }
        }
        var valid = password is { Length: > 0 and <= 256 } && hasModernCredentials &&
            verification is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
        if (failureDelay is not null && normalized is not null)
        {
            if (valid) failureDelay.Reset(normalized);
            else failureDelay.RecordFailure(normalized);
        }
        return valid ? identity : null;
    }

    public async Task<AccountPasswordLoginResult> CompleteTotpAsync(Guid challengeId, string? code, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var accountId = await identities.FindLoginChallengeAsync(challengeId, now, cancellationToken).ConfigureAwait(false);
        if (accountId is null) return new AccountPasswordLoginResult(TotpSignInOutcome.Rejected);
        var result = await totp.AuthenticateAccountAsync(accountId.Value, code, cancellationToken).ConfigureAwait(false);
        if (result.Outcome != TotpSignInOutcome.Signed) return new AccountPasswordLoginResult(result.Outcome);
        if (result.AccountId != accountId) return new AccountPasswordLoginResult(TotpSignInOutcome.Rejected);
        var createdSession = await identities.CompleteLoginChallengeAsync(challengeId, _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return createdSession is { } session
            ? new AccountPasswordLoginResult(TotpSignInOutcome.Signed, session.Token, session.Session)
            : new AccountPasswordLoginResult(TotpSignInOutcome.Rejected);
    }

    public async Task<AccountPasswordLoginResult> CompleteRecoveryCodeAsync(Guid challengeId, string? code, CancellationToken cancellationToken)
    {
        if (!AccountRecoveryCodeService.TryHash(code, out var recoveryCodeHash))
            return new AccountPasswordLoginResult(TotpSignInOutcome.Rejected);
        try
        {
            var createdSession = await identities.CompleteRecoveryLoginChallengeAsync(challengeId, recoveryCodeHash,
                _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return createdSession is { } session
                ? new AccountPasswordLoginResult(TotpSignInOutcome.Signed, session.Token, session.Session)
                : new AccountPasswordLoginResult(TotpSignInOutcome.Rejected);
        }
        finally { CryptographicOperations.ZeroMemory(recoveryCodeHash); }
    }

    private static Guid NewRandomGuid() => RandomIdentifier.NewGuid();
}
