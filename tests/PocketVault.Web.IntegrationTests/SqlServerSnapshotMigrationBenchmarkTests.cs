// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;
using Xunit.Abstractions;

namespace PocketVault.Web.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerSnapshotMigrationBenchmarkCollection
{
    public const string Name = "SQL snapshot migration benchmark";
}

[Collection(SqlServerSnapshotMigrationBenchmarkCollection.Name)]
public sealed class SqlServerSnapshotMigrationBenchmarkTests : IAsyncLifetime
{
    private const string MigrationId = "20261025_snapshot_record_cascade";
    private const string ForeignKeyName = "FK_vault_sync_snapshot_records_snapshots";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly ITestOutputHelper _output;
    private SqlServerAuthSchemaMigrator Migrator => new(new SqlServerConnectionProvider(_fixture.ConnectionString));

    public SqlServerSnapshotMigrationBenchmarkTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await Migrator.MigrateAsync();
        await ExecuteAsync($"ALTER TABLE dbo.vault_sync_snapshot_records DROP CONSTRAINT {ForeignKeyName}; DELETE FROM dbo.web_schema_migrations WHERE migration_id=N'{MigrationId}';");
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task First_row_table_lock_hint_locks_empty_snapshot_tables()
    {
        var locks = await MeasureLockAcquisitionAsync(countRows: false);
        Assert.Contains("vault_sync_snapshots:X:GRANT", locks.Locks, StringComparison.Ordinal);
        Assert.Contains("vault_sync_snapshot_records:X:GRANT", locks.Locks, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    [InlineData(100_000)]
    [Trait("Category", "SqlBenchmark")]
    public async Task Benchmark_orphan_cleanup_and_trusted_cascade(int snapshotCount)
    {
        var orphanCount = Math.Max(1, snapshotCount / 100);
        var clientMemoryBefore = GC.GetTotalMemory(forceFullCollection: true);
        var seedTimer = Stopwatch.StartNew();
        await SeedAsync(snapshotCount, orphanCount);
        seedTimer.Stop();

        var staged = await MeasureMigrationPhasesWithRollbackAsync();
        var countLockProbe = await MeasureLockAcquisitionAsync(countRows: true);
        var firstRowLockProbe = await MeasureLockAcquisitionAsync(countRows: false);
        var migrationSamples = new List<double>(3);
        for (var run = 0; run < 3; run++)
        {
            if (run > 0)
            {
                await ResetToLegacySchemaAsync();
                await SeedOrphanRecordsAsync(orphanCount);
            }
            var migrationTimer = Stopwatch.StartNew();
            await Migrator.MigrateAsync();
            migrationTimer.Stop();
            migrationSamples.Add(migrationTimer.Elapsed.TotalMilliseconds);
        }

        var postMigration = await ReadCountsAsync();
        Assert.Equal((long)snapshotCount, postMigration.Snapshots);
        Assert.Equal((long)snapshotCount, postMigration.Records);
        Assert.Equal(0L, postMigration.Orphans);
        Assert.True(postMigration.TrustedCascade);

        var clientMemoryAfter = GC.GetTotalMemory(forceFullCollection: true);
        _output.WriteLine(
            "SQLBENCH snapshots={0} validRecords={1} seededRecords={2} orphanRecords={3} seedMs={4:F1} lockMs={5:F1} identifyMs={6:F1} " +
            "deleteMs={7:F1} fkCheckMs={8:F1} rollbackTrialMs={9:F1} actualMigrationMsSamples=[{10}] actualMigrationMedianMs={11:F1} " +
            "countLockProbe=(ms:{12:F1},logicalReads:{13}) topOneLockProbe=(ms:{14:F1},logicalReads:{15},locks:[{16}]) " +
            "locks=[{17}] managedHeapDeltaBytes={18} post=(snapshots:{19},records:{20},orphans:{21},trustedCascade:{22})",
            snapshotCount, snapshotCount, snapshotCount + orphanCount, orphanCount, seedTimer.Elapsed.TotalMilliseconds,
            staged.LockMs, staged.IdentifyMs, staged.DeleteMs, staged.ForeignKeyMs, staged.TransactionMs,
            string.Join(',', migrationSamples.Select(sample => sample.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))),
            Median(migrationSamples), countLockProbe.Milliseconds, countLockProbe.LogicalReads,
            firstRowLockProbe.Milliseconds, firstRowLockProbe.LogicalReads, firstRowLockProbe.Locks,
            staged.Locks, clientMemoryAfter - clientMemoryBefore,
            postMigration.Snapshots, postMigration.Records, postMigration.Orphans, postMigration.TrustedCascade);
    }

    private async Task SeedAsync(int snapshotCount, int orphanCount)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        var createdUtc = DateTimeOffset.UtcNow;

        var snapshots = new DataTable();
        snapshots.Columns.Add("snapshot_id", typeof(Guid));
        snapshots.Columns.Add("vault_id", typeof(Guid));
        snapshots.Columns.Add("store_version", typeof(long));
        snapshots.Columns.Add("expires_utc", typeof(DateTimeOffset));
        var vaultId = SyntheticGuid(1, 0);
        for (var i = 1; i <= snapshotCount; i++)
            snapshots.Rows.Add(SyntheticGuid(i, 0), vaultId, (long)i, createdUtc.AddHours(1));
        await BulkCopyAsync(connection, snapshots, "dbo.vault_sync_snapshots");

        var records = new DataTable();
        records.Columns.Add("snapshot_id", typeof(Guid));
        records.Columns.Add("record_type", typeof(short));
        records.Columns.Add("record_id", typeof(Guid));
        records.Columns.Add("revision", typeof(long));
        records.Columns.Add("envelope", typeof(byte[]));
        for (var i = 1; i <= snapshotCount; i++)
            records.Rows.Add(SyntheticGuid(i, 0), (short)1, SyntheticGuid(i, 1), 1L, new byte[] { 0xA5, 0x5A });
        AddOrphanRecords(records, orphanCount);
        await BulkCopyAsync(connection, records, "dbo.vault_sync_snapshot_records");
    }

    private async Task SeedOrphanRecordsAsync(int orphanCount)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        var records = new DataTable();
        records.Columns.Add("snapshot_id", typeof(Guid));
        records.Columns.Add("record_type", typeof(short));
        records.Columns.Add("record_id", typeof(Guid));
        records.Columns.Add("revision", typeof(long));
        records.Columns.Add("envelope", typeof(byte[]));
        AddOrphanRecords(records, orphanCount);
        await BulkCopyAsync(connection, records, "dbo.vault_sync_snapshot_records");
    }

    private static void AddOrphanRecords(DataTable rows, int orphanCount)
    {
        for (var i = 1; i <= orphanCount; i++)
            rows.Rows.Add(SyntheticGuid(1_000_000 + i, 0), (short)1, SyntheticGuid(1_000_000 + i, 1), 1L, new byte[] { 0xA5, 0x5A });
    }

    private async Task ResetToLegacySchemaAsync() => await ExecuteAsync($@"
ALTER TABLE dbo.vault_sync_snapshot_records DROP CONSTRAINT {ForeignKeyName};
DELETE FROM dbo.web_schema_migrations WHERE migration_id=N'{MigrationId}';");

    private async Task<PhaseMeasurement> MeasureMigrationPhasesWithRollbackAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var total = Stopwatch.StartNew();
        var lockTimer = Stopwatch.StartNew();
        await ExecuteAsync(connection, transaction, "DECLARE @lock_count bigint; SELECT TOP (1) @lock_count=1 FROM dbo.vault_sync_snapshots WITH (TABLOCKX,HOLDLOCK);");
        await ExecuteAsync(connection, transaction, "DECLARE @lock_count bigint; SELECT TOP (1) @lock_count=1 FROM dbo.vault_sync_snapshot_records WITH (TABLOCKX,HOLDLOCK);");
        lockTimer.Stop();
        var locks = await ReadLockInventoryAsync(connection, transaction);

        var identify = Stopwatch.StartNew();
        var orphanCount = Convert.ToInt64(await ScalarAsync(connection, transaction, @"
SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshot_records AS records
WHERE NOT EXISTS (SELECT 1 FROM dbo.vault_sync_snapshots AS snapshots WHERE snapshots.snapshot_id=records.snapshot_id);"));
        identify.Stop();

        var delete = Stopwatch.StartNew();
        var deleted = Convert.ToInt64(await ScalarAsync(connection, transaction, @"
DELETE records FROM dbo.vault_sync_snapshot_records AS records
WHERE NOT EXISTS (SELECT 1 FROM dbo.vault_sync_snapshots AS snapshots WHERE snapshots.snapshot_id=records.snapshot_id);
SELECT ROWCOUNT_BIG();"));
        delete.Stop();
        Assert.Equal(orphanCount, deleted);

        var foreignKey = Stopwatch.StartNew();
        await ExecuteAsync(connection, transaction, $@"
ALTER TABLE dbo.vault_sync_snapshot_records WITH CHECK ADD CONSTRAINT {ForeignKeyName}
    FOREIGN KEY(snapshot_id) REFERENCES dbo.vault_sync_snapshots(snapshot_id) ON DELETE CASCADE;
ALTER TABLE dbo.vault_sync_snapshot_records WITH CHECK CHECK CONSTRAINT {ForeignKeyName};");
        foreignKey.Stop();
        await transaction.RollbackAsync();
        total.Stop();

        var afterRollback = await ReadCountsAsync();
        Assert.Equal(orphanCount, afterRollback.Orphans);
        Assert.False(afterRollback.TrustedCascade);
        return new PhaseMeasurement(lockTimer.Elapsed.TotalMilliseconds, identify.Elapsed.TotalMilliseconds,
            delete.Elapsed.TotalMilliseconds, foreignKey.Elapsed.TotalMilliseconds, total.Elapsed.TotalMilliseconds, locks);
    }

    private async Task<(long Snapshots, long Records, long Orphans, bool TrustedCascade)> ReadCountsAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT
    (SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshots),
    (SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshot_records),
    (SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshot_records AS r WHERE NOT EXISTS
        (SELECT 1 FROM dbo.vault_sync_snapshots AS s WHERE s.snapshot_id=r.snapshot_id)),
    (SELECT COUNT_BIG(*) FROM sys.foreign_keys WHERE name=@name AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=1);";
        command.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = ForeignKeyName;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3) == 1);
    }

    private async Task<string> ReadLockInventoryAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"
SELECT resource_type, request_mode, request_status, COUNT_BIG(*)
FROM sys.dm_tran_locks WHERE request_session_id=@@SPID
GROUP BY resource_type, request_mode, request_status ORDER BY resource_type, request_mode, request_status;";
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add($"{reader.GetString(0)}:{reader.GetString(1)}:{reader.GetString(2)}={reader.GetInt64(3)}");
        return string.Join(',', rows);
    }

    private async Task<LockProbe> MeasureLockAcquisitionAsync(bool countRows)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var messages = new List<string>();
        connection.InfoMessage += (_, args) => messages.AddRange(args.Errors.Cast<SqlError>().Select(error => error.Message));
        await ExecuteAsync(connection, transaction, "SET STATISTICS IO ON; SET STATISTICS TIME ON;");

        var timer = Stopwatch.StartNew();
        var lockSql = countRows
            ? "DECLARE @lock_count bigint; SELECT @lock_count=COUNT_BIG(*) FROM dbo.{0} WITH (TABLOCKX,HOLDLOCK);"
            : "DECLARE @lock_count bigint; SELECT TOP (1) @lock_count=1 FROM dbo.{0} WITH (TABLOCKX,HOLDLOCK);";
        await ExecuteAsync(connection, transaction, string.Format(System.Globalization.CultureInfo.InvariantCulture, lockSql, "vault_sync_snapshots"));
        await ExecuteAsync(connection, transaction, string.Format(System.Globalization.CultureInfo.InvariantCulture, lockSql, "vault_sync_snapshot_records"));
        timer.Stop();
        var locks = await ReadObjectLocksAsync(connection, transaction);
        await transaction.RollbackAsync();
        var logicalReads = messages.Sum(message =>
        {
            var match = Regex.Match(message, "logical reads (\\d+)", RegexOptions.CultureInvariant);
            return match.Success ? long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0L;
        });
        return new LockProbe(timer.Elapsed.TotalMilliseconds, logicalReads, locks);
    }

    private static async Task<string> ReadObjectLocksAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"
SELECT OBJECT_NAME(resource_associated_entity_id), request_mode, request_status, COUNT_BIG(*)
FROM sys.dm_tran_locks
WHERE request_session_id=@@SPID AND resource_type=N'OBJECT'
GROUP BY OBJECT_NAME(resource_associated_entity_id), request_mode, request_status
ORDER BY OBJECT_NAME(resource_associated_entity_id), request_mode, request_status;";
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add($"{reader.GetString(0) ?? "?"}:{reader.GetString(1)}:{reader.GetString(2)}={reader.GetInt64(3)}");
        return string.Join(',', rows);
    }

    private async Task BulkCopyAsync(SqlConnection connection, DataTable rows, string destination)
    {
        using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.TableLock, null)
        {
            DestinationTableName = destination,
            BatchSize = 10_000,
            EnableStreaming = true
        };
        foreach (DataColumn column in rows.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        await bulk.WriteToServerAsync(rows);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await ExecuteAsync(connection, null, sql);
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 180;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, SqlTransaction transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 180;
        return await command.ExecuteScalarAsync();
    }

    private static Guid SyntheticGuid(int id, byte marker)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(id).CopyTo(bytes, 0);
        bytes[15] = marker;
        return new Guid(bytes);
    }

    private static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);

    private sealed record PhaseMeasurement(double LockMs, double IdentifyMs, double DeleteMs,
        double ForeignKeyMs, double TransactionMs, string Locks);
    private sealed record LockProbe(double Milliseconds, long LogicalReads, string Locks);
}
