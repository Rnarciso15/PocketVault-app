// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Backups;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Backups;

/// <summary>Persiste apenas a pendência e a hora de nova tentativa, sob AppDataVaultPaths.</summary>
public sealed class JsonAutomaticBackupStateStore : IAutomaticBackupStateStore
{
    private readonly string _path;

    public JsonAutomaticBackupStateStore(string? path = null)
    {
        _path = Path.GetFullPath(path ?? AppDataVaultPaths.ResolveUnderRoot("config", "automatic-backup.json"));
        AppDataVaultPaths.EnsureUnderRoot(_path, nameof(path));
    }

    public async Task<AutomaticBackupState> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return AutomaticBackupState.Empty;
        try
        {
            await using var stream = File.OpenRead(_path);
            var state = await JsonSerializer.DeserializeAsync<AutomaticBackupState>(stream,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return state is not null && (state.HasPendingBackup == (state.RunAfterUtc is not null))
                ? state
                : new AutomaticBackupState(true, DateTimeOffset.MinValue);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AutomaticBackupState(true, DateTimeOffset.MinValue);
        }
    }

    public async Task SaveAsync(AutomaticBackupState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.HasPendingBackup != (state.RunAfterUtc is not null))
            throw new ArgumentException("O estado do backup automático é inválido.", nameof(state));

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, state, cancellationToken: cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
