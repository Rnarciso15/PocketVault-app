// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

/// <summary>Single fail-closed membership boundary for future vault-scoped endpoints.</summary>
public sealed class VaultAuthorizationService(IAuthStore store)
{
    public Task<bool> RequiresOwnerAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken) =>
        store.HasOwnerAccessAsync(accountId, vaultId, cancellationToken);

    public Task<Guid?> FindOwnedVaultIdAsync(Guid accountId, Guid preferredVaultId, CancellationToken cancellationToken) =>
        store.FindOwnedVaultIdAsync(accountId, preferredVaultId, cancellationToken);

    public Task<bool> RequiresAnyOwnerAsync(Guid accountId, CancellationToken cancellationToken) =>
        store.HasAnyOwnerAccessAsync(accountId, cancellationToken);
}
