// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Core.Recovery;

public sealed record RecoveryKitState(VaultHeader Header, RecoveryKitRecord? Kit,
    VaultSecurityMetadata? Security, byte[]? SecurityBytes);

public sealed record RecoveryKitReplacement(VaultHeader Header, RecoveryKitRecord Kit,
    VaultSecurityMetadata? Security);

public interface IRecoveryKitStore
{
    Task<RecoveryKitState> ReadAsync(CancellationToken cancellationToken = default);
    Task<bool> TryCommitAsync(RecoveryKitState expected, RecoveryKitReplacement replacement,
        CancellationToken cancellationToken = default);
}
