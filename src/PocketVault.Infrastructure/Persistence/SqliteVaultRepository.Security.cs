// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository
{
    public async Task<VaultSecurityMetadata?> ReadSecurityMetadataAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureSecuritySchemaAsync(connection, cancellationToken);
        var id = ToBlob(vaultId);
        await using var context = CreateDbContext(connection);
        var value = await context.Set<SqliteVaultSecurityRow>().AsNoTracking()
            .Where(row => row.Singleton == 1 && row.VaultId == id)
            .Select(row => row.Metadata)
            .SingleOrDefaultAsync(cancellationToken);
        if (value is null) return null;
        try
        {
            var metadata = JsonSerializer.Deserialize<VaultSecurityMetadata>(value)
                ?? throw new VaultFormatException("The vault security metadata is empty.");
            if (metadata.VaultId != vaultId) throw new VaultFormatException("The vault security metadata belongs to a different vault.");
            return metadata;
        }
        catch (JsonException) { throw new VaultFormatException("The vault security metadata is invalid."); }
    }

    public async Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken = default)
        => await ReplaceSecurityMetadataCoreAsync(metadata, null, cancellationToken).ConfigureAwait(false);

    public async Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, VaultAccess access,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(access);
        if (metadata.VaultId != access.Header.VaultId)
            throw new VaultFormatException("The security metadata does not identify the active vault.");
        await ReplaceSecurityMetadataCoreAsync(metadata, access, cancellationToken).ConfigureAwait(false);
    }

    private async Task ReplaceSecurityMetadataCoreAsync(VaultSecurityMetadata metadata, VaultAccess? access,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (metadata.FidoEnvelopes is null || metadata.FidoFactors is null || metadata.RecoverySalt.Length < 16 || metadata.RecoveryKeyCheck.Length == 0)
            throw new VaultFormatException("The vault security metadata is invalid.");

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await EnsureSecuritySchemaAsync(connection, transaction, cancellationToken);
        using var header = connection.CreateCommand();
        header.Transaction = transaction;
        header.CommandText = "SELECT vault_id FROM vault_header WHERE singleton = 1;";
        var storedVaultId = await header.ExecuteScalarAsync(cancellationToken);
        if (storedVaultId is null || !((byte[])storedVaultId).AsSpan().SequenceEqual(ToBlob(metadata.VaultId)))
            throw new VaultFormatException("The security metadata does not identify the current vault.");

        var serializedMetadata = JsonSerializer.SerializeToUtf8Bytes(metadata);
        await using (var context = CreateDbContext(connection, transaction))
        {
            var row = await context.Set<SqliteVaultSecurityRow>().SingleOrDefaultAsync(row => row.Singleton == 1, cancellationToken);
            if (row is null)
            {
                row = new SqliteVaultSecurityRow { Singleton = 1 };
                context.Add(row);
            }
            row.VaultId = ToBlob(metadata.VaultId);
            row.Generation = metadata.Generation;
            row.Metadata = serializedMetadata;
            await context.SaveChangesAsync(cancellationToken);
        }
        // Cancellation cannot stop SQLite once its synchronous commit has started. Check the
        // session at the final persistence boundary so revoked metadata never becomes durable.
        access?.ThrowIfRevoked();
        await transaction.CommitAsync(cancellationToken);
    }

    private static Task EnsureSecuritySchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
        => EnsureSecuritySchemaAsync(connection, null, cancellationToken);

    private static async Task EnsureSecuritySchemaAsync(SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        await EnsureSchemaTableAsync<SqliteVaultSecurityRow>(connection, transaction, cancellationToken);
    }
}
