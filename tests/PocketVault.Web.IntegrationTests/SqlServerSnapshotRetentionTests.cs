// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Threading;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerSnapshotRetentionTests : IAsyncLifetime
{
    private const string MigrationId = "20261025_snapshot_record_cascade";
    private const string SnapshotForeignKey = "FK_vault_sync_snapshot_records_snapshots";
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerAuthSchemaMigrator Migrator => new(new SqlServerConnectionProvider(_fixture.ConnectionString));
    private SqlServerEncryptedVaultRecordStore Store => new(_fixture.ConnectionString);

    public Task InitializeAsync() => _fixture.InitializeAsync();

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Expired_snapshot_cleanup_removes_its_records()
    {
        await Migrator.MigrateAsync();
        var (snapshotId, vaultId, recordId) = await SeedSnapshotAsync(DateTimeOffset.UtcNow.AddMinutes(-1));

        _ = await Store.CreateSnapshotAsync(vaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);

        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE snapshot_id=@id;", snapshotId));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id AND record_id=@record;", snapshotId, recordId));
        Assert.Equal(0, await CountOrphansAsync());
    }

    [Fact]
    public async Task Snapshot_migration_removes_only_orphans_and_enforces_cascade()
    {
        await Migrator.MigrateAsync();
        await RemoveSnapshotIntegrityMigrationAsync();
        var valid = await SeedSnapshotAsync(DateTimeOffset.UtcNow.AddMinutes(5));
        var orphanId = Guid.NewGuid();
        var orphanRecord = Guid.NewGuid();
        await InsertSnapshotRecordAsync(orphanId, orphanRecord);
        await Migrator.MigrateAsync();

        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", orphanId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id AND record_id=@record;", valid.SnapshotId, valid.RecordId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM web_schema_migrations WHERE migration_id=@migration;"));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM sys.foreign_keys WHERE name=@name AND parent_object_id=OBJECT_ID(N'dbo.vault_sync_snapshot_records') AND referenced_object_id=OBJECT_ID(N'dbo.vault_sync_snapshots') AND delete_referential_action=1 AND is_disabled=0 AND is_not_trusted=0;"));
        Assert.Equal(1, await CountAsync(@"SELECT COUNT_BIG(*) FROM sys.indexes i
JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal=1
JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE i.object_id=OBJECT_ID(N'vault_sync_snapshot_records') AND i.name=N'ix_vault_sync_snapshot_records' AND c.name=N'snapshot_id';"));

        await Assert.ThrowsAsync<SqlException>(() => InsertSnapshotRecordAsync(Guid.NewGuid(), Guid.NewGuid()));
        await ExecuteAsync("DELETE FROM vault_sync_snapshots WHERE snapshot_id=@id;", command => command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = valid.SnapshotId);
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", valid.SnapshotId));
    }

    [Fact]
    public async Task Failed_snapshot_migration_rolls_back_orphan_cleanup_and_can_retry()
    {
        await Migrator.MigrateAsync();
        await RemoveSnapshotIntegrityMigrationAsync();
        var orphanId = Guid.NewGuid();
        await InsertSnapshotRecordAsync(orphanId, Guid.NewGuid());
        await ExecuteAsync(@"
CREATE TRIGGER trg_test_fail_snapshot_record_delete ON vault_sync_snapshot_records
AFTER DELETE AS
BEGIN
    THROW 51000, 'Synthetic migration failure.', 1;
END;");

        await Assert.ThrowsAsync<SqlException>(() => Migrator.MigrateAsync());
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", orphanId));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM web_schema_migrations WHERE migration_id=@migration;"));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM sys.foreign_keys WHERE name=@name AND parent_object_id=OBJECT_ID(N'dbo.vault_sync_snapshot_records');"));

        await ExecuteAsync("DROP TRIGGER trg_test_fail_snapshot_record_delete;");
        await Migrator.MigrateAsync();
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", orphanId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM web_schema_migrations WHERE migration_id=@migration;"));
    }

    [Fact]
    public async Task Snapshot_migration_rejects_a_trusted_cascade_with_wrong_column_mapping()
    {
        await Migrator.MigrateAsync();
        await RemoveSnapshotIntegrityMigrationAsync();
        var snapshotId = Guid.NewGuid();
        await ExecuteAsync(@"
INSERT INTO vault_sync_snapshots(snapshot_id,vault_id,store_version,expires_utc) VALUES(@snapshot,@vault,1,DATEADD(hour,1,SYSDATETIMEOFFSET()));
INSERT INTO vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope) VALUES(@snapshot,1,@snapshot,1,0x01);
ALTER TABLE vault_sync_snapshot_records ADD CONSTRAINT FK_vault_sync_snapshot_records_snapshots
    FOREIGN KEY(record_id) REFERENCES vault_sync_snapshots(snapshot_id) ON DELETE CASCADE;", command =>
        {
            command.Parameters.Add("@snapshot", SqlDbType.UniqueIdentifier).Value = snapshotId;
            command.Parameters.Add("@vault", SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
        });

        var error = await Assert.ThrowsAsync<SqlException>(() => Migrator.MigrateAsync());
        Assert.Equal(51001, error.Number);

        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM web_schema_migrations WHERE migration_id=@migration;"));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM sys.foreign_keys WHERE name=@name AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=1;"));
    }

    [Fact]
    public async Task Cleanup_preserves_active_snapshots_and_repeated_expiration_is_idempotent()
    {
        await Migrator.MigrateAsync();
        var expired = await SeedSnapshotAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        var active = await SeedSnapshotAsync(DateTimeOffset.UtcNow.AddMinutes(5));

        _ = await Store.CreateSnapshotAsync(expired.VaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
        _ = await Store.CreateSnapshotAsync(expired.VaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);

        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE snapshot_id=@id;", expired.SnapshotId));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", expired.SnapshotId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE snapshot_id=@id;", active.SnapshotId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id AND record_id=@record;", active.SnapshotId, active.RecordId));
        Assert.Equal(0, await CountOrphansAsync());
    }

    [Fact]
    public async Task Concurrent_snapshot_creation_during_expiration_cleanup_leaves_no_orphans()
    {
        await Migrator.MigrateAsync();
        var expired = await SeedSnapshotAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        const int creators = 8;
        using var barrier = new Barrier(creators + 1);
        var tasks = Enumerable.Range(0, creators).Select(_ => Task.Run(async () =>
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Snapshot test barrier did not release.");
            return await Store.CreateSnapshotAsync(expired.VaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
        })).ToArray();

        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Snapshot test barrier did not release.");
        var created = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(creators, created.Length);
        Assert.Equal(creators, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE vault_id=@vault AND expires_utc>SYSDATETIMEOFFSET();", expired.VaultId));
        Assert.Equal(0, await CountOrphansAsync());
    }

    [Fact]
    public async Task Snapshot_creation_rolls_back_header_and_records_when_copy_fails_then_retry_succeeds()
    {
        await Migrator.MigrateAsync();
        var vaultId = Guid.NewGuid();
        await ExecuteAsync(@"
INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc)
VALUES(@vault,1,@record,1,0x01,0,SYSDATETIMEOFFSET());
UPDATE cloud_storage_usage SET used_bytes=used_bytes+1 WHERE singleton=1;", command =>
        {
            command.Parameters.Add("@vault", SqlDbType.UniqueIdentifier).Value = vaultId;
            command.Parameters.Add("@record", SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
        });
        await ExecuteAsync(@"
CREATE TRIGGER trg_test_fail_snapshot_copy ON vault_sync_snapshot_records
AFTER INSERT AS
BEGIN
    THROW 51001, 'Synthetic snapshot copy failure.', 1;
END;");

        await Assert.ThrowsAsync<SqlException>(() => Store.CreateSnapshotAsync(vaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE vault_id=@vault;", vaultId));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records;"));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 1);

        await ExecuteAsync("DROP TRIGGER trg_test_fail_snapshot_copy;");
        _ = await Store.CreateSnapshotAsync(vaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE vault_id=@vault;", vaultId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records;"));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 1);
        Assert.Equal(0, await CountOrphansAsync());
    }

    [Fact]
    public async Task Failed_expiration_delete_keeps_parent_and_records_and_retry_cascades()
    {
        await Migrator.MigrateAsync();
        var expired = await SeedSnapshotAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        await ExecuteAsync(@"
CREATE TRIGGER trg_test_fail_snapshot_parent_delete ON vault_sync_snapshots
AFTER DELETE AS
BEGIN
    THROW 51002, 'Synthetic expiration failure.', 1;
END;");

        await Assert.ThrowsAsync<SqlException>(() => Store.CreateSnapshotAsync(expired.VaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE snapshot_id=@id;", expired.SnapshotId));
        Assert.Equal(1, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", expired.SnapshotId));
        Assert.Equal(0, await CountOrphansAsync());

        await ExecuteAsync("DROP TRIGGER trg_test_fail_snapshot_parent_delete;");
        _ = await Store.CreateSnapshotAsync(expired.VaultId, DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshots WHERE snapshot_id=@id;", expired.SnapshotId));
        Assert.Equal(0, await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records WHERE snapshot_id=@id;", expired.SnapshotId));
        Assert.Equal(0, await CountOrphansAsync());
    }

    private async Task<(Guid SnapshotId, Guid VaultId, Guid RecordId)> SeedSnapshotAsync(DateTimeOffset expiresUtc)
    {
        var snapshotId = Guid.NewGuid();
        var vaultId = Guid.NewGuid();
        var recordId = Guid.NewGuid();
        await ExecuteAsync(@"
INSERT INTO vault_sync_snapshots(snapshot_id,vault_id,store_version,expires_utc) VALUES(@snapshot,@vault,1,@expires);
INSERT INTO vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope) VALUES(@snapshot,1,@record,1,0x01);", command =>
        {
            command.Parameters.Add("@snapshot", SqlDbType.UniqueIdentifier).Value = snapshotId;
            command.Parameters.Add("@vault", SqlDbType.UniqueIdentifier).Value = vaultId;
            command.Parameters.Add("@expires", SqlDbType.DateTimeOffset).Value = expiresUtc;
            command.Parameters.Add("@record", SqlDbType.UniqueIdentifier).Value = recordId;
        });
        return (snapshotId, vaultId, recordId);
    }

    private Task InsertSnapshotRecordAsync(Guid snapshotId, Guid recordId) => ExecuteAsync(@"
INSERT INTO vault_sync_snapshot_records(snapshot_id,record_type,record_id,revision,envelope)
VALUES(@snapshot,1,@record,1,0x01);", command =>
    {
        command.Parameters.Add("@snapshot", SqlDbType.UniqueIdentifier).Value = snapshotId;
        command.Parameters.Add("@record", SqlDbType.UniqueIdentifier).Value = recordId;
    });

    private Task RemoveSnapshotIntegrityMigrationAsync() => ExecuteAsync(@"
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name=@constraint AND parent_object_id=OBJECT_ID(N'dbo.vault_sync_snapshot_records'))
    ALTER TABLE dbo.vault_sync_snapshot_records DROP CONSTRAINT FK_vault_sync_snapshot_records_snapshots;
DELETE FROM web_schema_migrations WHERE migration_id=@migration;", command =>
    {
        command.Parameters.Add("@constraint", SqlDbType.NVarChar, 128).Value = SnapshotForeignKey;
        command.Parameters.Add("@migration", SqlDbType.NVarChar, 200).Value = MigrationId;
    });

    private async Task<int> CountAsync(string sql, params Guid[] ids)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var guidIndex = 0;
        foreach (var parameter in new[] { "@id", "@record", "@vault", "@snapshot" })
        {
            if (!sql.Contains(parameter, StringComparison.Ordinal)) continue;
            if (guidIndex >= ids.Length) throw new InvalidOperationException("Missing synthetic SQL test parameter.");
            command.Parameters.Add(parameter, SqlDbType.UniqueIdentifier).Value = ids[guidIndex++];
        }
        if (sql.Contains("@migration", StringComparison.Ordinal)) command.Parameters.Add("@migration", SqlDbType.NVarChar, 200).Value = MigrationId;
        if (sql.Contains("@name", StringComparison.Ordinal)) command.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = SnapshotForeignKey;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<int> CountOrphansAsync() =>
        await CountAsync("SELECT COUNT_BIG(*) FROM vault_sync_snapshot_records r WHERE NOT EXISTS (SELECT 1 FROM vault_sync_snapshots s WHERE s.snapshot_id=r.snapshot_id);");

    private async Task ExecuteAsync(string sql, Action<SqlCommand>? configure = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        configure?.Invoke(command);
        await command.ExecuteNonQueryAsync();
    }
}
