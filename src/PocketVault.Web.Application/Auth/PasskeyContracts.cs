// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public enum PasskeyCeremonyPurpose : short { Registration = 1, Authentication = 2 }

public sealed record PasskeyChallenge(Guid ChallengeId, Guid? AccountId, PasskeyCeremonyPurpose Purpose,
    string StateJson, DateTimeOffset ExpiresUtc);

public interface IPasskeyChallengeStore
{
    Task<bool> CreateAsync(PasskeyChallenge challenge, CancellationToken cancellationToken);
    Task<PasskeyChallenge?> ConsumeAsync(Guid challengeId, PasskeyCeremonyPurpose purpose, Guid? accountId,
        DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed record PasskeyOptionsResponse(Guid ChallengeId, string OptionsJson);

public sealed class PasskeyChallengeUnavailableException() : Exception("Passkey challenge storage is unavailable.");
