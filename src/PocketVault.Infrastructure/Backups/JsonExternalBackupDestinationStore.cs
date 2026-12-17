// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.Application.Backups;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Backups;

/// <summary>Guarda só a pasta externa escolhida, nunca o conteúdo do backup.</summary>
public sealed class JsonExternalBackupDestinationStore : IExternalBackupDestinationStore
{
    private readonly string _path;

    public JsonExternalBackupDestinationStore(string? path = null)
    {
        _path = Path.GetFullPath(path ?? AppDataVaultPaths.ResolveUnderRoot("config", "external-backup-destination.json"));
        AppDataVaultPaths.EnsureUnderRoot(_path, nameof(path));
    }

    public async Task<string?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return null;
        try
        {
            await using var stream = File.OpenRead(_path);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || document.RootElement.EnumerateObject().Any(property => property.Name != "destinationDirectory")
                || !document.RootElement.TryGetProperty("destinationDirectory", out var value)
                || value.ValueKind != JsonValueKind.String)
                return null;

            var directory = value.GetString();
            return !string.IsNullOrWhiteSpace(directory) && Path.IsPathFullyQualified(directory)
                ? Path.GetFullPath(directory)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public async Task SaveAsync(string destinationDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        var fullPath = Path.GetFullPath(destinationDirectory);
        if (!Directory.Exists(fullPath))
            throw new DirectoryNotFoundException("O destino externo do backup não está disponível.");

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, new FileModel(fullPath), cancellationToken: cancellationToken).ConfigureAwait(false);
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

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(_path)) File.Delete(_path);
        return Task.CompletedTask;
    }

    private sealed record FileModel([property: JsonPropertyName("destinationDirectory")] string DestinationDirectory);
}
