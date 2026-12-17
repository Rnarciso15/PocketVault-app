// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Core.Cryptography;

using PocketVault.Web.Application.Replica;

namespace PocketVault.Web.Infrastructure.Replica;

/// <summary>
/// Reads a versioned encrypted-only JSON replica. It never creates, changes or
/// discovers files and intentionally has no SQLite or Desktop repository dependency.
/// </summary>
public sealed class FileEncryptedVaultSnapshotReader : IEncryptedVaultSnapshotReader
{
    public const int MaximumReplicaBytes = 64 * 1024 * 1024;
    public const int MaximumEntries = 20_000;
    public const int MaximumNotes = 20_000;
    public const int MaximumEnvelopeBytes = (1024 * 1024) + 128;
    // Matches SqliteVaultRepository's bound for the existing padded VaultNote
    // envelope. The 64 MiB snapshot bound remains the aggregate allocation limit.
    public const int MaximumNoteEnvelopeBytes = (512 * 1024) + 128;

    private const int IdentifierLength = 16;
    private const int SaltLength = 16;
    private readonly string _replicaPath;

    public FileEncryptedVaultSnapshotReader(string replicaPath)
    {
        _replicaPath = string.IsNullOrWhiteSpace(replicaPath)
            ? throw new ArgumentException("A replica path is required.", nameof(replicaPath))
            : replicaPath;
    }

    public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default) =>
        ReadSnapshotCoreAsync(vaultId, cancellationToken);

    public Task<EncryptedVaultReplicaSnapshot> ReadConfiguredSnapshotAsync(CancellationToken cancellationToken = default) =>
        ReadSnapshotCoreAsync(null, cancellationToken);

    private async Task<EncryptedVaultReplicaSnapshot> ReadSnapshotCoreAsync(Guid? vaultId, CancellationToken cancellationToken)
    {
        try
        {
            var info = new FileInfo(_replicaPath);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.Directory) ||
                info.Length is <= 0 or > MaximumReplicaBytes)
            {
                throw new EncryptedVaultReplicaUnavailableException();
            }

            var bytes = new byte[checked((int)info.Length)];
            await using var stream = new FileStream(
                _replicaPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var offset = 0;
            while (offset < bytes.Length)
            {
                var read = await stream.ReadAsync(bytes.AsMemory(offset), cancellationToken);
                if (read == 0)
                {
                    throw new EncryptedVaultReplicaUnavailableException();
                }

                offset += read;
            }

            if (stream.ReadByte() != -1)
            {
                throw new EncryptedVaultReplicaUnavailableException();
            }

            var snapshot = Parse(bytes);
            if (vaultId is { } requested && (requested == Guid.Empty || snapshot.Header.VaultId != requested))
                throw new EncryptedVaultReplicaUnavailableException();
            return snapshot with { LastModifiedUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) };
        }
        catch (EncryptedVaultReplicaUnavailableException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or OverflowException)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }
    }

    private static EncryptedVaultReplicaSnapshot Parse(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = 8
        });

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out var versionElement))
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var version = ReadInt32(versionElement);
        if (version == 1)
        {
            RequireObject(root, "version", "header", "entries");
        }
        else if (version == 2)
        {
            RequireObject(root, "version", "header", "entries", "notes");
        }
        else
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var header = ParseHeader(root.GetProperty("header"), version);
        var entriesElement = root.GetProperty("entries");
        if (entriesElement.ValueKind != JsonValueKind.Array ||
            entriesElement.GetArrayLength() > MaximumEntries)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var entries = new List<EncryptedVaultEntry>(entriesElement.GetArrayLength());
        var entryIds = new HashSet<Guid>();
        foreach (var element in entriesElement.EnumerateArray())
        {
            RequireObject(element, "entryId", "envelope");
            var entryId = ReadIdentifier(element.GetProperty("entryId"), version);
            var envelope = ReadBase64Url(
                element.GetProperty("envelope"),
                minimumLength: 1,
                maximumLength: MaximumEnvelopeBytes);

            if (!entryIds.Add(entryId))
            {
                throw new EncryptedVaultReplicaUnavailableException();
            }

            entries.Add(new EncryptedVaultEntry(entryId, envelope));
        }

        var notes = version == 2
            ? ParseNotes(root.GetProperty("notes"), version)
            : [];

        return new EncryptedVaultReplicaSnapshot(version, header, entries, notes);
    }

    private static IReadOnlyList<EncryptedVaultNote> ParseNotes(JsonElement notesElement, int version)
    {
        if (notesElement.ValueKind != JsonValueKind.Array ||
            notesElement.GetArrayLength() > MaximumNotes)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var notes = new List<EncryptedVaultNote>(notesElement.GetArrayLength());
        var noteIds = new HashSet<Guid>();
        foreach (var element in notesElement.EnumerateArray())
        {
            RequireObject(element, "noteId", "envelope");
            var noteId = ReadIdentifier(element.GetProperty("noteId"), version);
            var envelope = ReadBase64Url(
                element.GetProperty("envelope"),
                minimumLength: 1,
                maximumLength: MaximumNoteEnvelopeBytes);

            if (!noteIds.Add(noteId))
            {
                throw new EncryptedVaultReplicaUnavailableException();
            }

            notes.Add(new EncryptedVaultNote(noteId, envelope));
        }

        return notes;
    }

    private static EncryptedVaultHeader ParseHeader(JsonElement element, int version)
    {
        RequireObject(
            element,
            "formatVersion", "schemaVersion", "vaultId", "kdfAlgorithm",
            "kdfMemoryKiB", "kdfIterations", "kdfParallelism", "salt",
            "vaultKeyId", "wrappedVaultKey");

        var formatVersion = ReadByte(element.GetProperty("formatVersion"));
        var schemaVersion = ReadUInt32(element.GetProperty("schemaVersion"));
        var kdfAlgorithm = ReadByte(element.GetProperty("kdfAlgorithm"));
        var kdfMemoryKiB = ReadInt32(element.GetProperty("kdfMemoryKiB"));
        var kdfIterations = ReadInt32(element.GetProperty("kdfIterations"));
        var kdfParallelism = ReadInt32(element.GetProperty("kdfParallelism"));

        if (formatVersion != CryptoEnvelope.CurrentVersion || schemaVersion is < 1 or > 2 ||
            kdfAlgorithm != 1)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        try
        {
            new KdfParameters(kdfMemoryKiB, kdfIterations, kdfParallelism).Validate();
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        return new EncryptedVaultHeader(
            formatVersion,
            schemaVersion,
            ReadIdentifier(element.GetProperty("vaultId"), version),
            kdfAlgorithm,
            kdfMemoryKiB,
            kdfIterations,
            kdfParallelism,
            ReadBase64Url(element.GetProperty("salt"), SaltLength, SaltLength),
            ReadIdentifier(element.GetProperty("vaultKeyId"), version),
            ReadBase64Url(
                element.GetProperty("wrappedVaultKey"),
                minimumLength: 1,
                maximumLength: MaximumEnvelopeBytes));
    }

    private static Guid ReadIdentifier(JsonElement element, int version)
    {
        var bytes = ReadBase64Url(element, IdentifierLength, IdentifierLength);
        // v1 development fixtures used Guid.ToByteArray(). v2 uses the RFC/big-endian
        // bytes authenticated by PVHC/PVLT and exposed by the HTTP boundary.
        var identifier = version == 1 ? new Guid(bytes) : new Guid(bytes, bigEndian: true);
        if (identifier == Guid.Empty)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        return identifier;
    }

    private static byte[] ReadBase64Url(
        JsonElement element,
        int minimumLength,
        int maximumLength)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var value = element.GetString();
        if (string.IsNullOrEmpty(value) || value.Contains('=') ||
            value.Any(character => !IsBase64UrlCharacter(character)))
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var paddingLength = (4 - (value.Length % 4)) % 4;
        if (value.Length % 4 == 1)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(
                value.Replace('-', '+').Replace('_', '/') + new string('=', paddingLength));
        }
        catch (FormatException)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        if (bytes.Length < minimumLength || bytes.Length > maximumLength ||
            !string.Equals(ToBase64Url(bytes), value, StringComparison.Ordinal))
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        return bytes;
    }

    private static bool IsBase64UrlCharacter(char character) =>
        character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_';

    private static string ToBase64Url(byte[] bytes) => Convert.ToBase64String(bytes)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    private static int ReadInt32(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value)
            ? value
            : throw new EncryptedVaultReplicaUnavailableException();

    private static uint ReadUInt32(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetUInt32(out var value)
            ? value
            : throw new EncryptedVaultReplicaUnavailableException();

    private static byte ReadByte(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetByte(out var value)
            ? value
            : throw new EncryptedVaultReplicaUnavailableException();

    private static void RequireObject(JsonElement element, params string[] expectedProperties)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }

        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!actual.Add(property.Name))
            {
                throw new EncryptedVaultReplicaUnavailableException();
            }
        }

        if (actual.Count != expectedProperties.Length ||
            expectedProperties.Any(property => !actual.Contains(property)))
        {
            throw new EncryptedVaultReplicaUnavailableException();
        }
    }
}
