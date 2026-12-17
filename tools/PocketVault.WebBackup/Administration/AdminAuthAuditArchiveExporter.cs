// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Administration;

public sealed record AdminAuthAuditArchiveExport(
    string RecordsPath,
    string IndexPath,
    long RowCount,
    DateTimeOffset ExportedUtc);

public static class AdminAuthAuditArchiveExporter
{
    private static readonly byte[] LineFeed = [(byte)'\n'];
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 8
    };

    public static async Task<AdminAuthAuditArchiveExport> ExportAsync(string connectionString,
        string stagingDirectory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);

        var stagingRoot = Path.GetFullPath(stagingDirectory);
        EnsureNoReparsePoints(stagingRoot);
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(stagingRoot);
        var archiveDirectory = Path.Combine(stagingRoot, "admin_auth_audit");
        if (Directory.Exists(archiveDirectory) || File.Exists(archiveDirectory))
            throw new IOException("The audit archive staging path already exists.");
        Directory.CreateDirectory(archiveDirectory);

        var recordsPath = Path.Combine(archiveDirectory, "records.ndjson");
        var indexPath = Path.Combine(archiveDirectory, "index.json");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            var token = timeout.Token;

            var sqlOptions = new SqlConnectionStringBuilder(connectionString)
            {
                ApplicationName = "PocketVault.AdminAuthAuditArchive"
            };
            await using var connection = new SqlConnection(sqlOptions.ConnectionString);
            await connection.OpenAsync(token).ConfigureAwait(false);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, "SET LOCK_TIMEOUT 30000;", token).ConfigureAwait(false);
            var expectedCount = await ReadCountWithExclusiveLockAsync(connection, transaction, token).ConfigureAwait(false);
            await EnsureAuditTablePrimaryKeyAsync(connection, transaction, token).ConfigureAwait(false);
            var exportedUtc = DateTimeOffset.UtcNow;

            await using (var records = new FileStream(recordsPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var command = new SqlCommand(RowsSql, connection, transaction) { CommandTimeout = 600 })
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, token).ConfigureAwait(false))
            {
                long rowCount = 0;
                AuditArchiveRow? first = null;
                AuditArchiveRow? previous = null;
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    token.ThrowIfCancellationRequested();
                    var row = ReadRow(reader);
                    ValidateRow(row);
                    if (previous is not null && Compare(previous, row) >= 0)
                        throw new InvalidDataException("The administrative audit source is not in unique chronological order.");

                    var bytes = JsonSerializer.SerializeToUtf8Bytes(row, JsonOptions);
                    if (bytes.Length > AdminAuthAuditArchiveReader.MaximumLineBytes)
                        throw new InvalidDataException("An administrative audit record exceeds supported export limits.");
                    await records.WriteAsync(bytes, token).ConfigureAwait(false);
                    await records.WriteAsync(LineFeed, token).ConfigureAwait(false);
                    first ??= row;
                    previous = row;
                    rowCount = checked(rowCount + 1);
                    if (rowCount > expectedCount)
                        throw new InvalidDataException("The administrative audit source changed during export.");
                }

                if (rowCount != expectedCount)
                    throw new InvalidDataException("The administrative audit row count changed during export.");
                await records.FlushAsync(token).ConfigureAwait(false);

                var index = new AdminAuthAuditArchiveIndex(1, exportedUtc, rowCount,
                    first?.AtUtc, previous?.AtUtc, first?.AuditId, previous?.AuditId);
                var indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, JsonOptions);
                if (indexBytes.Length > AdminAuthAuditArchiveReader.MaximumIndexBytes)
                    throw new InvalidDataException("The administrative audit index exceeds supported export limits.");
                await using var indexFile = new FileStream(indexPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await indexFile.WriteAsync(indexBytes, token).ConfigureAwait(false);
                await indexFile.FlushAsync(token).ConfigureAwait(false);
            }

            await ExecuteAsync(connection, transaction, "SET LOCK_TIMEOUT -1;", token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
            return new AdminAuthAuditArchiveExport(recordsPath, indexPath, expectedCount, exportedUtc);
        }
        catch
        {
            DeletePartialArchive(archiveDirectory);
            throw;
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction transaction,
        string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 600 };
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureAuditTablePrimaryKeyAsync(SqlConnection connection, SqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT CASE WHEN OBJECT_ID(N'dbo.admin_auth_audit', N'U') IS NOT NULL
                AND EXISTS (
                    SELECT 1 FROM sys.indexes i
                    WHERE i.object_id = OBJECT_ID(N'dbo.admin_auth_audit', N'U')
                      AND i.is_primary_key = 1
                      AND (SELECT COUNT(*) FROM sys.index_columns ic
                           WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0) = 1
                      AND EXISTS (SELECT 1 FROM sys.index_columns ic
                                  JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id
                                    AND ic.key_ordinal = 1 AND c.name = N'audit_id')
                ) THEN 1 ELSE 0 END;
            """;
        await using var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 600 };
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidDataException("The administrative audit table or its audit_id primary key is unavailable.");
    }

    private static async Task<long> ReadCountWithExclusiveLockAsync(SqlConnection connection,
        SqlTransaction transaction, CancellationToken cancellationToken)
    {
        const string sql = "SELECT COUNT_BIG(*) FROM dbo.admin_auth_audit WITH (TABLOCKX, HOLDLOCK);";
        await using var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 600 };
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private const string RowsSql = """
        SELECT audit_id, administrator_id, event_type, at_utc, correlation_id, operator_hash, reason_hash
        FROM dbo.admin_auth_audit WITH (TABLOCKX, HOLDLOCK)
        ORDER BY at_utc, CONVERT(char(36), audit_id) COLLATE Latin1_General_100_BIN2;
        """;

    private static AuditArchiveRow ReadRow(SqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.IsDBNull(1) ? null : reader.GetGuid(1),
        reader.GetString(2),
        reader.GetFieldValue<DateTimeOffset>(3),
        reader.GetGuid(4),
        reader.IsDBNull(5) ? null : (byte[])reader.GetValue(5),
        reader.IsDBNull(6) ? null : (byte[])reader.GetValue(6));

    private static void ValidateRow(AuditArchiveRow row)
    {
        if (row.EventType is null || row.EventType.Length > 200
            || row.OperatorHash is { Length: > 32 } || row.ReasonHash is { Length: > 32 })
            throw new InvalidDataException("The administrative audit source exceeds the expected SQL column bounds.");
    }

    private static int Compare(AuditArchiveRow left, AuditArchiveRow right)
    {
        var byTime = left.AtUtc.CompareTo(right.AtUtc);
        return byTime != 0 ? byTime : StringComparer.OrdinalIgnoreCase.Compare(
            left.AuditId.ToString("D"), right.AuditId.ToString("D"));
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(path);
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The audit archive staging path contains a reparse point.");
            current = current.Parent;
        }
    }

    private static void DeletePartialArchive(string directory)
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private sealed record AuditArchiveRow(Guid AuditId, Guid? AdministratorId, string EventType,
        DateTimeOffset AtUtc, Guid CorrelationId, byte[]? OperatorHash, byte[]? ReasonHash);
}
