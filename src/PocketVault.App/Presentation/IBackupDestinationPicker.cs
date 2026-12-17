// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Presentation;

public interface IBackupDestinationPicker
{
    Task<string?> PickDirectoryAsync(CancellationToken cancellationToken = default);
}
