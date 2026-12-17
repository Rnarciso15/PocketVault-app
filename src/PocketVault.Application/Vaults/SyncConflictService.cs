// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Expõe e conclui explicitamente a escolha «manter remoto» de um conflito local.</summary>
public sealed class SyncConflictService(IVaultRepository repository)
{
    private readonly IVaultRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));

    public Task<IReadOnlyList<SyncConflict>> ReadAsync(IVaultSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.RunAsync(token => _repository.ReadSyncConflictsAsync(token), cancellationToken);
    }

    public Task KeepRemoteAsync(IVaultSession session, Guid operationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (operationId == Guid.Empty) throw new ArgumentException("A sync operation identifier is required.", nameof(operationId));
        return session.RunAsync(token => _repository.DiscardSyncConflictAsync(operationId, token), cancellationToken);
    }
}
