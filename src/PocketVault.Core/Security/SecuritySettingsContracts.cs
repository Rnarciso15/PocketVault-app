// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Security;

public interface ISecuritySettingsStore
{
    Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default);
}
