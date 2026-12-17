// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Replica;

namespace PocketVault.Web.Infrastructure.Replica;

public sealed class UnavailableEncryptedVaultSnapshotReader : IEncryptedVaultSnapshotReader
{
    public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(
        Guid vaultId,
        CancellationToken cancellationToken = default) =>
        Task.FromException<EncryptedVaultReplicaSnapshot>(
            new EncryptedVaultReplicaUnavailableException());
}
