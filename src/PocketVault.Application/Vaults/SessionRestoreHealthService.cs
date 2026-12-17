// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// A marca de restauro incompleto, através de uma sessão viva.
/// </summary>
/// <remarks>
/// Como <see cref="SessionNoteService"/>: a sessão empresta a chave e o coordenador admite a operação.
/// </remarks>
public sealed class SessionRestoreHealthService
{
    private readonly VaultRestoreHealthService _health;
    private readonly IApplicationOperationCoordinator _operations;

    public SessionRestoreHealthService(VaultRestoreHealthService health, IApplicationOperationCoordinator operations)
    {
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
    }

    public Task<VaultRestoreHealth?> ReadAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.RestoreHealth,
            token => Require(session).RunWithAccessAsync((access, sessionToken) => _health.ReadAsync(access, sessionToken), token), cancellationToken);

    /// <summary>Recalcula ao desbloquear. Só escreve se alguma coisa se tiver resolvido.</summary>
    public Task<VaultRestoreHealth?> RecalculateAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.RestoreHealth,
            token => Require(session).RunWithAccessAsync((access, sessionToken) => _health.RecalculateAsync(access, sessionToken), token), cancellationToken);

    private static VaultSession Require(IVaultSession session) =>
        session as VaultSession ?? throw new VaultLockedException();
}
