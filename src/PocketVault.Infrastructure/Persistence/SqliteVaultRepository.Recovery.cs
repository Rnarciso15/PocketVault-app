// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository : IRecoveryKitStore
{
    public async Task<RecoveryKitState> ReadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM vault_header WHERE singleton=1 AND (
                typeof(vault_id) <> 'blob' OR length(vault_id) <> 16 OR typeof(salt) <> 'blob' OR length(salt) > 16
                OR typeof(vault_key_id) <> 'blob' OR length(vault_key_id) <> 16 OR typeof(wrapped_vault_key) <> 'blob'
                OR length(wrapped_vault_key) > {MaximumEnvelopeBytes}));
            """, cancellationToken);
        var hasRecoveryTable = await TableExistsAsync(connection, transaction, "vault_recovery_kit", cancellationToken);
        if (hasRecoveryTable)
            await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
                SELECT EXISTS(SELECT 1 FROM vault_recovery_kit WHERE singleton=1 AND
                    (typeof(descriptor) <> 'blob' OR length(descriptor) > {RecoveryKitCodec.SerializedSize}));
                """, cancellationToken);
        var hasSecurityTable = await TableExistsAsync(connection, transaction, "vault_security", cancellationToken);

        await using var context = CreateDbContext(connection, transaction);
        var headerRow = await context.Set<SqliteVaultHeaderRow>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Singleton == 1, cancellationToken)
            ?? throw new VaultFormatException("The vault header is missing.");
        var header = new VaultHeader(checked((byte)headerRow.FormatVersion), checked((uint)headerRow.SchemaVersion),
            new Guid(headerRow.VaultId, bigEndian: true), (KdfAlgorithm)headerRow.KdfAlgorithm,
            new KdfParameters(headerRow.KdfMemoryKiB, headerRow.KdfIterations, headerRow.KdfParallelism),
            headerRow.Salt, new Guid(headerRow.VaultKeyId, bigEndian: true), headerRow.WrappedVaultKey);
        VaultHeaderContextCodec.ValidateHeaderFields(header);

        var headerVaultId = ToBlob(header.VaultId);
        byte[]? descriptor = hasRecoveryTable
            ? await context.Set<SqliteVaultRecoveryKitRow>().AsNoTracking()
                .Where(row => row.Singleton == 1 && row.VaultId == headerVaultId)
                .Select(row => row.Descriptor).SingleOrDefaultAsync(cancellationToken)
            : null;
        RecoveryKitRecord? kit = descriptor is null ? null : RecoveryKitCodec.Deserialize(descriptor);

        byte[]? securityBytes = null;
        if (hasSecurityTable)
        {
            using var securityCommand = connection.CreateCommand();
            securityCommand.Transaction = transaction;
            securityCommand.CommandText = "SELECT metadata FROM vault_security WHERE singleton=1 AND vault_id=$id;";
            securityCommand.Parameters.AddWithValue("$id", headerVaultId);
            securityBytes = await securityCommand.ExecuteScalarAsync(cancellationToken) as byte[];
        }
        VaultSecurityMetadata? security = null;
        if (securityBytes is not null)
        {
            try { security = JsonSerializer.Deserialize<VaultSecurityMetadata>(securityBytes) ?? throw new VaultFormatException("The vault security metadata is empty."); }
            catch (JsonException) { throw new VaultFormatException("The vault security metadata is invalid."); }
            if (security.VaultId != header.VaultId) throw new VaultFormatException("The vault security metadata belongs to a different vault.");
        }
        if (header.SchemaVersion == VaultHeaderContextCodec.RecoveryKitSchemaVersion
            && (kit is null || kit.VaultId != header.VaultId || kit.VaultKeyId != header.VaultKeyId))
            throw new VaultFormatException("O kit de recuperação não corresponde ao cabeçalho do cofre.");

        await transaction.CommitAsync(cancellationToken);
        return new RecoveryKitState(header, kit, security, securityBytes);
    }

    public async Task<bool> TryCommitAsync(RecoveryKitState expected, RecoveryKitReplacement replacement,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(replacement);
        ValidateReplacement(expected.Header, replacement);
        var expectedGeneration = expected.Kit is null ? 0UL : expected.Kit.Generation;
        if (expectedGeneration >= long.MaxValue || replacement.Kit.Generation != expectedGeneration + 1
            || (expected.Kit is not null && replacement.Kit.RecoveryId == expected.Kit.RecoveryId))
            throw new VaultFormatException("A geração do kit de recuperação não é a seguinte à geração atual.");
        var descriptor = RecoveryKitCodec.Serialize(replacement.Kit);
        var replacementSecurity = replacement.Security is null ? null : JsonSerializer.SerializeToUtf8Bytes(replacement.Security);

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);

        using var currentHeader = connection.CreateCommand(); currentHeader.Transaction = transaction;
        currentHeader.CommandText = "SELECT format_version, schema_version, vault_id, kdf_algorithm, kdf_memory_kib, kdf_iterations, kdf_parallelism, salt, vault_key_id, wrapped_vault_key FROM vault_header WHERE singleton=1;";
        VaultHeader current;
        await using (var reader = await currentHeader.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) throw new VaultFormatException("The vault header is missing.");
            current = new VaultHeader(ReadByte(reader, 0), checked((uint)ReadInt64(reader, 1)), ReadGuid(reader, 2),
                (KdfAlgorithm)ReadByte(reader, 3), new KdfParameters(checked((int)ReadInt64(reader, 4)),
                    checked((int)ReadInt64(reader, 5)), checked((int)ReadInt64(reader, 6))),
                ReadBlob(reader, 7, 16), ReadGuid(reader, 8), ReadBlob(reader, 9, MaximumEnvelopeBytes));
        }
        if (!HeaderEquals(current, expected.Header)) return false;

        // As tabelas de sincronização existem em todo o cofre desbloqueado pela aplicação (a migração do esquema de sync corre no
        // desbloqueio), por isso a sua mera existência não prova que o cofre foi sincronizado. O que recusa o kit é haver estado
        // de sincronização real: operações pendentes, lápides ou um cursor que já avançou.
        if (await HasSyncStateAsync(connection, transaction, cancellationToken))
            throw new VaultFormatException("A recuperação do kit exige um cofre local sem estado de sincronização.");

        SqliteVaultRecoveryKitRow? storedKitRow = null;
        if (await TableExistsAsync(connection, transaction, "vault_recovery_kit", cancellationToken))
            storedKitRow = await context.Set<SqliteVaultRecoveryKitRow>().SingleOrDefaultAsync(
                row => row.Singleton == 1, cancellationToken);
        var expectedDescriptor = expected.Kit is null ? null : RecoveryKitCodec.Serialize(expected.Kit);
        if (!NullableBytesEqual(storedKitRow?.Descriptor, expectedDescriptor)) return false;

        var storedSecurityRow = await context.Set<SqliteVaultSecurityRow>().SingleOrDefaultAsync(
            row => row.Singleton == 1, cancellationToken);
        if (!NullableBytesEqual(storedSecurityRow?.Metadata, expected.SecurityBytes)) return false;

        var schema = current.SchemaVersion;
        var isMigration = schema is 1 or 2;
        if (!isMigration && schema != VaultHeaderContextCodec.RecoveryKitSchemaVersion)
            throw new VaultFormatException("Este cofre não está num esquema que esta migração saiba subir.");
        var documentsExist = await TableExistsAsync(connection, transaction, "documents", cancellationToken);
        if ((schema == 1 && documentsExist) || (schema is 2 or VaultHeaderContextCodec.RecoveryKitSchemaVersion && !documentsExist))
            throw new VaultFormatException("A estrutura de documentos não corresponde ao esquema declarado pelo cofre.");
        if (isMigration && await TableExistsAsync(connection, transaction, "vault_recovery_kit", cancellationToken))
            throw new VaultFormatException("A tabela do kit já existe num esquema sem kit ativo.");
        if ((expected.Security is null) != (replacement.Security is null))
            throw new VaultFormatException("A substituição do kit não pode remover ou introduzir metadados de segurança sem estado correspondente.");
        if (documentsExist) await RequireExpectedDocumentsShapeAsync(connection, transaction);
        if (!isMigration)
        {
            if (!await TableExistsAsync(connection, transaction, "vault_recovery_kit", cancellationToken))
                throw new VaultFormatException("O kit de recuperação está ausente num cofre de esquema 4.");
            await RequireRecoveryKitShapeAsync(connection, transaction);
        }
        if (isMigration)
        {
            await EnsureSchemaTableAsync<SqliteVaultDocumentRow>(connection, transaction, CancellationToken.None);
            await EnsureSchemaTableAsync<SqliteVaultRecoveryKitRow>(connection, transaction, CancellationToken.None);
            await EnsureSchemaTableAsync<SqliteVaultMigrationRow>(connection, transaction, CancellationToken.None);
            using var migration = connection.CreateCommand();
            migration.Transaction = transaction;
            migration.CommandText = "INSERT OR IGNORE INTO migrations(schema_version, applied_utc) VALUES (4, $applied);";
            migration.Parameters.AddWithValue("$applied", DateTimeOffset.UtcNow.ToString("O"));
            await migration.ExecuteNonQueryAsync(CancellationToken.None);
            await RequireExpectedDocumentsShapeAsync(connection, transaction);
            await RequireRecoveryKitShapeAsync(connection, transaction);
        }

        var oldVaultId = ToBlob(current.VaultId);
        var oldVaultKeyId = ToBlob(current.VaultKeyId);
        if (await context.Set<SqliteVaultHeaderRow>()
            .Where(row => row.Singleton == 1 && row.FormatVersion == current.FormatVersion
                && row.SchemaVersion == schema && row.VaultId == oldVaultId
                && row.KdfAlgorithm == (byte)current.KdfAlgorithm
                && row.KdfMemoryKiB == current.KdfParameters.MemoryKiB
                && row.KdfIterations == current.KdfParameters.Iterations
                && row.KdfParallelism == current.KdfParameters.Parallelism
                && row.Salt == current.Salt && row.VaultKeyId == oldVaultKeyId
                && row.WrappedVaultKey == current.WrappedVaultKey)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.SchemaVersion, (long)VaultHeaderContextCodec.RecoveryKitSchemaVersion)
                .SetProperty(row => row.KdfAlgorithm, (byte)replacement.Header.KdfAlgorithm)
                .SetProperty(row => row.KdfMemoryKiB, replacement.Header.KdfParameters.MemoryKiB)
                .SetProperty(row => row.KdfIterations, replacement.Header.KdfParameters.Iterations)
                .SetProperty(row => row.KdfParallelism, replacement.Header.KdfParameters.Parallelism)
                .SetProperty(row => row.Salt, replacement.Header.Salt)
                .SetProperty(row => row.WrappedVaultKey, replacement.Header.WrappedVaultKey),
                CancellationToken.None) != 1) return false;

        if (storedKitRow is null)
        {
            storedKitRow = new SqliteVaultRecoveryKitRow { Singleton = 1 };
            context.Add(storedKitRow);
        }
        storedKitRow.VaultId = ToBlob(replacement.Kit.VaultId);
        storedKitRow.RecoveryId = ToBlob(replacement.Kit.RecoveryId);
        storedKitRow.Generation = checked((long)replacement.Kit.Generation);
        storedKitRow.Descriptor = descriptor;

        if (replacementSecurity is null)
        {
            if (storedSecurityRow is not null) context.Remove(storedSecurityRow);
        }
        else
        {
            if (storedSecurityRow is null)
            {
                storedSecurityRow = new SqliteVaultSecurityRow { Singleton = 1 };
                context.Add(storedSecurityRow);
            }
            storedSecurityRow.VaultId = ToBlob(replacement.Security!.VaultId);
            storedSecurityRow.Generation = replacement.Security.Generation;
            storedSecurityRow.Metadata = replacementSecurity;
        }
        await context.SaveChangesAsync(CancellationToken.None);

        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static void ValidateReplacement(VaultHeader current, RecoveryKitReplacement replacement)
    {
        ValidateHeaderForWrite(replacement.Header);
        var kit = replacement.Kit ?? throw new ArgumentNullException(nameof(replacement.Kit));
        if (replacement.Header.SchemaVersion != VaultHeaderContextCodec.RecoveryKitSchemaVersion
            || replacement.Header.VaultId != current.VaultId || replacement.Header.VaultKeyId != current.VaultKeyId
            || kit.Version != 1 || kit.VaultId != current.VaultId || kit.VaultKeyId != current.VaultKeyId
            || kit.RecoveryId == Guid.Empty || kit.Generation is 0 or > long.MaxValue || kit.WrappedVaultKey.Length != 126
            || (current.SchemaVersion != VaultHeaderContextCodec.RecoveryKitSchemaVersion
                && (replacement.Header.KdfAlgorithm != current.KdfAlgorithm
                    || replacement.Header.KdfParameters != current.KdfParameters
                    || !replacement.Header.Salt.AsSpan().SequenceEqual(current.Salt)))
            || (replacement.Security is not null && replacement.Security.VaultId != current.VaultId))
            throw new VaultFormatException("Os dados preparados para o kit de recuperação são inválidos.");
    }

    private static bool HeaderEquals(VaultHeader a, VaultHeader b) => a.FormatVersion == b.FormatVersion && a.SchemaVersion == b.SchemaVersion
        && a.VaultId == b.VaultId && a.KdfAlgorithm == b.KdfAlgorithm && a.KdfParameters == b.KdfParameters
        && a.VaultKeyId == b.VaultKeyId && a.Salt.AsSpan().SequenceEqual(b.Salt) && a.WrappedVaultKey.AsSpan().SequenceEqual(b.WrappedVaultKey);
    private static bool NullableBytesEqual(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string tableName, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name;";
        command.Parameters.AddWithValue("$name", tableName);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task RequireRecoveryKitShapeAsync(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT name FROM pragma_table_info('vault_recovery_kit') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
        var columns = new List<string>(); while (await reader.ReadAsync(CancellationToken.None)) columns.Add(reader.GetString(0));
        if (!columns.SequenceEqual(["singleton", "vault_id", "recovery_id", "generation", "descriptor"], StringComparer.Ordinal))
            throw new VaultFormatException("A tabela do kit de recuperação tem uma estrutura incompatível.");
    }

    /// <summary>Verdadeiro se alguma tabela de sincronização tem dados (outbox, lápides) ou o cursor já avançou.</summary>
    private static async Task<bool> HasSyncStateAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var (table, query) in new[]
        {
            ("sync_outbox", "SELECT EXISTS(SELECT 1 FROM sync_outbox);"),
            ("sync_tombstones", "SELECT EXISTS(SELECT 1 FROM sync_tombstones);"),
            ("sync_cursor", "SELECT EXISTS(SELECT 1 FROM sync_cursor WHERE store_version <> 0);")
        })
        {
            if (!await TableExistsAsync(connection, transaction, table, cancellationToken)) continue;
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = query;
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0) return true;
        }
        return false;
    }
}
