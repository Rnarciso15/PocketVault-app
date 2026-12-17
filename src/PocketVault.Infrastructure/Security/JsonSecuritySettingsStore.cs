// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using System.Text.Json;
using PocketVault.Core.Security;

namespace PocketVault.Infrastructure.Security;

/// <summary>Stores only non-secret UI protection preferences below the app data root.</summary>
public sealed class JsonSecuritySettingsStore : ISecuritySettingsStore
{
    private readonly string _path;
    public JsonSecuritySettingsStore(string? path = null)
    {
        _path = Path.GetFullPath(path ?? AppDataVaultPaths.ResolveUnderRoot("config", "security.json"));
        AppDataVaultPaths.EnsureUnderRoot(_path, nameof(path));
    }
    public async Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return new AutoLockSettings();
        try
        {
            await using var stream = File.OpenRead(_path);
            var settings = await JsonSerializer.DeserializeAsync<AutoLockSettings>(stream, cancellationToken: cancellationToken) ?? new AutoLockSettings();
            settings.Validate(); return settings;
        }
        catch (JsonException) { return new AutoLockSettings(); }
        catch (ArgumentOutOfRangeException) { return new AutoLockSettings(); }
    }
    public async Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings); settings.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, settings, cancellationToken: cancellationToken);
                await stream.FlushAsync(cancellationToken);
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
