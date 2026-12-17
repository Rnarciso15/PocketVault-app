// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Administration;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminAuthAuditArchiveSqlTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly string _stagingRoot = Path.Combine(Path.GetTempPath(), "PocketVaultAuditExportTests_" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE dbo.admin_auth_audit (
                audit_id uniqueidentifier NOT NULL PRIMARY KEY,
                administrator_id uniqueidentifier NULL,
                event_type nvarchar(200) NOT NULL,
                at_utc datetimeoffset NOT NULL,
                correlation_id uniqueidentifier NOT NULL,
                operator_hash varbinary(32) NULL,
                reason_hash varbinary(32) NULL
            );
            """;
        await command.ExecuteNonQueryAsync();
        Directory.CreateDirectory(_stagingRoot);
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_stagingRoot)) Directory.Delete(_stagingRoot, recursive: true);
        }
        finally
        {
            await _fixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task Exports_empty_table_and_preserves_source()
    {
        var result = await ExportAsync();

        Assert.Equal(0, result.RowCount);
        Assert.Empty(await File.ReadAllBytesAsync(result.RecordsPath));
        Assert.Equal(0L, await ReadSourceCountAsync());
        Assert.Equal(0L, (await AdminAuthAuditArchiveReader.ValidateAsync(ArchiveRoot(result),
            CreateManifest(result), CancellationToken.None)).RowCount);
    }

    [Fact]
    public async Task Exports_all_fields_in_stable_order_and_preserves_source()
    {
        var atUtc = new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);
        var first = new SyntheticAuditRow(Guid.Parse("00000000-0000-0000-0000-000000000001"), null,
            string.Concat(Enumerable.Repeat("😀", 100)), atUtc, Guid.Parse("10000000-0000-0000-0000-000000000001"), null, null);
        var second = new SyntheticAuditRow(Guid.Parse("00000000-0000-0000-0000-000000000002"),
            Guid.Parse("20000000-0000-0000-0000-000000000001"), "synthetic-login", atUtc,
            Guid.Parse("10000000-0000-0000-0000-000000000002"), Enumerable.Range(0, 32).Select(value => (byte)value).ToArray(),
            Enumerable.Range(32, 32).Select(value => (byte)value).ToArray());
        await InsertAsync(second);
        await InsertAsync(first);

        var result = await ExportAsync();
        var rows = (await File.ReadAllLinesAsync(result.RecordsPath))
            .Select(line => JsonSerializer.Deserialize<SyntheticAuditRow>(line, JsonOptions)!)
            .ToArray();

        Assert.Equal(2, result.RowCount);
        Assert.Equal(first.AuditId, rows[0].AuditId);
        Assert.Equal(first.EventType, rows[0].EventType);
        Assert.Equal(first.AtUtc, rows[0].AtUtc);
        Assert.Null(rows[0].AdministratorId);
        Assert.Null(rows[0].OperatorHash);
        Assert.Null(rows[0].ReasonHash);
        Assert.Equal(second.AuditId, rows[1].AuditId);
        Assert.Equal(second.AdministratorId, rows[1].AdministratorId);
        Assert.Equal(second.EventType, rows[1].EventType);
        Assert.Equal(second.AtUtc, rows[1].AtUtc);
        Assert.Equal(second.CorrelationId, rows[1].CorrelationId);
        Assert.Equal(second.OperatorHash, rows[1].OperatorHash);
        Assert.Equal(second.ReasonHash, rows[1].ReasonHash);
        Assert.Equal(2L, await ReadSourceCountAsync());
        Assert.Equal(2L, (await AdminAuthAuditArchiveReader.ValidateAsync(ArchiveRoot(result),
            CreateManifest(result), CancellationToken.None)).RowCount);
    }

    [Fact]
    public async Task Waits_for_open_writer_then_includes_its_committed_row()
    {
        await using var writer = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        var row = NewRow(Guid.Parse("00000000-0000-0000-0000-000000000003"), DateTimeOffset.UtcNow);
        await InsertAsync(writer, transaction, row);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var exportTask = AdminAuthAuditArchiveExporter.ExportAsync(_fixture.ConnectionString,
            Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N")), cancellation.Token);
        var committed = false;
        try
        {
            await WaitForExporterLockWaitAsync(cancellation.Token);
            await transaction.CommitAsync(cancellation.Token);
            committed = true;
            var result = await exportTask;
            Assert.Equal(1, result.RowCount);
            Assert.Contains(row.AuditId.ToString("D"), await File.ReadAllTextAsync(result.RecordsPath), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (!committed)
            {
                cancellation.Cancel();
                try { await transaction.RollbackAsync(CancellationToken.None); } catch (SqlException) { }
            }
            try { await exportTask; } catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Snapshot_table_lock_blocks_new_writer_until_transaction_commits()
    {
        await using var snapshot = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await snapshot.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await using (var lockCommand = snapshot.CreateCommand())
        {
            lockCommand.Transaction = transaction;
            lockCommand.CommandText = "SELECT COUNT_BIG(*) FROM dbo.admin_auth_audit WITH (TABLOCKX, HOLDLOCK);";
            _ = await lockCommand.ExecuteScalarAsync();
        }

        var writerApplication = "PocketVault.AdminAuthAuditArchiveTestWriter";
        var writerOptions = new SqlConnectionStringBuilder(_fixture.ConnectionString) { ApplicationName = writerApplication };
        await using var writer = new SqlConnection(writerOptions.ConnectionString);
        await writer.OpenAsync();
        var row = NewRow(Guid.Parse("00000000-0000-0000-0000-000000000004"), DateTimeOffset.UtcNow);
        var insertTask = InsertAsync(writer, null, row);
        var committed = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await WaitForBlockedWriterAsync(writerApplication, timeout.Token);
            Assert.False(insertTask.IsCompleted);
            await transaction.CommitAsync(timeout.Token);
            committed = true;
            await insertTask;
            Assert.Equal(1L, await ReadSourceCountAsync());
        }
        finally
        {
            if (!committed)
            {
                try { await transaction.RollbackAsync(CancellationToken.None); } catch (SqlException) { }
                try { await insertTask; } catch (SqlException) { }
            }
        }
    }

    [Fact]
    public async Task Cancelling_export_while_waiting_for_snapshot_lock_cleans_staging_without_changing_source()
    {
        await using var writer = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        var row = NewRow(Guid.Parse("00000000-0000-0000-0000-000000000005"), DateTimeOffset.UtcNow);
        await InsertAsync(writer, transaction, row);
        var stage = Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N"));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var exportTask = AdminAuthAuditArchiveExporter.ExportAsync(_fixture.ConnectionString, stage, cancellation.Token);
        var committed = false;
        try
        {
            await WaitForExporterLockWaitAsync(cancellation.Token);
            cancellation.Cancel();
            var exception = await Record.ExceptionAsync(async () => await exportTask);
            Assert.NotNull(exception);
            Assert.False(Directory.Exists(Path.Combine(stage, "admin_auth_audit")));
            await transaction.CommitAsync(CancellationToken.None);
            committed = true;
            Assert.Equal(1L, await ReadSourceCountAsync());
        }
        finally
        {
            if (!committed)
            {
                cancellation.Cancel();
                try { await transaction.RollbackAsync(CancellationToken.None); } catch (SqlException) { }
            }
            try { await exportTask; } catch (Exception) { }
        }
    }

    [Fact]
    public async Task Invalid_source_row_after_lock_keeps_source_and_releases_writer_lock()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using (var alter = connection.CreateCommand())
        {
            alter.CommandText = "ALTER TABLE dbo.admin_auth_audit ALTER COLUMN event_type nvarchar(max) NOT NULL;";
            await alter.ExecuteNonQueryAsync();
        }

        var invalidRow = NewRow(Guid.Parse("00000000-0000-0000-0000-000000000006"), DateTimeOffset.UtcNow)
            with { EventType = new string('x', 201) };
        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = """
                INSERT INTO dbo.admin_auth_audit(audit_id, administrator_id, event_type, at_utc, correlation_id, operator_hash, reason_hash)
                VALUES(@audit, NULL, @event, @at, @correlation, NULL, NULL);
                """;
            insert.Parameters.Add("@audit", System.Data.SqlDbType.UniqueIdentifier).Value = invalidRow.AuditId;
            insert.Parameters.Add("@event", System.Data.SqlDbType.NVarChar, -1).Value = invalidRow.EventType;
            insert.Parameters.Add("@at", System.Data.SqlDbType.DateTimeOffset).Value = invalidRow.AtUtc;
            insert.Parameters.Add("@correlation", System.Data.SqlDbType.UniqueIdentifier).Value = invalidRow.CorrelationId;
            await insert.ExecuteNonQueryAsync();
        }

        var stage = Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N"));
        await Assert.ThrowsAsync<InvalidDataException>(() => AdminAuthAuditArchiveExporter.ExportAsync(
            _fixture.ConnectionString, stage, CancellationToken.None));

        Assert.False(Directory.Exists(Path.Combine(stage, "admin_auth_audit")));
        Assert.Equal(1L, await ReadSourceCountAsync());
        await InsertAsync(NewRow(Guid.Parse("00000000-0000-0000-0000-000000000007"), DateTimeOffset.UtcNow));
        Assert.Equal(2L, await ReadSourceCountAsync());
    }

    [Fact]
    public async Task Select_only_principal_can_take_snapshot_lock_without_write_permission()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE USER [audit_archive_select_only] WITHOUT LOGIN;
            GRANT SELECT ON dbo.admin_auth_audit TO [audit_archive_select_only];
            EXECUTE AS USER = N'audit_archive_select_only';
            SET LOCK_TIMEOUT 30000;
            BEGIN TRANSACTION;
            IF (SELECT CASE WHEN OBJECT_ID(N'dbo.admin_auth_audit', N'U') IS NOT NULL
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
                ) THEN 1 ELSE 0 END) <> 1 THROW 51000, N'Synthetic audit key metadata check failed.', 1;
            SELECT COUNT_BIG(*) FROM dbo.admin_auth_audit WITH (TABLOCKX, HOLDLOCK);
            SELECT audit_id, administrator_id, event_type, at_utc, correlation_id, operator_hash, reason_hash
                FROM dbo.admin_auth_audit WITH (TABLOCKX, HOLDLOCK)
                ORDER BY at_utc, CONVERT(char(36), audit_id) COLLATE Latin1_General_100_BIN2;
            ROLLBACK TRANSACTION;
            REVERT;
            """;
        await command.ExecuteNonQueryAsync();

        command.CommandText = """
            EXECUTE AS USER = N'audit_archive_select_only';
            BEGIN TRY
                INSERT INTO dbo.admin_auth_audit(audit_id, event_type, at_utc, correlation_id)
                VALUES(NEWID(), N'synthetic-denied', SYSUTCDATETIME(), NEWID());
                SELECT CAST(0 AS int);
            END TRY
            BEGIN CATCH
                SELECT ERROR_NUMBER();
            END CATCH;
            REVERT;
            """;
        Assert.Equal(229, Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0L, await ReadSourceCountAsync());
    }

    private Task<AdminAuthAuditArchiveExport> ExportAsync() => AdminAuthAuditArchiveExporter.ExportAsync(
        _fixture.ConnectionString, Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N")), CancellationToken.None);

    private async Task InsertAsync(SyntheticAuditRow row)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await InsertAsync(connection, null, row);
    }

    private static async Task InsertAsync(SqlConnection connection, SqlTransaction? transaction, SyntheticAuditRow row)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO dbo.admin_auth_audit(audit_id, administrator_id, event_type, at_utc, correlation_id, operator_hash, reason_hash)
            VALUES(@audit, @administrator, @event, @at, @correlation, @operator, @reason);
            """;
        command.Parameters.Add("@audit", System.Data.SqlDbType.UniqueIdentifier).Value = row.AuditId;
        command.Parameters.Add("@administrator", System.Data.SqlDbType.UniqueIdentifier).Value = (object?)row.AdministratorId ?? DBNull.Value;
        command.Parameters.Add("@event", System.Data.SqlDbType.NVarChar, 200).Value = row.EventType;
        command.Parameters.Add("@at", System.Data.SqlDbType.DateTimeOffset).Value = row.AtUtc;
        command.Parameters.Add("@correlation", System.Data.SqlDbType.UniqueIdentifier).Value = row.CorrelationId;
        command.Parameters.Add("@operator", System.Data.SqlDbType.VarBinary, 32).Value = (object?)row.OperatorHash ?? DBNull.Value;
        command.Parameters.Add("@reason", System.Data.SqlDbType.VarBinary, 32).Value = (object?)row.ReasonHash ?? DBNull.Value;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> ReadSourceCountAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM dbo.admin_auth_audit;";
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task WaitForExporterLockWaitAsync(CancellationToken cancellationToken)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM sys.dm_exec_requests r
            JOIN sys.dm_exec_sessions s ON s.session_id = r.session_id
            WHERE s.program_name = N'PocketVault.AdminAuthAuditArchive'
              AND r.wait_type LIKE N'LCK_M_%'
              AND r.blocking_session_id > 0;
            """;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture) > 0)
                return;
            await Task.Delay(25, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task WaitForBlockedWriterAsync(string applicationName, CancellationToken cancellationToken)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM sys.dm_exec_requests r
            JOIN sys.dm_exec_sessions s ON s.session_id = r.session_id
            WHERE s.program_name = @application
              AND r.wait_type LIKE N'LCK_M_%'
              AND r.blocking_session_id > 0;
            """;
        command.Parameters.Add("@application", System.Data.SqlDbType.NVarChar, 128).Value = applicationName;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture) > 0)
                return;
            await Task.Delay(25, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static BackupManifest CreateManifest(AdminAuthAuditArchiveExport result)
    {
        var records = File.ReadAllBytes(result.RecordsPath);
        var index = File.ReadAllBytes(result.IndexPath);
        return new BackupManifest(1, result.ExportedUtc, new string('A', 40), false,
        [
            Entry(AdminAuthAuditArchiveReader.RecordsRelativePath, records, result.ExportedUtc),
            Entry(AdminAuthAuditArchiveReader.IndexRelativePath, index, result.ExportedUtc)
        ]);
    }

    private static string ArchiveRoot(AdminAuthAuditArchiveExport result) =>
        Directory.GetParent(Path.GetDirectoryName(result.RecordsPath)!)!.FullName;

    private static BackupManifestEntry Entry(string path, byte[] bytes, DateTimeOffset timestamp) =>
        new(path, bytes.LongLength, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), timestamp);

    private static SyntheticAuditRow NewRow(Guid id, DateTimeOffset atUtc) =>
        new(id, null, "synthetic-concurrent-insert", atUtc, Guid.NewGuid(), null, null);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record SyntheticAuditRow(Guid AuditId, Guid? AdministratorId, string EventType, DateTimeOffset AtUtc,
        Guid CorrelationId, byte[]? OperatorHash, byte[]? ReasonHash);
}
