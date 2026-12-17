// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace PocketVault.Web.Application.Auth;

/// <summary>Usa o verificador WebAuthn suportado pelo ASP.NET Core Identity sem trocar a sessão Web própria.</summary>
public sealed class PasskeyService(
    IPasskeyHandler<AccountIdentity> handler,
    IAccountIdentityStore identities,
    IAccountPasskeyStore passkeyStore,
    IPasskeyChallengeStore challenges,
    IAuthStore auth,
    PasskeyRpConfiguration rpConfiguration,
    TimeProvider? time = null)
{
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<PasskeyOptionsResponse?> BeginRegistrationAsync(Guid accountId, HttpContext context, CancellationToken cancellationToken)
    {
        if (!rpConfiguration.IsValid) return null;
        if (!await auth.IsActiveAccountAsync(accountId, cancellationToken).ConfigureAwait(false)) return null;
        var identity = await identities.FindByAccountIdAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (identity is not { PasswordHash: not null, HasTotp: true } || identity.EmailNormalized is null) return null;
        var entity = new PasskeyUserEntity { Id = accountId.ToString("D"), Name = identity.EmailNormalized, DisplayName = identity.EmailNormalized };
        var result = await handler.MakeCreationOptionsAsync(entity, context).ConfigureAwait(false);
        var json = result.AttestationState;
        if (string.IsNullOrWhiteSpace(json) || json.Length > 64_000) return null;
        var challenge = NewChallenge(accountId, PasskeyCeremonyPurpose.Registration, json);
        if (!await challenges.CreateAsync(challenge, cancellationToken).ConfigureAwait(false)) return null;
        return new PasskeyOptionsResponse(challenge.ChallengeId, result.CreationOptionsJson);
    }

    public async Task<bool> CompleteRegistrationAsync(Guid accountId, Guid challengeId, string credentialJson,
        HttpContext context, string sessionToken, CancellationToken cancellationToken)
    {
        var challenge = await challenges.ConsumeAsync(challengeId, PasskeyCeremonyPurpose.Registration, accountId,
            _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (challenge is null || credentialJson.Length is < 1 or > 256_000) return false;
        var result = await handler.PerformAttestationAsync(new PasskeyAttestationContext
        { HttpContext = context, CredentialJson = credentialJson, AttestationState = challenge.StateJson }).ConfigureAwait(false);
        if (!result.Succeeded || result.UserEntity is null || result.Passkey is null || !result.Passkey.IsUserVerified)
            return false;
        if (!Guid.TryParseExact(result.UserEntity.Id, "D", out var resultAccountId) || resultAccountId != accountId) return false;
        var user = await identities.FindByAccountIdAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (user is null) return false;
        return await passkeyStore.AddPasskeyForSessionAsync(user, result.Passkey, sessionToken, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PasskeyOptionsResponse> BeginAuthenticationAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!rpConfiguration.IsValid) throw new InvalidOperationException("Passkey authentication is not configured.");
        // Discoverable credentials keep the options and public response independent of any submitted email.
        var result = await handler.MakeRequestOptionsAsync(null, context).ConfigureAwait(false);
        var json = result.AssertionState;
        if (string.IsNullOrWhiteSpace(json) || json.Length > 64_000) throw new InvalidOperationException("The passkey handler returned an invalid challenge state.");
        var challenge = NewChallenge(null, PasskeyCeremonyPurpose.Authentication, json);
        if (!await challenges.CreateAsync(challenge, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("The passkey challenge could not be stored.");
        return new PasskeyOptionsResponse(challenge.ChallengeId, result.RequestOptionsJson);
    }

    public async Task<(string Token, AuthSession Session)?> CompleteAuthenticationAsync(Guid challengeId, string credentialJson,
        HttpContext context, CancellationToken cancellationToken)
    {
        var challenge = await challenges.ConsumeAsync(challengeId, PasskeyCeremonyPurpose.Authentication, null,
            _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (challenge is null || credentialJson.Length is < 1 or > 256_000) return null;
        var result = await handler.PerformAssertionAsync(new PasskeyAssertionContext
        { HttpContext = context, CredentialJson = credentialJson, AssertionState = challenge.StateJson }).ConfigureAwait(false);
        if (!result.Succeeded || result.User is null || result.Passkey is null || !result.Passkey.IsUserVerified) return null;
        return await passkeyStore.UpdatePasskeyAndCreateSessionAsync(result.User, result.Passkey, challengeId, cancellationToken).ConfigureAwait(false);
    }

    private PasskeyChallenge NewChallenge(Guid? accountId, PasskeyCeremonyPurpose purpose, string state) =>
        new(NewRandomGuid(), accountId, purpose, state, _time.GetUtcNow().Add(ChallengeLifetime));

    private static Guid NewRandomGuid() => RandomIdentifier.NewGuid();
}
