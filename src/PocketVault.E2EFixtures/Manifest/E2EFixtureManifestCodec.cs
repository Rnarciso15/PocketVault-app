// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text.Json;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;

namespace PocketVault.E2EFixtures.Manifest;

public static class E2EFixtureManifestCodec
{
    public const int CurrentManifestVersion = 1;
    public const int MaximumManifestBytes = 64 * 1024;
    public const string GeneratorSource = "PocketVaultE2ESyntheticGenerator";
    public const string SqliteSnapshotKind = "pvbak-sqlite-snapshot";
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public static byte[] SerializeCanonical(E2EFixtureManifest manifest)
    {
        Validate(manifest);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("manifestVersion", manifest.ManifestVersion);
            writer.WriteString("fixtureId", manifest.FixtureId);
            writer.WriteString("source", manifest.Source);
            writer.WriteBoolean("synthetic", manifest.Synthetic);
            writer.WriteString("generatedAtUtc", manifest.GeneratedAtUtc.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture));
            writer.WriteString("backupKind", manifest.BackupKind);
            writer.WriteString("backupFile", manifest.BackupFile);
            writer.WriteString("backupSha256", manifest.BackupSha256);
            writer.WriteString("vaultId", manifest.VaultId);
            writer.WriteNumber("vaultFormatVersion", manifest.VaultFormatVersion);
            writer.WriteNumber("vaultSchemaVersion", manifest.VaultSchemaVersion);
            writer.WriteString("wrappedVaultKeySha256", manifest.WrappedVaultKeySha256);
            writer.WriteString("encryptedRecordsSha256", manifest.EncryptedRecordsSha256);
            writer.WriteEndObject();
        }
        if (stream.Length > MaximumManifestBytes) throw new E2EFixtureFormatException();
        return stream.ToArray();
    }

    public static E2EFixtureManifest ParseStrict(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumManifestBytes) throw new E2EFixtureFormatException();
        try
        {
            using var document = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 2 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new E2EFixtureFormatException();
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                if (!values.TryAdd(property.Name, property.Value)) throw new E2EFixtureFormatException();

            if (values.Count != 13) throw new E2EFixtureFormatException();
            var manifest = new E2EFixtureManifest(
                ReadInt32(values, "manifestVersion"),
                ReadGuid(values, "fixtureId"),
                ReadString(values, "source"),
                ReadBoolean(values, "synthetic"),
                ReadTimestamp(values, "generatedAtUtc"),
                ReadString(values, "backupKind"),
                ReadString(values, "backupFile"),
                ReadString(values, "backupSha256"),
                ReadGuid(values, "vaultId"),
                checked((byte)ReadInt32(values, "vaultFormatVersion")),
                checked((uint)ReadInt64(values, "vaultSchemaVersion")),
                ReadString(values, "wrappedVaultKeySha256"),
                ReadString(values, "encryptedRecordsSha256"));

            Validate(manifest);
            if (!bytes.SequenceEqual(SerializeCanonical(manifest))) throw new E2EFixtureFormatException();
            return manifest;
        }
        catch (E2EFixtureFormatException) { throw; }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            throw new E2EFixtureFormatException();
        }
    }

    private static void Validate(E2EFixtureManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.ManifestVersion != CurrentManifestVersion || manifest.FixtureId == Guid.Empty || manifest.VaultId == Guid.Empty
            || !string.Equals(manifest.Source, GeneratorSource, StringComparison.Ordinal) || !manifest.Synthetic
            || manifest.GeneratedAtUtc.Offset != TimeSpan.Zero || !string.Equals(manifest.BackupKind, SqliteSnapshotKind, StringComparison.Ordinal)
            || string.IsNullOrEmpty(manifest.BackupFile) || !string.Equals(Path.GetFileName(manifest.BackupFile), manifest.BackupFile, StringComparison.Ordinal)
            || manifest.BackupFile is "." or ".." || manifest.BackupFile.IndexOfAny(['/', '\\', ':', '\0']) >= 0
            || !manifest.BackupFile.EndsWith(".pvbak", StringComparison.Ordinal)
            || !IsLowerSha256(manifest.BackupSha256) || !IsLowerSha256(manifest.WrappedVaultKeySha256) || !IsLowerSha256(manifest.EncryptedRecordsSha256)
            || manifest.VaultFormatVersion != CryptoEnvelope.CurrentVersion
            || manifest.VaultSchemaVersion != VaultHeaderContextCodec.NewVaultSchemaVersion)
            throw new E2EFixtureFormatException();
    }

    private static bool IsLowerSha256(string value) => value is { Length: 64 }
        && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string ReadString(Dictionary<string, JsonElement> values, string name)
        => values.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? throw new E2EFixtureFormatException() : throw new E2EFixtureFormatException();

    private static int ReadInt32(Dictionary<string, JsonElement> values, string name)
        => values.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : throw new E2EFixtureFormatException();

    private static long ReadInt64(Dictionary<string, JsonElement> values, string name)
        => values.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number : throw new E2EFixtureFormatException();

    private static bool ReadBoolean(Dictionary<string, JsonElement> values, string name)
        => values.TryGetValue(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : throw new E2EFixtureFormatException();

    private static Guid ReadGuid(Dictionary<string, JsonElement> values, string name)
        => Guid.TryParseExact(ReadString(values, name), "D", out var guid) ? guid : throw new E2EFixtureFormatException();

    private static DateTimeOffset ReadTimestamp(Dictionary<string, JsonElement> values, string name)
        => DateTimeOffset.TryParseExact(ReadString(values, name), TimestampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp)
            ? timestamp : throw new E2EFixtureFormatException();
}
