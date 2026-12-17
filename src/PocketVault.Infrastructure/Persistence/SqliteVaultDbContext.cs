// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;

namespace PocketVault.Infrastructure.Persistence;

public sealed class SqliteVaultDbContext(DbContextOptions<SqliteVaultDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        SqliteVaultSchemaModel.ConfigureAll(modelBuilder);
        modelBuilder.Entity<SqliteVaultEntryRow>().Property<long>("rowid").HasColumnName("rowid").ValueGeneratedOnAdd();
    }
}

internal sealed class SqliteVaultSchemaDbContext<TEntity>(DbContextOptions<SqliteVaultSchemaDbContext<TEntity>> options)
    : DbContext(options) where TEntity : class
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => SqliteVaultSchemaModel.ConfigureEntity<TEntity>(modelBuilder);
}

internal static class SqliteVaultSchemaModel
{
    private static readonly Dictionary<Type, string> TableNames = new()
    {
        [typeof(SqliteVaultHeaderRow)] = "vault_header",
        [typeof(SqliteVaultEntryRow)] = "entries",
        [typeof(SqliteVaultNoteRow)] = "notes",
        [typeof(SqliteVaultDocumentRow)] = "documents",
        [typeof(SqliteVaultSecurityRow)] = "vault_security",
        [typeof(SqliteVaultRecoveryKitRow)] = "vault_recovery_kit",
        [typeof(SqliteVaultMigrationRow)] = "migrations",
        [typeof(SqliteSyncCursorRow)] = "sync_cursor",
        [typeof(SqliteSyncTombstoneRow)] = "sync_tombstones",
        [typeof(SqliteSyncOutboxRow)] = "sync_outbox"
    };

    // Evita construir um modelo EF só para saber o nome da tabela quando ela já existe; um teste
    // confirma que coincide com o mapeamento.
    internal static string TableName<TEntity>() where TEntity : class
        => TableNames.TryGetValue(typeof(TEntity), out var name)
            ? name
            : throw new ArgumentException($"Unsupported SQLite schema entity: {typeof(TEntity).Name}.");

    internal static void ConfigureAll(ModelBuilder modelBuilder)
    {
        ConfigureHeader(modelBuilder.Entity<SqliteVaultHeaderRow>());
        ConfigureEncryptedRecord(modelBuilder.Entity<SqliteVaultEntryRow>(), "entries", "entry_id");
        ConfigureEncryptedRecord(modelBuilder.Entity<SqliteVaultNoteRow>(), "notes", "note_id");
        ConfigureEncryptedRecord(modelBuilder.Entity<SqliteVaultDocumentRow>(), "documents", "document_id");
        ConfigureSecurity(modelBuilder.Entity<SqliteVaultSecurityRow>());
        ConfigureRecoveryKit(modelBuilder.Entity<SqliteVaultRecoveryKitRow>());
        ConfigureMigrations(modelBuilder.Entity<SqliteVaultMigrationRow>());
        ConfigureSyncCursor(modelBuilder.Entity<SqliteSyncCursorRow>());
        ConfigureSyncTombstone(modelBuilder.Entity<SqliteSyncTombstoneRow>());
        ConfigureSyncOutbox(modelBuilder.Entity<SqliteSyncOutboxRow>());
    }

    internal static void ConfigureEntity<TEntity>(ModelBuilder modelBuilder) where TEntity : class
    {
        var entityType = typeof(TEntity);
        if (entityType == typeof(SqliteVaultHeaderRow)) ConfigureHeader(modelBuilder.Entity<SqliteVaultHeaderRow>());
        else if (entityType == typeof(SqliteVaultEntryRow)) ConfigureEncryptedRecord(modelBuilder.Entity<SqliteVaultEntryRow>(), "entries", "entry_id");
        else if (entityType == typeof(SqliteVaultNoteRow)) ConfigureEncryptedRecord(modelBuilder.Entity<SqliteVaultNoteRow>(), "notes", "note_id");
        else if (entityType == typeof(SqliteVaultDocumentRow)) ConfigureEncryptedRecord(modelBuilder.Entity<SqliteVaultDocumentRow>(), "documents", "document_id");
        else if (entityType == typeof(SqliteVaultSecurityRow)) ConfigureSecurity(modelBuilder.Entity<SqliteVaultSecurityRow>());
        else if (entityType == typeof(SqliteVaultRecoveryKitRow)) ConfigureRecoveryKit(modelBuilder.Entity<SqliteVaultRecoveryKitRow>());
        else if (entityType == typeof(SqliteVaultMigrationRow)) ConfigureMigrations(modelBuilder.Entity<SqliteVaultMigrationRow>());
        else if (entityType == typeof(SqliteSyncCursorRow)) ConfigureSyncCursor(modelBuilder.Entity<SqliteSyncCursorRow>());
        else if (entityType == typeof(SqliteSyncTombstoneRow)) ConfigureSyncTombstone(modelBuilder.Entity<SqliteSyncTombstoneRow>());
        else if (entityType == typeof(SqliteSyncOutboxRow)) ConfigureSyncOutbox(modelBuilder.Entity<SqliteSyncOutboxRow>());
        else throw new ArgumentException($"Unsupported SQLite schema entity: {entityType.Name}.", nameof(TEntity));
    }

    private static void ConfigureHeader(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteVaultHeaderRow> entity)
    {
        entity.ToTable("vault_header", table =>
        {
            table.HasCheckConstraint("CK_vault_header_singleton", "singleton = 1");
            table.HasCheckConstraint("CK_vault_header_vault_id_length", "length(vault_id) = 16");
            table.HasCheckConstraint("CK_vault_header_salt_length", "length(salt) = 16");
            table.HasCheckConstraint("CK_vault_header_vault_key_id_length", "length(vault_key_id) = 16");
        });
        entity.HasKey(row => row.Singleton);
        entity.Property(row => row.Singleton).HasColumnName("singleton").HasColumnType("INTEGER").ValueGeneratedNever();
        entity.Property(row => row.FormatVersion).HasColumnName("format_version").HasColumnType("INTEGER");
        entity.Property(row => row.SchemaVersion).HasColumnName("schema_version").HasColumnType("INTEGER");
        entity.Property(row => row.VaultId).HasColumnName("vault_id").HasColumnType("BLOB");
        entity.Property(row => row.KdfAlgorithm).HasColumnName("kdf_algorithm").HasColumnType("INTEGER");
        entity.Property(row => row.KdfMemoryKiB).HasColumnName("kdf_memory_kib").HasColumnType("INTEGER");
        entity.Property(row => row.KdfIterations).HasColumnName("kdf_iterations").HasColumnType("INTEGER");
        entity.Property(row => row.KdfParallelism).HasColumnName("kdf_parallelism").HasColumnType("INTEGER");
        entity.Property(row => row.Salt).HasColumnName("salt").HasColumnType("BLOB");
        entity.Property(row => row.VaultKeyId).HasColumnName("vault_key_id").HasColumnType("BLOB");
        entity.Property(row => row.WrappedVaultKey).HasColumnName("wrapped_vault_key").HasColumnType("BLOB");
    }

    private static void ConfigureEncryptedRecord<TEntity>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TEntity> entity,
        string table, string idColumn) where TEntity : SqliteEncryptedRecordRow
    {
        entity.ToTable(table, definition =>
        {
            definition.HasCheckConstraint($"CK_{table}_id_length", $"length({idColumn}) = 16");
            definition.HasCheckConstraint($"CK_{table}_revision_positive", "revision > 0");
        });
        entity.HasKey(row => row.Id);
        entity.Property(row => row.Id).HasColumnName(idColumn).HasColumnType("BLOB");
        entity.Property(row => row.Revision).HasColumnName("revision").HasColumnType("INTEGER");
        entity.Property(row => row.Envelope).HasColumnName("envelope").HasColumnType("BLOB");
    }

    private static void ConfigureSecurity(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteVaultSecurityRow> entity)
    {
        entity.ToTable("vault_security", table =>
        {
            table.HasCheckConstraint("CK_vault_security_singleton", "singleton = 1");
            table.HasCheckConstraint("CK_vault_security_vault_id_length", "length(vault_id) = 16");
            table.HasCheckConstraint("CK_vault_security_generation_positive", "generation > 0");
        });
        entity.HasKey(row => row.Singleton);
        entity.Property(row => row.Singleton).HasColumnName("singleton").HasColumnType("INTEGER").ValueGeneratedNever();
        entity.Property(row => row.VaultId).HasColumnName("vault_id").HasColumnType("BLOB");
        entity.Property(row => row.Generation).HasColumnName("generation").HasColumnType("INTEGER");
        entity.Property(row => row.Metadata).HasColumnName("metadata").HasColumnType("BLOB");
    }

    private static void ConfigureRecoveryKit(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteVaultRecoveryKitRow> entity)
    {
        entity.ToTable("vault_recovery_kit", table =>
        {
            table.HasCheckConstraint("CK_vault_recovery_kit_singleton", "singleton = 1");
            table.HasCheckConstraint("CK_vault_recovery_kit_vault_id_length", "length(vault_id) = 16");
            table.HasCheckConstraint("CK_vault_recovery_kit_recovery_id_length", "length(recovery_id) = 16");
            table.HasCheckConstraint("CK_vault_recovery_kit_generation_positive", "generation > 0");
            table.HasCheckConstraint("CK_vault_recovery_kit_descriptor_length", "length(descriptor) = 191");
        });
        entity.HasKey(row => row.Singleton);
        entity.Property(row => row.Singleton).HasColumnName("singleton").HasColumnType("INTEGER").ValueGeneratedNever();
        entity.Property(row => row.VaultId).HasColumnName("vault_id").HasColumnType("BLOB");
        entity.Property(row => row.RecoveryId).HasColumnName("recovery_id").HasColumnType("BLOB");
        entity.Property(row => row.Generation).HasColumnName("generation").HasColumnType("INTEGER");
        entity.Property(row => row.Descriptor).HasColumnName("descriptor").HasColumnType("BLOB");
    }

    private static void ConfigureMigrations(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteVaultMigrationRow> entity)
    {
        entity.ToTable("migrations");
        entity.HasKey(row => row.SchemaVersion);
        entity.Property(row => row.SchemaVersion).HasColumnName("schema_version").HasColumnType("INTEGER").ValueGeneratedNever();
        entity.Property(row => row.AppliedUtc).HasColumnName("applied_utc").HasColumnType("TEXT");
    }

    private static void ConfigureSyncCursor(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteSyncCursorRow> entity)
    {
        entity.ToTable("sync_cursor", table =>
        {
            table.HasCheckConstraint("CK_sync_cursor_singleton", "singleton = 1");
            table.HasCheckConstraint("CK_sync_cursor_store_version_nonnegative", "store_version >= 0");
        });
        entity.HasKey(row => row.Singleton);
        entity.Property(row => row.Singleton).HasColumnName("singleton").HasColumnType("INTEGER").ValueGeneratedNever();
        entity.Property(row => row.StoreVersion).HasColumnName("store_version").HasColumnType("INTEGER");
    }

    private static void ConfigureSyncTombstone(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteSyncTombstoneRow> entity)
    {
        entity.ToTable("sync_tombstones", table =>
        {
            table.HasCheckConstraint("CK_sync_tombstones_record_type", "record_type BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_sync_tombstones_record_id_length", "length(record_id) = 16");
            table.HasCheckConstraint("CK_sync_tombstones_revision_positive", "revision > 0");
        });
        entity.HasKey(row => new { row.RecordType, row.RecordId });
        entity.Property(row => row.RecordType).HasColumnName("record_type").HasColumnType("INTEGER");
        entity.Property(row => row.RecordId).HasColumnName("record_id").HasColumnType("BLOB");
        entity.Property(row => row.Revision).HasColumnName("revision").HasColumnType("INTEGER");
    }

    private static void ConfigureSyncOutbox(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<SqliteSyncOutboxRow> entity)
    {
        entity.ToTable("sync_outbox", table =>
        {
            table.HasCheckConstraint("CK_sync_outbox_operation_id_length", "length(operation_id) = 16");
            table.HasCheckConstraint("CK_sync_outbox_record_type", "record_type BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_sync_outbox_operation_kind", "operation_kind BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_sync_outbox_record_id_length", "length(record_id) = 16");
            table.HasCheckConstraint("CK_sync_outbox_expected_revision", "expected_revision IS NULL OR expected_revision > 0");
            table.HasCheckConstraint("CK_sync_outbox_revision_positive", "revision > 0");
            table.HasCheckConstraint("CK_sync_outbox_idempotency_key_length", "length(idempotency_key) = 16");
            table.HasCheckConstraint("CK_sync_outbox_state", "state BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_sync_outbox_envelope_by_operation", "(operation_kind = 3 AND envelope IS NULL) OR (operation_kind IN (1, 2) AND envelope IS NOT NULL)");
            table.HasCheckConstraint("CK_sync_outbox_expected_revision_by_operation", "(operation_kind = 1 AND expected_revision IS NULL) OR (operation_kind IN (2, 3) AND expected_revision IS NOT NULL)");
        });
        entity.HasKey(row => row.OperationId);
        entity.HasAlternateKey(row => row.IdempotencyKey);
        entity.Property(row => row.OperationId).HasColumnName("operation_id").HasColumnType("BLOB");
        entity.Property(row => row.RecordType).HasColumnName("record_type").HasColumnType("INTEGER");
        entity.Property(row => row.OperationKind).HasColumnName("operation_kind").HasColumnType("INTEGER");
        entity.Property(row => row.RecordId).HasColumnName("record_id").HasColumnType("BLOB");
        entity.Property(row => row.ExpectedRevision).HasColumnName("expected_revision").HasColumnType("INTEGER");
        entity.Property(row => row.Revision).HasColumnName("revision").HasColumnType("INTEGER");
        entity.Property(row => row.Envelope).HasColumnName("envelope").HasColumnType("BLOB");
        entity.Property(row => row.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("BLOB");
        entity.Property(row => row.CreatedUtc).HasColumnName("created_utc").HasColumnType("TEXT");
        entity.Property(row => row.State).HasColumnName("state").HasColumnType("INTEGER");
    }
}

internal sealed class SqliteVaultHeaderRow
{
    public int Singleton { get; set; }
    public int FormatVersion { get; set; }
    public long SchemaVersion { get; set; }
    public byte[] VaultId { get; set; } = [];
    public byte KdfAlgorithm { get; set; }
    public int KdfMemoryKiB { get; set; }
    public int KdfIterations { get; set; }
    public int KdfParallelism { get; set; }
    public byte[] Salt { get; set; } = [];
    public byte[] VaultKeyId { get; set; } = [];
    public byte[] WrappedVaultKey { get; set; } = [];
}

internal abstract class SqliteEncryptedRecordRow
{
    public byte[] Id { get; set; } = [];
    public long Revision { get; set; }
    public byte[] Envelope { get; set; } = [];
}

internal sealed class SqliteVaultEntryRow : SqliteEncryptedRecordRow { }

internal sealed class SqliteVaultNoteRow : SqliteEncryptedRecordRow { }

internal sealed class SqliteVaultDocumentRow : SqliteEncryptedRecordRow { }

internal sealed class SqliteVaultSecurityRow
{
    public int Singleton { get; set; }
    public byte[] VaultId { get; set; } = [];
    public long Generation { get; set; }
    public byte[] Metadata { get; set; } = [];
}

internal sealed class SqliteVaultRecoveryKitRow
{
    public int Singleton { get; set; }
    public byte[] VaultId { get; set; } = [];
    public byte[] RecoveryId { get; set; } = [];
    public long Generation { get; set; }
    public byte[] Descriptor { get; set; } = [];
}

internal sealed class SqliteVaultMigrationRow
{
    public long SchemaVersion { get; set; }
    public string AppliedUtc { get; set; } = "";
}

internal sealed class SqliteSyncCursorRow
{
    public int Singleton { get; set; }
    public long StoreVersion { get; set; }
}

internal sealed class SqliteSyncTombstoneRow
{
    public int RecordType { get; set; }
    public byte[] RecordId { get; set; } = [];
    public long Revision { get; set; }
}

internal sealed class SqliteSyncOutboxRow
{
    public byte[] OperationId { get; set; } = [];
    public int RecordType { get; set; }
    public int OperationKind { get; set; }
    public byte[] RecordId { get; set; } = [];
    public long? ExpectedRevision { get; set; }
    public long Revision { get; set; }
    public byte[]? Envelope { get; set; }
    public byte[] IdempotencyKey { get; set; } = [];
    public string CreatedUtc { get; set; } = "";
    public int State { get; set; }
}
