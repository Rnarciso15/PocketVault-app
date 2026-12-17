// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Application.Backups;

namespace PocketVault.App.Presentation;

/// <summary>A ponte entre a marca de restauro e a sessão viva do cofre.</summary>
public sealed class SessionRestoreHealthGateway : IRestoreHealthGateway
{
    private readonly PocketVault.Application.Vaults.SessionRestoreHealthService _health;
    private readonly Func<PocketVault.Core.Vaults.IVaultSession?> _session;

    public SessionRestoreHealthGateway(PocketVault.Application.Vaults.SessionRestoreHealthService health,
        Func<PocketVault.Core.Vaults.IVaultSession?> session)
    {
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<PocketVault.Core.Vaults.VaultRestoreHealth?> ReadAsync(CancellationToken cancellationToken = default) =>
        _session() is { } session ? _health.ReadAsync(session, cancellationToken) : Task.FromResult<PocketVault.Core.Vaults.VaultRestoreHealth?>(null);

    public Task<PocketVault.Core.Vaults.VaultRestoreHealth?> RecalculateAsync(CancellationToken cancellationToken = default) =>
        _session() is { } session ? _health.RecalculateAsync(session, cancellationToken) : Task.FromResult<PocketVault.Core.Vaults.VaultRestoreHealth?>(null);
}
