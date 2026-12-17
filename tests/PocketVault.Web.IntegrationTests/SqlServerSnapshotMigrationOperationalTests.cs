// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;
using Xunit.Abstractions;

namespace PocketVault.Web.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerSnapshotMigrationOperationalCollection
{
    public const string Name = "SQL snapshot migration operations";
}

[Collection(SqlServerSnapshotMigrationOperationalCollection.Name)]
public sealed class SqlServerSnapshotMigrationOperationalTests : IAsyncLifetime
{
    private const string MigrationId = "20261025_snapshot_record_cascade";
    private const string ForeignKeyName = "FK_vault_sync_snapshot_records_snapshots";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly ITestOutputHelper _output;
    private SqlServerAuthSchemaMigrator Migrator => new(new SqlServerConnectionProvider(_fixture.ConnectionString));

    public SqlServerSnapshotMigrationOperationalTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await Migrator.MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Migration_blocks_snapshot_reads_and_writes_until_cleanup_and_fk_validation_finish()
    {
        await ResetToLegacySchemaAsync();
        var snapshotId = Guid.NewGuid();
        var vaultId = Guid.NewGuid();
        await SeedAsync(snapshotId, vaultId, includeOrphan: true);
        await CreateDeleteGateAsync();

        var migrationTimer = Stopwatch.StartNew();
        var migration = Task.Run(() => Migrator.MigrateAsync());
        try
        {
            var migrationPaused = await WaitForSqlAsync(@"
SELECT COUNT_BIG(*) FROM sys.dm_exec_requests
WHERE database_id=DB_ID() AND wait_type=N'WAITFOR';", expected: 1, TimeSpan.FromSeconds(30));
            Assert.True(migrationPaused, "Migration did not reach the controlled DELETE trigger gate.");

        var readStarted = NewSignal();
        var insertStarted = NewSignal();
        var createStarted = NewSignal();
        var read = StartWorkAsync(readStarted, () => CountSnapshotAsync(snapshotId));
        var insert = StartWorkAsync(insertStarted, () => InsertRecordAsync(snapshotId, Guid.NewGuid()));
        var create = StartWorkAsync(createStarted, () => new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString)
            .CreateSnapshotAsync(vaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None));
        await Task.WhenAll(readStarted.Task, insertStarted.Task, createStarted.Task).WaitAsync(TimeSpan.FromSeconds(10));

        var blockedTimer = Stopwatch.StartNew();
        var operationsBlocked = await WaitForSqlAsync(@"
SELECT COUNT_BIG(*) FROM sys.dm_exec_requests
WHERE database_id=DB_ID() AND wait_type LIKE N'LCK_M_%' AND blocking_session_id<>0;", expected: 3, TimeSpan.FromSeconds(30));
        Assert.True(operationsBlocked, "Read, insert and snapshot creation were not all observed waiting on migration locks.");

            await ReleaseDeleteGateAsync();
            await migration.WaitAsync(TimeSpan.FromSeconds(60));
            migrationTimer.Stop();
            _ = await read.WaitAsync(TimeSpan.FromSeconds(30));
            await insert.WaitAsync(TimeSpan.FromSeconds(30));
            _ = await create.WaitAsync(TimeSpan.FromSeconds(30));
            blockedTimer.Stop();

            Assert.Equal(0L, await CountOrphansAsync());
            Assert.True(await HasTrustedCascadeAsync());
            _output.WriteLine("LOCKTEST migrationToCompletionMs={0:F1} observedReadWriteBlockMs={1:F1} blockedRequestsObserved=3; localdb synthetic disposable DB",
                migrationTimer.Elapsed.TotalMilliseconds, blockedTimer.Elapsed.TotalMilliseconds);
        }
        finally
        {
            await ReleaseDeleteGateAsync();
            try { await migration.WaitAsync(TimeSpan.FromSeconds(60)); }
            catch (Exception) { /* Preserve the original assertion or migration failure. */ }
        }
    }

    [Fact]
    public async Task Migration_lock_timeout_is_fail_fast_and_retry_is_idempotent()
    {
        await using var blocker = await SqlServerTestConnection.OpenAsync(_fixture);
        Assert.True(await SqlServerAuthSchemaMigrator.TryAcquireLockAsync(blocker, exclusive: true,
            timeoutMs: 0, CancellationToken.None));
        var timer = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator.MigrateAsync());
        timer.Stop();
        Assert.Equal("A SQL Server schema migration is already in progress.", error.Message);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));
        Assert.True(await SqlServerAuthSchemaMigrator.ReleaseLockAsync(blocker));

        await Migrator.MigrateAsync();
        Assert.True(await HasTrustedCascadeAsync());
        Assert.Equal(1L, await CountMigrationMarkerAsync());
        _output.WriteLine("LOCKTEST migrationAppLockTimeoutMs={0:F1} retry=success", timer.Elapsed.TotalMilliseconds);
    }

    [Fact]
    public async Task Reversed_synthetic_lock_order_resolves_deadlock_and_writer_retry_succeeds()
    {
        await ResetToLegacySchemaAsync();
        var snapshotId = Guid.NewGuid();
        var vaultId = Guid.NewGuid();
        await SeedAsync(snapshotId, vaultId, includeOrphan: false);

        await using var blocker = await SqlServerTestConnection.OpenAsync(_fixture);
        var blockerSession = await SessionIdAsync(blocker);
        await ExecuteAsync(blocker, null, "SET DEADLOCK_PRIORITY LOW;");
        await using var blockerTransaction = (SqlTransaction)await blocker.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await ExecuteAsync(blocker, blockerTransaction,
            "SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshot_records WITH (TABLOCKX,HOLDLOCK);");

        var migration = Task.Run(() => Migrator.MigrateAsync());
        Assert.True(await WaitForSqlAsync(@"
SELECT COUNT_BIG(*) FROM sys.dm_exec_requests
WHERE database_id=DB_ID() AND blocking_session_id=@blocker AND wait_type LIKE N'LCK_M_%';",
            expected: 1, TimeSpan.FromSeconds(30), blockerSession));

        var deadlockTimer = Stopwatch.StartNew();
        var deadlock = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(blocker, blockerTransaction,
            "SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshots WITH (TABLOCKX,HOLDLOCK);"));
        deadlockTimer.Stop();
        Assert.Equal(1205, deadlock.Number);
        await migration.WaitAsync(TimeSpan.FromSeconds(60));

        await InsertRecordAsync(snapshotId, Guid.NewGuid());
        Assert.True(await HasTrustedCascadeAsync());
        Assert.Equal(0L, await CountOrphansAsync());
        Assert.Equal(1L, await CountMigrationMarkerAsync());
        _output.WriteLine("LOCKTEST reversedLockOrderDeadlockVictim=fixtureSession deadlockResolutionMs={0:F1} migrationRetry=not-needed writerRetry=success",
            deadlockTimer.Elapsed.TotalMilliseconds);
    }

    private async Task ResetToLegacySchemaAsync() => await ExecuteAsync($@"
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name=N'{ForeignKeyName}' AND parent_object_id=OBJECT_ID(N'dbo.vault_sync_snapshot_records'))
    ALTER TABLE dbo.vault_sync_snapshot_records DROP CONSTRAINT {ForeignKeyName};
DELETE FROM dbo.web_schema_migrations WHERE migration_id=N'{MigrationId}';");

    private async Task SeedAsync(Guid snapshotId, Guid vaultId, bool includeOrphan)
    {
        await ExecuteAsync(@"
INSERT INTO dbo.vault_sync_snapshots(snapshot_id,vault_id,store_version,expires_utc)
VALUES(@snapshot,@vault,1,DATEADD(hour,1,SYSDATETIMEOFFSET()));
INSERT INTO dbo.vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope)
VALUES(@snapshot,1,@record,1,0xA55A);", command =>
        {
            command.Parameters.Add("@snapshot", SqlDbType.UniqueIdentifier).Value = snapshotId;
            command.Parameters.Add("@vault", SqlDbType.UniqueIdentifier).Value = vaultId;
            command.Parameters.Add("@record", SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
        });
        if (includeOrphan) await InsertRecordAsync(Guid.NewGuid(), Guid.NewGuid());
    }

    private async Task CreateDeleteGateAsync()
    {
        await ExecuteAsync(@"
CREATE TABLE dbo.snapshot_migration_test_gate(released bit NOT NULL);
INSERT INTO dbo.snapshot_migration_test_gate(released) VALUES(0);
EXEC(N'CREATE TRIGGER dbo.trg_snapshot_migration_test_gate ON dbo.vault_sync_snapshot_records AFTER DELETE AS
BEGIN
    SET NOCOUNT ON;
    WHILE NOT EXISTS(SELECT 1 FROM dbo.snapshot_migration_test_gate WHERE released=1)
        WAITFOR DELAY ''00:00:00.025'';
END');");
    }

    private Task ReleaseDeleteGateAsync() => ExecuteAsync("UPDATE dbo.snapshot_migration_test_gate SET released=1;");

    private async Task<bool> WaitForSqlAsync(string sql, long expected, TimeSpan timeout, int? blockerSession = null)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < timeout)
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (blockerSession is not null) command.Parameters.Add("@blocker", SqlDbType.Int).Value = blockerSession.Value;
            if (Convert.ToInt64(await command.ExecuteScalarAsync()) >= expected) return true;
            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }
        return false;
    }

    private async Task<int> SessionIdAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT @@SPID;";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<long> CountSnapshotAsync(Guid snapshotId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshots WHERE snapshot_id=@id;";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = snapshotId;
        command.CommandTimeout = 60;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private Task InsertRecordAsync(Guid snapshotId, Guid recordId) => ExecuteAsync(@"
INSERT INTO dbo.vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope)
VALUES(@snapshot,1,@record,1,0xA55A);", command =>
    {
        command.Parameters.Add("@snapshot", SqlDbType.UniqueIdentifier).Value = snapshotId;
        command.Parameters.Add("@record", SqlDbType.UniqueIdentifier).Value = recordId;
    });

    private async Task<long> CountOrphansAsync() => await ScalarAsync(@"
SELECT COUNT_BIG(*) FROM dbo.vault_sync_snapshot_records r
WHERE NOT EXISTS(SELECT 1 FROM dbo.vault_sync_snapshots s WHERE s.snapshot_id=r.snapshot_id);");

    private async Task<bool> HasTrustedCascadeAsync() => await ScalarAsync(@$"
SELECT COUNT_BIG(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.vault_sync_snapshot_records')
AND referenced_object_id=OBJECT_ID(N'dbo.vault_sync_snapshots') AND name=N'{ForeignKeyName}'
AND delete_referential_action=1 AND is_disabled=0 AND is_not_trusted=0;") == 1;

    private async Task<long> CountMigrationMarkerAsync() => await ScalarAsync(
        "SELECT COUNT_BIG(*) FROM dbo.web_schema_migrations WHERE migration_id=@id;", command =>
            command.Parameters.Add("@id", SqlDbType.NVarChar, 200).Value = MigrationId);

    private async Task<long> ScalarAsync(string sql, Action<SqlCommand>? configure = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        configure?.Invoke(command);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task ExecuteAsync(string sql, Action<SqlCommand>? configure = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await ExecuteAsync(connection, null, sql, configure);
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction? transaction, string sql,
        Action<SqlCommand>? configure = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 60;
        configure?.Invoke(command);
        await command.ExecuteNonQueryAsync();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Task StartWorkAsync(TaskCompletionSource started, Func<Task> work) => Task.Run(async () =>
    {
        started.TrySetResult();
        await work();
    });

    private static Task<T> StartWorkAsync<T>(TaskCompletionSource started, Func<Task<T>> work) => Task.Run(async () =>
    {
        started.TrySetResult();
        return await work();
    });
}
