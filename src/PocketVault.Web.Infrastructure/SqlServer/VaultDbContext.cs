// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

// Apenas envelopes e metadados de persistência; nunca contém campos desencriptados.
internal sealed class VaultDbContext(DbContextOptions<VaultDbContext> options) : DbContext(options)
{
    internal long? RevalidatedIndividualQuotaBytes { get; set; }
    internal DbSet<VaultHeaderRow> Headers => Set<VaultHeaderRow>();
    internal DbSet<VaultRecordRow> Records => Set<VaultRecordRow>();
    internal DbSet<VaultRootRow> Vaults => Set<VaultRootRow>();
    internal DbSet<WriteIdempotencyRow> Idempotency => Set<WriteIdempotencyRow>();
    internal DbSet<VaultStateRow> States => Set<VaultStateRow>();
    internal DbSet<VaultChangeRow> Changes => Set<VaultChangeRow>();
    internal DbSet<VaultSyncSnapshotRow> Snapshots => Set<VaultSyncSnapshotRow>();
    internal DbSet<VaultSyncSnapshotRecordRow> SnapshotRecords => Set<VaultSyncSnapshotRecordRow>();
    internal DbSet<VaultDocumentContentRow> Contents => Set<VaultDocumentContentRow>();
    internal DbSet<QuotaAccountRow> QuotaAccounts => Set<QuotaAccountRow>();
    internal DbSet<QuotaMembershipRow> QuotaMemberships => Set<QuotaMembershipRow>();
    internal DbSet<CloudQuotaReservationRow> QuotaReservations => Set<CloudQuotaReservationRow>();
    internal DbSet<AccountQuotaLockRow> QuotaLocks => Set<AccountQuotaLockRow>();
    internal DbSet<BetaAccessSettingsRow> BetaSettings => Set<BetaAccessSettingsRow>();
    internal DbSet<CloudStorageUsageRow> CloudStorageUsage => Set<CloudStorageUsageRow>();
    internal DbSet<DocumentContentPurgeRow> ContentPurges => Set<DocumentContentPurgeRow>();
    internal DbSet<DocumentUploadLeaseRow> UploadLeases => Set<DocumentUploadLeaseRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        // Quota: o lock por conta é uma linha dedicada em account_quota_locks (só os escritores da quota a tocam, por isso
        // nunca bloqueia leitores da conta); membros e reservas servem a contabilização.
        var quotaLock = model.Entity<AccountQuotaLockRow>();
        quotaLock.ToTable("account_quota_locks");
        quotaLock.HasKey(x => x.AccountId);
        quotaLock.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        quotaLock.Property(x => x.TouchedUtc).HasColumnName("touched_utc");
        quotaLock.HasOne<QuotaAccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        var betaSettings = model.Entity<BetaAccessSettingsRow>();
        betaSettings.ToTable("beta_access_settings");
        betaSettings.HasKey(x => x.Singleton);
        betaSettings.Property(x => x.Singleton).HasColumnName("singleton").ValueGeneratedNever();
        betaSettings.Property(x => x.MaxActiveAccounts).HasColumnName("max_active_accounts");
        betaSettings.Property(x => x.MaxStorageBytes).HasColumnName("max_storage_bytes");
        betaSettings.Property(x => x.EmergencyStop).HasColumnName("emergency_stop");
        betaSettings.Property(x => x.UpdatedUtc).HasColumnName("updated_utc");
        betaSettings.Property(x => x.UpdatedByAdminId).HasColumnName("updated_by_admin_id");

        var storageUsage = model.Entity<CloudStorageUsageRow>();
        storageUsage.ToTable("cloud_storage_usage");
        storageUsage.HasKey(x => x.Singleton);
        storageUsage.Property(x => x.Singleton).HasColumnName("singleton").ValueGeneratedNever();
        storageUsage.Property(x => x.UsedBytes).HasColumnName("used_bytes");

        var quotaAccount = model.Entity<QuotaAccountRow>();
        quotaAccount.ToTable("accounts");
        quotaAccount.HasKey(x => x.AccountId);
        quotaAccount.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        quotaAccount.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(128);
        quotaAccount.Property(x => x.Status).HasColumnName("status");

        var quotaMembership = model.Entity<QuotaMembershipRow>();
        quotaMembership.ToTable("vault_memberships");
        quotaMembership.HasKey(x => new { x.AccountId, x.VaultId });
        quotaMembership.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        quotaMembership.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        quotaMembership.Property(x => x.Role).HasColumnName("role");
        quotaMembership.HasOne<QuotaAccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        quotaMembership.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);

        var reservation = model.Entity<CloudQuotaReservationRow>();
        reservation.ToTable("cloud_quota_reservations");
        reservation.HasKey(x => new { x.AccountId, x.VaultId, x.ReservationId });
        reservation.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        reservation.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        reservation.Property(x => x.ReservationId).HasColumnName("reservation_id").ValueGeneratedNever();
        reservation.Property(x => x.ReservedBytes).HasColumnName("reserved_bytes");
        reservation.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        reservation.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        reservation.HasOne<QuotaAccountRow>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        reservation.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);

        var vault = model.Entity<VaultRootRow>();
        vault.ToTable("vaults");
        vault.HasKey(x => x.VaultId);
        vault.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();

        var idempotency = model.Entity<WriteIdempotencyRow>();
        idempotency.ToTable("write_idempotency");
        idempotency.HasKey(x => new { x.VaultId, x.Key });
        idempotency.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        idempotency.Property(x => x.Key).HasColumnName("idempotency_key").ValueGeneratedNever();
        idempotency.Property(x => x.RequestHash).HasColumnName("request_hash").HasMaxLength(32);
        idempotency.Property(x => x.ResponseStatus).HasColumnName("response_status");
        idempotency.Property(x => x.ResponseBody).HasColumnName("response_body").HasMaxLength(4096);
        idempotency.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        idempotency.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);

        var header = model.Entity<VaultHeaderRow>();
        header.ToTable("vault_headers");
        header.HasKey(x => x.VaultId);
        header.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        header.Property(x => x.FormatVersion).HasColumnName("format_version");
        header.Property(x => x.SchemaVersion).HasColumnName("schema_version");
        header.Property(x => x.KdfAlgorithm).HasColumnName("kdf_algorithm");
        header.Property(x => x.KdfMemoryKiB).HasColumnName("kdf_memory_kib");
        header.Property(x => x.KdfIterations).HasColumnName("kdf_iterations");
        header.Property(x => x.KdfParallelism).HasColumnName("kdf_parallelism");
        header.Property(x => x.Salt).HasColumnName("salt").HasMaxLength(16);
        header.Property(x => x.VaultKeyId).HasColumnName("vault_key_id");
        header.Property(x => x.WrappedVaultKey).HasColumnName("wrapped_vault_key").HasMaxLength(1024);
        header.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        header.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);

        // Tabelas do cofre só lidas (ou semeadas em testes) para decidir se um cofre já contém dados.
        var state = model.Entity<VaultStateRow>();
        state.ToTable("vault_state");
        state.HasKey(x => x.VaultId);
        state.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        state.Property(x => x.StoreVersion).HasColumnName("store_version");
        state.Property(x => x.MinCursor).HasColumnName("min_cursor");

        // A tabela vault_changes não tem chave primária; esta chave lógica serve apenas leituras e fixtures sintéticas.
        var change = model.Entity<VaultChangeRow>();
        change.ToTable("vault_changes");
        change.HasKey(x => new { x.VaultId, x.StoreVersion, x.RecordId });
        change.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        change.Property(x => x.StoreVersion).HasColumnName("store_version").ValueGeneratedNever();
        change.Property(x => x.RecordType).HasColumnName("record_type");
        change.Property(x => x.RecordId).HasColumnName("record_id").ValueGeneratedNever();
        change.Property(x => x.Revision).HasColumnName("revision");
        change.Property(x => x.IsDeleted).HasColumnName("is_deleted");
        change.Property(x => x.Envelope).HasColumnName("envelope");

        var snapshot = model.Entity<VaultSyncSnapshotRow>();
        snapshot.ToTable("vault_sync_snapshots");
        snapshot.HasKey(x => x.SnapshotId);
        snapshot.Property(x => x.SnapshotId).HasColumnName("snapshot_id").ValueGeneratedNever();
        snapshot.Property(x => x.VaultId).HasColumnName("vault_id");
        snapshot.Property(x => x.StoreVersion).HasColumnName("store_version");
        snapshot.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");

        // Sem chave primária na tabela; a chave lógica espelha o índice ix_vault_sync_snapshot_records.
        var snapshotRecord = model.Entity<VaultSyncSnapshotRecordRow>();
        snapshotRecord.ToTable("vault_sync_snapshot_records");
        snapshotRecord.HasKey(x => new { x.SnapshotId, x.RecordType, x.RecordId });
        snapshotRecord.Property(x => x.SnapshotId).HasColumnName("snapshot_id").ValueGeneratedNever();
        snapshotRecord.Property(x => x.RecordType).HasColumnName("record_type");
        snapshotRecord.Property(x => x.RecordId).HasColumnName("record_id").ValueGeneratedNever();
        snapshotRecord.Property(x => x.Revision).HasColumnName("revision");
        snapshotRecord.Property(x => x.Envelope).HasColumnName("envelope");
        snapshotRecord.HasOne<VaultSyncSnapshotRow>().WithMany().HasForeignKey(x => x.SnapshotId).OnDelete(DeleteBehavior.Restrict);

        var content = model.Entity<VaultDocumentContentRow>();
        content.ToTable("document_contents");
        content.HasKey(x => new { x.VaultId, x.ContentId });
        content.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        content.Property(x => x.ContentId).HasColumnName("content_id").ValueGeneratedNever();
        content.Property(x => x.State).HasColumnName("state");
        content.Property(x => x.TotalChunks).HasColumnName("total_chunks");
        content.Property(x => x.TotalPlaintextBytes).HasColumnName("total_plaintext_bytes");
        content.Property(x => x.CiphertextBytes).HasColumnName("ciphertext_bytes");
        content.Property(x => x.Header).HasColumnName("header").HasMaxLength(1024);
        content.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        content.Property(x => x.CommittedUtc).HasColumnName("committed_utc");
        content.Property(x => x.CleanupAttemptedUtc).HasColumnName("cleanup_attempted_utc");
        content.Property(x => x.LastActivityUtc).HasColumnName("last_activity_utc");
        content.Property(x => x.DocumentRecordId).HasColumnName("document_record_id");
        content.Property(x => x.LifecycleManaged).HasColumnName("lifecycle_managed");
        content.HasOne<VaultRootRow>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);

        var purge = model.Entity<DocumentContentPurgeRow>();
        purge.ToTable("document_content_purges");
        purge.HasKey(x => new { x.VaultId, x.ContentId });
        purge.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        purge.Property(x => x.ContentId).HasColumnName("content_id").ValueGeneratedNever();
        purge.Property(x => x.RequestedUtc).HasColumnName("requested_utc");
        purge.Property(x => x.Attempts).HasColumnName("attempts");
        purge.Property(x => x.LastAttemptUtc).HasColumnName("last_attempt_utc");

        var lease = model.Entity<DocumentUploadLeaseRow>();
        lease.ToTable("document_upload_leases");
        lease.HasKey(x => new { x.VaultId, x.ContentId });
        lease.Property(x => x.VaultId).HasColumnName("vault_id");
        lease.Property(x => x.ContentId).HasColumnName("content_id");
        lease.Property(x => x.LeaseId).HasColumnName("lease_id");
        lease.Property(x => x.OwnerId).HasColumnName("owner_id");
        lease.Property(x => x.AcquiredUtc).HasColumnName("acquired_utc");
        lease.Property(x => x.RenewedUtc).HasColumnName("renewed_utc");
        lease.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        lease.Property(x => x.Version).HasColumnName("version");

        var record = model.Entity<VaultRecordRow>();
        record.ToTable("encrypted_vault_records");
        record.HasKey(x => new { x.VaultId, x.RecordType, x.RecordId });
        record.Property(x => x.VaultId).HasColumnName("vault_id").ValueGeneratedNever();
        record.Property(x => x.RecordType).HasColumnName("record_type").HasConversion<short>();
        record.Property(x => x.RecordId).HasColumnName("record_id").ValueGeneratedNever();
        record.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        record.Property(x => x.Envelope).HasColumnName("envelope");
        record.Property(x => x.IsDeleted).HasColumnName("is_deleted");
        record.Property(x => x.UpdatedUtc).HasColumnName("updated_utc");
    }
}

internal sealed class VaultHeaderRow
{
    public Guid VaultId { get; set; }
    public short FormatVersion { get; set; }
    public long SchemaVersion { get; set; }
    public short KdfAlgorithm { get; set; }
    public int KdfMemoryKiB { get; set; }
    public int KdfIterations { get; set; }
    public int KdfParallelism { get; set; }
    public byte[] Salt { get; set; } = [];
    public Guid VaultKeyId { get; set; }
    public byte[] WrappedVaultKey { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
}

internal sealed class QuotaAccountRow
{
    public Guid AccountId { get; set; }
    public string DisplayName { get; set; } = "";
    public short Status { get; set; }
}

internal sealed class QuotaMembershipRow
{
    public Guid AccountId { get; set; }
    public Guid VaultId { get; set; }
    public short Role { get; set; }
}

internal sealed class AccountQuotaLockRow
{
    public Guid AccountId { get; set; }
    public DateTimeOffset? TouchedUtc { get; set; }
}

internal sealed class CloudQuotaReservationRow
{
    public Guid AccountId { get; set; }
    public Guid VaultId { get; set; }
    public Guid ReservationId { get; set; }
    public long ReservedBytes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
}

internal sealed class VaultStateRow
{
    public Guid VaultId { get; set; }
    public long StoreVersion { get; set; }
    /// <summary>Horizonte do feed: cursores &gt; 0 e abaixo dele já não têm histórico completo (ver migração VaultChangesRetention).</summary>
    public long? MinCursor { get; set; }
}

internal sealed class VaultChangeRow
{
    public Guid VaultId { get; set; }
    public long StoreVersion { get; set; }
    public short RecordType { get; set; }
    public Guid RecordId { get; set; }
    public long Revision { get; set; }
    public bool IsDeleted { get; set; }
    public byte[]? Envelope { get; set; }
}

internal sealed class VaultSyncSnapshotRow
{
    public Guid SnapshotId { get; set; }
    public Guid VaultId { get; set; }
    public long StoreVersion { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
}

internal sealed class VaultSyncSnapshotRecordRow
{
    public Guid SnapshotId { get; set; }
    public short RecordType { get; set; }
    public Guid RecordId { get; set; }
    public long Revision { get; set; }
    public byte[]? Envelope { get; set; }
}

internal sealed class VaultDocumentContentRow
{
    public Guid VaultId { get; set; }
    public Guid ContentId { get; set; }
    public short State { get; set; }
    public int TotalChunks { get; set; }
    public long TotalPlaintextBytes { get; set; }
    public long? CiphertextBytes { get; set; }
    public byte[]? Header { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? CommittedUtc { get; set; }
    public DateTimeOffset? CleanupAttemptedUtc { get; set; }
    public DateTimeOffset LastActivityUtc { get; set; }
    public Guid? DocumentRecordId { get; set; }
    public bool LifecycleManaged { get; set; }
}

internal sealed class DocumentContentPurgeRow
{
    public Guid VaultId { get; set; }
    public Guid ContentId { get; set; }
    public DateTimeOffset RequestedUtc { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LastAttemptUtc { get; set; }
}

internal sealed class VaultRootRow
{
    public Guid VaultId { get; set; }
}

internal sealed class WriteIdempotencyRow
{
    public Guid VaultId { get; set; }
    public Guid Key { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public short ResponseStatus { get; set; }
    public byte[]? ResponseBody { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}

internal sealed class VaultRecordRow
{
    public Guid VaultId { get; set; }
    public EncryptedVaultRecordType RecordType { get; set; }
    public Guid RecordId { get; set; }
    public long Revision { get; set; }
    public byte[]? Envelope { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
