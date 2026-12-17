// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

public interface IMfaVaultService
{
    Task<string> CreateWithRecoveryAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default);
}
