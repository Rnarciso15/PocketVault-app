// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.E2EFixtures.Manifest;

namespace PocketVault.E2EFixtures.Verification;

internal sealed record E2EFixtureDatabaseInspection(int EntryCount, int NoteCount);

internal static class E2EFixtureDatabaseInspector
{
    private const int MaximumEntryEnvelopeBytes = 1024 * 1024 + 128;
    private const int MaximumNoteEnvelopeBytes = 512 * 1024 + 128;
    private static readonly HashSet<string> AllowedTables = new(StringComparer.Ordinal)
        { "vault_header", "entries", "notes", "vault_security", "migrations" };

    public static async Task<E2EFixtureDatabaseInspection> InspectAsync(string path, E2EFixtureManifest manifest, CancellationToken cancellationToken)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = 5
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
        var pageSize = await ScalarLongAsync(connection, "PRAGMA page_size;", cancellationToken).ConfigureAwait(false);
        var pageCount = await ScalarLongAsync(connection, "PRAGMA page_count;", cancellationToken).ConfigureAwait(false);
        if (pageSize is <= 0 or > 65536 || pageCount <= 0 || checked(pageSize * pageCount) > E2EFixturePackageVerifier.MaximumBackupBytes)
            throw new E2EFixtureVerificationException();

        await VerifyIntegrityAsync(connection, cancellationToken).ConfigureAwait(false);
        var tables = await ReadTablesAsync(connection, cancellationToken).ConfigureAwait(false);
        if (!tables.Contains("vault_header") || !tables.Contains("entries") || !tables.Contains("vault_security")
            || !tables.Contains("migrations") || tables.Any(table => !AllowedTables.Contains(table)))
            throw new E2EFixtureVerificationException();
        await RequireColumnsAsync(connection, "vault_header", [
            new("singleton", "INTEGER", false, 1), new("format_version", "INTEGER", true, 0), new("schema_version", "INTEGER", true, 0),
            new("vault_id", "BLOB", true, 0), new("kdf_algorithm", "INTEGER", true, 0), new("kdf_memory_kib", "INTEGER", true, 0),
            new("kdf_iterations", "INTEGER", true, 0), new("kdf_parallelism", "INTEGER", true, 0), new("salt", "BLOB", true, 0),
            new("vault_key_id", "BLOB", true, 0), new("wrapped_vault_key", "BLOB", true, 0)
        ], cancellationToken).ConfigureAwait(false);
        await RequireColumnsAsync(connection, "entries", [
            new("entry_id", "BLOB", true, 1), new("revision", "INTEGER", true, 0), new("envelope", "BLOB", true, 0)
        ], cancellationToken).ConfigureAwait(false);
        if (tables.Contains("notes"))
            await RequireColumnsAsync(connection, "notes", [
                new("note_id", "BLOB", true, 1), new("revision", "INTEGER", true, 0), new("envelope", "BLOB", true, 0)
            ], cancellationToken).ConfigureAwait(false);
        await RequireColumnsAsync(connection, "vault_security", [
            new("singleton", "INTEGER", false, 1), new("vault_id", "BLOB", true, 0),
            new("generation", "INTEGER", true, 0), new("metadata", "BLOB", true, 0)
        ], cancellationToken).ConfigureAwait(false);
        await RequireColumnsAsync(connection, "migrations", [
            new("schema_version", "INTEGER", false, 1), new("applied_utc", "TEXT", true, 0)
        ], cancellationToken).ConfigureAwait(false);
        await RequirePocketVaultConstraintsAsync(connection, "vault_header", ["check (singleton = 1)", "check (length(vault_id) = 16)", "check (length(salt) = 16)", "check (length(vault_key_id) = 16)"], cancellationToken).ConfigureAwait(false);
        await RequirePocketVaultConstraintsAsync(connection, "entries", ["check (length(entry_id) = 16)", "check (revision > 0)"], cancellationToken).ConfigureAwait(false);
        if (tables.Contains("notes"))
            await RequirePocketVaultConstraintsAsync(connection, "notes", ["check (length(note_id) = 16)", "check (revision > 0)"], cancellationToken).ConfigureAwait(false);
        await RequirePocketVaultConstraintsAsync(connection, "vault_security", ["check (singleton = 1)", "check (length(vault_id) = 16)", "check (generation > 0)"], cancellationToken).ConfigureAwait(false);
        if (await CountRowsAsync(connection, "vault_security", cancellationToken).ConfigureAwait(false) != 0
            || await CountRowsAsync(connection, "migrations", cancellationToken).ConfigureAwait(false) != 0)
            throw new E2EFixtureVerificationException();

        var header = await ReadHeaderAsync(connection, cancellationToken).ConfigureAwait(false);
        if (header.VaultId != manifest.VaultId || header.FormatVersion != manifest.VaultFormatVersion || header.SchemaVersion != manifest.VaultSchemaVersion)
            throw new E2EFixtureVerificationException();
        var wrappedHash = SHA256.HashData(header.WrappedVaultKey);
        if (!CryptographicOperations.FixedTimeEquals(wrappedHash, Convert.FromHexString(manifest.WrappedVaultKeySha256)))
            throw new E2EFixtureVerificationException();
        VerifyWrappedKeyEnvelope(header);

        using var recordsHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var entryCount = await HashRecordsAsync(connection, "entries", "entry_id", 1, header, MaximumEntryEnvelopeBytes, recordsHash, cancellationToken).ConfigureAwait(false);
        var noteCount = tables.Contains("notes")
            ? await HashRecordsAsync(connection, "notes", "note_id", 2, header, MaximumNoteEnvelopeBytes, recordsHash, cancellationToken).ConfigureAwait(false)
            : 0;
        if (entryCount > E2EFixturePackageVerifier.MaximumEntries || noteCount > E2EFixturePackageVerifier.MaximumNotes
            || entryCount == 0 || (long)entryCount + noteCount > E2EFixturePackageVerifier.MaximumEntries + E2EFixturePackageVerifier.MaximumNotes)
            throw new E2EFixtureVerificationException();
        if (!CryptographicOperations.FixedTimeEquals(recordsHash.GetHashAndReset(), Convert.FromHexString(manifest.EncryptedRecordsSha256)))
            throw new E2EFixtureVerificationException();
        return new E2EFixtureDatabaseInspection(entryCount, noteCount);
    }

    private static async Task VerifyIntegrityAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var count = 0;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (++count > 1 || !string.Equals(reader.GetString(0), "ok", StringComparison.Ordinal)) throw new E2EFixtureVerificationException();
        }
        if (count != 1) throw new E2EFixtureVerificationException();
    }

    private static async Task<HashSet<string>> ReadTablesAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, name FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var tables = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!string.Equals(reader.GetString(0), "table", StringComparison.Ordinal) || !tables.Add(reader.GetString(1)))
                throw new E2EFixtureVerificationException();
        }
        return tables;
    }

    private sealed record ExpectedColumn(string Name, string DeclaredType, bool NotNull, int PrimaryKeyPosition);

    private static async Task RequireColumnsAsync(SqliteConnection connection, string table, ExpectedColumn[] expected, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name, type, \"notnull\", pk FROM pragma_table_info('{table}') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var index = 0;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (index >= expected.Length) throw new E2EFixtureVerificationException();
            var column = expected[index++];
            if (!string.Equals(reader.GetString(0), column.Name, StringComparison.Ordinal)
                || !string.Equals(reader.GetString(1), column.DeclaredType, StringComparison.Ordinal)
                || (reader.GetInt64(2) != 0) != column.NotNull || reader.GetInt32(3) != column.PrimaryKeyPosition)
                throw new E2EFixtureVerificationException();
        }
        if (index != expected.Length) throw new E2EFixtureVerificationException();
    }

    private static async Task RequirePocketVaultConstraintsAsync(SqliteConnection connection, string table, string[] expected,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $table;";
        command.Parameters.AddWithValue("$table", table);
        var sql = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        if (string.IsNullOrWhiteSpace(sql)) throw new E2EFixtureVerificationException();
        var normalized = Regex.Replace(sql.ToLowerInvariant(), @"\s+", " ", RegexOptions.CultureInvariant);
        foreach (var constraint in expected)
            if (!normalized.Contains(constraint, StringComparison.Ordinal)) throw new E2EFixtureVerificationException();
    }

    private static async Task<VaultHeader> ReadHeaderAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT singleton, format_version, schema_version, vault_id, kdf_algorithm, kdf_memory_kib, kdf_iterations, kdf_parallelism, salt, vault_key_id, wrapped_vault_key FROM vault_header;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.GetInt64(0) != 1)
            throw new E2EFixtureVerificationException();
        var format = checked((byte)reader.GetInt64(1));
        var schema = checked((uint)reader.GetInt64(2));
        var vaultId = ReadGuid(reader, 3);
        var algorithm = (KdfAlgorithm)checked((byte)reader.GetInt64(4));
        var parameters = new KdfParameters(checked((int)reader.GetInt64(5)), checked((int)reader.GetInt64(6)), checked((int)reader.GetInt64(7)));
        var salt = ReadBlob(reader, 8, 16);
        var keyId = ReadGuid(reader, 9);
        var wrapped = ReadBlob(reader, 10, MaximumEntryEnvelopeBytes);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) throw new E2EFixtureVerificationException();
        var header = new VaultHeader(format, schema, vaultId, algorithm, parameters, salt, keyId, wrapped);
        VaultHeaderContextCodec.ValidateHeaderFields(header);
        return header;
    }

    private static void VerifyWrappedKeyEnvelope(VaultHeader header)
    {
        var envelope = CryptoEnvelopeCodec.Deserialize(header.WrappedVaultKey, header.VaultId);
        if (envelope.Context.Purpose != EnvelopePurpose.WrappedVaultKey || envelope.Context.KeyId != header.VaultKeyId
            || envelope.Context.RecordId != header.VaultId || envelope.Context.SchemaVersion != VaultEnvelopeBinding.Version)
            throw new E2EFixtureVerificationException();
    }

    private static async Task<int> HashRecordsAsync(SqliteConnection connection, string table, string idColumn, byte type,
        VaultHeader header, int maximumEnvelopeBytes, IncrementalHash hash, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {idColumn}, revision, envelope FROM {table} ORDER BY {idColumn};";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var count = 0;
        long totalBytes = 0;
        var revisionBytes = new byte[sizeof(long)];
        var lengthBytes = new byte[sizeof(uint)];
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (++count > E2EFixturePackageVerifier.MaximumEntries) throw new E2EFixtureVerificationException();
            var idBlob = ReadBlob(reader, 0, 16);
            if (idBlob.Length != 16) throw new E2EFixtureVerificationException();
            var id = new Guid(idBlob, bigEndian: true);
            if (id == Guid.Empty) throw new E2EFixtureVerificationException();
            var revision = reader.GetInt64(1);
            if (revision <= 0) throw new E2EFixtureVerificationException();
            var envelopeBytes = ReadBlob(reader, 2, maximumEnvelopeBytes);
            if (envelopeBytes.Length == 0) throw new E2EFixtureVerificationException();
            totalBytes = checked(totalBytes + envelopeBytes.Length);
            if (totalBytes > E2EFixturePackageVerifier.MaximumEncryptedRecordBytes) throw new E2EFixtureVerificationException();
            var envelope = CryptoEnvelopeCodec.Deserialize(envelopeBytes, header.VaultId);
            var expectedPurpose = type == 1 ? EnvelopePurpose.VaultEntry : EnvelopePurpose.VaultNote;
            if (envelope.Context.Purpose != expectedPurpose || envelope.Context.KeyId != header.VaultKeyId
                || envelope.Context.RecordId != id || envelope.Context.SchemaVersion != VaultEnvelopeBinding.Version)
                throw new E2EFixtureVerificationException();

            hash.AppendData([type]);
            hash.AppendData(idBlob);
            BinaryPrimitives.WriteInt64LittleEndian(revisionBytes, revision);
            hash.AppendData(revisionBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(lengthBytes, checked((uint)envelopeBytes.Length));
            hash.AppendData(lengthBytes);
            hash.AppendData(envelopeBytes);
            CryptographicOperations.ZeroMemory(envelopeBytes);
        }
        return count;
    }

    private static Guid ReadGuid(SqliteDataReader reader, int ordinal)
    {
        var bytes = ReadBlob(reader, ordinal, 16);
        return bytes.Length == 16 ? new Guid(bytes, bigEndian: true) : throw new E2EFixtureVerificationException();
    }

    private static byte[] ReadBlob(SqliteDataReader reader, int ordinal, int maximumLength)
    {
        if (reader.IsDBNull(ordinal)) throw new E2EFixtureVerificationException();
        var length = reader.GetBytes(ordinal, 0, null, 0, 0);
        if (length is <= 0 || length > maximumLength) throw new E2EFixtureVerificationException();
        var bytes = new byte[checked((int)length)];
        _ = reader.GetBytes(ordinal, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static async Task<long> ScalarLongAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    private static async Task<long> CountRowsAsync(SqliteConnection connection, string table, CancellationToken cancellationToken)
        => await ScalarLongAsync(connection, $"SELECT COUNT(*) FROM {table};", cancellationToken).ConfigureAwait(false);

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
