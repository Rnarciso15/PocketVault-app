// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;
using PocketVault.Core.Recovery;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository
{
    public async Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default)
    {
        ValidateHeaderForWrite(header);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await ExecuteSchemaAsync(connection, transaction, cancellationToken);
        using var count = connection.CreateCommand();
        count.Transaction = transaction;
        count.CommandText = "SELECT COUNT(*) FROM vault_header;";
        if (Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken)) != 0)
            throw new InvalidOperationException("A vault already exists at this location.");
        await using (var context = CreateDbContext(connection, transaction))
        {
            context.Add(new SqliteVaultHeaderRow
            {
                Singleton = 1,
                FormatVersion = header.FormatVersion,
                SchemaVersion = header.SchemaVersion,
                VaultId = ToBlob(header.VaultId),
                KdfAlgorithm = (byte)header.KdfAlgorithm,
                KdfMemoryKiB = header.KdfParameters.MemoryKiB,
                KdfIterations = header.KdfParameters.Iterations,
                KdfParallelism = header.KdfParameters.Parallelism,
                Salt = header.Salt,
                VaultKeyId = ToBlob(header.VaultKeyId),
                WrappedVaultKey = header.WrappedVaultKey
            });
            await context.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        VaultHeader header;
        await using (var transaction = connection.BeginTransaction(deferred: true))
        {
            await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
                SELECT EXISTS(SELECT 1 FROM vault_header WHERE singleton = 1 AND (
                    typeof(vault_id) <> 'blob' OR length(vault_id) <> 16 OR
                    typeof(salt) <> 'blob' OR length(salt) > 16 OR
                    typeof(vault_key_id) <> 'blob' OR length(vault_key_id) <> 16 OR
                    typeof(wrapped_vault_key) <> 'blob' OR length(wrapped_vault_key) > {MaximumEnvelopeBytes}));
                """, cancellationToken);
            await using var context = CreateDbContext(connection, transaction);
            var rows = await context.Set<SqliteVaultHeaderRow>().AsNoTracking()
                .Where(row => row.Singleton == 1).Take(2).ToListAsync(cancellationToken);
            if (rows.Count == 0) throw new VaultFormatException("The vault header is missing.");
            if (rows.Count > 1) throw new VaultFormatException("The vault header is ambiguous.");
            var row = rows[0];
            header = new VaultHeader(
                checked((byte)row.FormatVersion),
                checked((uint)row.SchemaVersion),
                new Guid(row.VaultId, bigEndian: true),
                (KdfAlgorithm)row.KdfAlgorithm,
                new KdfParameters(row.KdfMemoryKiB, row.KdfIterations, row.KdfParallelism),
                row.Salt,
                new Guid(row.VaultKeyId, bigEndian: true),
                row.WrappedVaultKey);
        }
        VaultHeaderContextCodec.ValidateHeaderFields(header);
        if (header.SchemaVersion == VaultHeaderContextCodec.RecoveryKitSchemaVersion)
            await ValidateRecoveryKitRowAsync(connection, header, cancellationToken);
        return header;
    }

    private static async Task ValidateRecoveryKitRowAsync(SqliteConnection connection, VaultHeader header,
        CancellationToken cancellationToken)
    {
        using var table = connection.CreateCommand();
        table.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='vault_recovery_kit';";
        if (await table.ExecuteScalarAsync(cancellationToken) is null)
            throw new VaultFormatException("O kit de recuperação está ausente num cofre de esquema 4.");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT vault_id, recovery_id, generation, descriptor FROM vault_recovery_kit WHERE singleton=1;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new VaultFormatException("O kit de recuperação está ausente num cofre de esquema 4.");
        var vaultId = ReadGuid(reader, 0);
        var recoveryId = ReadGuid(reader, 1);
        var generation = ReadInt64(reader, 2);
        var descriptor = RecoveryKitCodec.Deserialize(ReadBlob(reader, 3, RecoveryKitCodec.SerializedSize));
        if (await reader.ReadAsync(cancellationToken) || vaultId != header.VaultId || descriptor.VaultId != header.VaultId
            || descriptor.VaultKeyId != header.VaultKeyId || recoveryId != descriptor.RecoveryId
            || generation != checked((long)descriptor.Generation))
            throw new VaultFormatException("O kit de recuperação não corresponde ao cabeçalho do cofre.");
    }

    public async Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default)
    {
        ValidateHeaderForWrite(header);
        await using var connection = await OpenAsync(cancellationToken);
        await using var context = CreateDbContext(connection);
        if (await context.Set<SqliteVaultHeaderRow>().Where(row => row.Singleton == 1)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.FormatVersion, (int)header.FormatVersion)
                .SetProperty(row => row.SchemaVersion, (long)header.SchemaVersion)
                .SetProperty(row => row.VaultId, ToBlob(header.VaultId))
                .SetProperty(row => row.KdfAlgorithm, (byte)header.KdfAlgorithm)
                .SetProperty(row => row.KdfMemoryKiB, header.KdfParameters.MemoryKiB)
                .SetProperty(row => row.KdfIterations, header.KdfParameters.Iterations)
                .SetProperty(row => row.KdfParallelism, header.KdfParameters.Parallelism)
                .SetProperty(row => row.Salt, header.Salt)
                .SetProperty(row => row.VaultKeyId, ToBlob(header.VaultKeyId))
                .SetProperty(row => row.WrappedVaultKey, header.WrappedVaultKey), cancellationToken) != 1)
            throw new VaultFormatException("The vault header is missing.");
    }

    // O mesmo teto que a leitura aplica ao blob, para que nada gravado seja depois recusado ao abrir.
    private static void ValidateHeaderForWrite(VaultHeader header)
    {
        VaultHeaderContextCodec.ValidateHeaderFields(header);
        if (header.WrappedVaultKey.Length > MaximumEnvelopeBytes)
            throw new VaultFormatException("The vault header is invalid.");
    }
}
