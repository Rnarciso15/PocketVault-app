// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth.Onboarding;

public sealed class AcademicOnboardingService(IAcademicOnboardingStore store, IAccountIdentityStore identities, TimeProvider time)
{
    public async Task<AcademicOnboarding?> ReconcileAsync(Guid accountId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var current = await store.ReadAsync(accountId, ct).ConfigureAwait(false);
            if (current is null) return null;
            var state = current.State;
            if (state.ActivatedUtc.HasValue) return state;
            var currentEmailProof = await identities.HasCurrentEmailProofAsync(accountId, ct).ConfigureAwait(false);
            if (currentEmailProof) state = state.ConfirmEmail();
            if (state.CanActivate && currentEmailProof) state = state.Activate(time.GetUtcNow());
            if (state.Snapshot() == current.State.Snapshot()) return state;
            if (await store.TryUpdateAsync(state, current.Revision, ct).ConfigureAwait(false)) return state;
        }
        throw new InvalidOperationException("O onboarding mudou em simultâneo. Repete a operação.");
    }
}