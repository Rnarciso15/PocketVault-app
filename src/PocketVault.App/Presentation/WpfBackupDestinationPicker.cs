// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Win32;

namespace PocketVault.App.Presentation;

public sealed class WpfBackupDestinationPicker : IBackupDestinationPicker
{
    public Task<string?> PickDirectoryAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = new OpenFolderDialog { Title = "Escolher pasta para cópias externas" };
        return Task.FromResult(dialog.ShowDialog() == true ? dialog.FolderName : null);
    }
}
