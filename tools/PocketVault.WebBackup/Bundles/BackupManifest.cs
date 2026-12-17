// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketVault.WebBackup.Bundles;

public sealed record BackupManifest(
    int FormatVersion,
    DateTimeOffset CreatedUtc,
    string SigningThumbprint,
    bool RecoveryValidated,
    IReadOnlyList<BackupManifestEntry> Entries);

public sealed record BackupManifestEntry(
    string Path,
    long Length,
    string Sha256,
    DateTimeOffset SourceTimestampUtc);

public static class BackupManifestSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false
    };

    public static byte[] SerializeCanonical(BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var entries = manifest.Entries
            .OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ToArray();
        return JsonSerializer.SerializeToUtf8Bytes(manifest with { Entries = entries }, Options);
    }

    public static BackupManifest Deserialize(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize<BackupManifest>(json, Options)
        ?? throw new InvalidDataException("The backup manifest is empty.");
}
