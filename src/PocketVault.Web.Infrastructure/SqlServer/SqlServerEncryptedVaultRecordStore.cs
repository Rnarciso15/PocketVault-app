// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Registos cifrados do cofre com revisões CAS, quota por conta e feed de alterações; nunca vê texto em claro.</summary>
public sealed class SqlServerEncryptedVaultRecordStore : IEncryptedVaultRecordStore
{
    private readonly string _connectionString;
    // Observabilidade das páginas da cópia do snapshot (registos e bytes de envelopes por página); sem identificadores.
    private static readonly Meter SnapshotMeter = new("PocketVault.Vault.Snapshot", "1.0");
    private static readonly Histogram<long> SnapshotPageRecords = SnapshotMeter.CreateHistogram<long>("vault.snapshot.page.records");
    private static readonly Histogram<long> SnapshotPageBytes = SnapshotMeter.CreateHistogram<long>("vault.snapshot.page.bytes", "By");

    private readonly long _maximumPageBytes;

    public SqlServerEncryptedVaultRecordStore(string connectionString, long maximumPageBytes = MaximumPageBytes)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
        _maximumPageBytes = maximumPageBytes > 0 ? maximumPageBytes : throw new ArgumentOutOfRangeException(nameof(maximumPageBytes));
    }

    public async Task<EncryptedVaultRecord?> GetAsync(Guid vaultId, EncryptedVaultRecordType type, Guid recordId, CancellationToken ct)
    {
        if (vaultId == Guid.Empty || !Enum.IsDefined(type) || recordId == Guid.Empty) throw new ArgumentException("Invalid record cursor.");
        await using var db = Context();
        return await db.Records.Where(x => x.VaultId == vaultId && x.RecordType == type && x.RecordId == recordId && !x.IsDeleted)
            .Select(x => new EncryptedVaultRecord(x.VaultId, x.RecordType, x.RecordId, x.Revision, x.Envelope, x.IsDeleted, x.UpdatedUtc))
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
    }

    public async Task<bool> CursorExistsAsync(Guid vaultId, EncryptedVaultRecordType type, Guid recordId, CancellationToken ct)
    {
        if (vaultId == Guid.Empty || !Enum.IsDefined(type) || recordId == Guid.Empty) throw new ArgumentException("Invalid record cursor.");
        await using var db = Context();
        return await db.Records.AnyAsync(x => x.VaultId == vaultId && x.RecordType == type && x.RecordId == recordId, ct).ConfigureAwait(false);
    }

    /// <summary>Soma máxima dos envelopes numa página de listagem (memória do processo Web; ver revisão R5-02).</summary>
    public const long MaximumPageBytes = 8L * 1024 * 1024;

    public async Task<EncryptedVaultRecordPage> ListPageAsync(Guid vaultId, EncryptedVaultRecordType type, Guid? afterRecordId, int limit, CancellationToken ct)
    {
        if (vaultId == Guid.Empty || !Enum.IsDefined(type) || (afterRecordId.HasValue && afterRecordId == Guid.Empty) || limit is < 1 or > 100)
            throw new ArgumentException("Invalid record page.");
        await using var db = Context();
        var query = db.Records.Where(x => x.VaultId == vaultId && x.RecordType == type && !x.IsDeleted);
        // Cursor e ordenação são traduzidos no SQL Server, cuja ordem de GUID difere da ordem .NET.
        if (afterRecordId is { } after) query = query.Where(x => x.RecordId.CompareTo(after) > 0);
        // Teto de bytes por página: primeiro só os tamanhos (barato), depois só os envelopes dentro do orçamento. Uma página tem sempre
        // pelo menos um registo; o cliente continua a paginar até receber uma página vazia, por isso o corte não perde nada.
        var sizes = await query.OrderBy(x => x.RecordId).Take(limit)
            .Select(x => new { x.RecordId, Size = x.Envelope.Length }).ToListAsync(ct).ConfigureAwait(false);
        if (sizes.Count == 0) return new EncryptedVaultRecordPage([], null);
        long budget = 0;
        var included = 0;
        foreach (var size in sizes)
        {
            if (included > 0 && budget + size.Size > _maximumPageBytes) break;
            budget += size.Size;
            included++;
        }
        var last = sizes[included - 1].RecordId;
        var records = await query.Where(x => x.RecordId.CompareTo(last) <= 0).OrderBy(x => x.RecordId).Take(included)
            .Select(x => new EncryptedVaultRecord(x.VaultId, x.RecordType, x.RecordId, x.Revision, x.Envelope, x.IsDeleted, x.UpdatedUtc))
            .ToListAsync(ct).ConfigureAwait(false);
        Guid? nextAfter = records.Count == 0 ? null : records[^1].RecordId;
        return new EncryptedVaultRecordPage(records, nextAfter);
    }

    public Task<EncryptedVaultRecordMutationResult> CreateAsync(Guid accountId, Guid vaultId, EncryptedVaultRecordType type, Guid recordId, long revision, byte[] envelope, long quotaBytes, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => CreateOnceAsync(accountId, vaultId, type, recordId, revision, envelope, quotaBytes, null, ct), ct);

    public Task<EncryptedVaultRecordMutationResult> CreateDocumentAsync(Guid accountId, Guid vaultId, Guid recordId, long revision,
        byte[] envelope, long quotaBytes, Guid contentId, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => CreateOnceAsync(accountId, vaultId, EncryptedVaultRecordType.VaultDocument,
            recordId, revision, envelope, quotaBytes, contentId, ct), ct);

    private async Task<EncryptedVaultRecordMutationResult> CreateOnceAsync(Guid accountId, Guid vaultId, EncryptedVaultRecordType type, Guid recordId, long revision, byte[] envelope, long quotaBytes, Guid? contentId, CancellationToken ct)
    {
        if (accountId == Guid.Empty || vaultId == Guid.Empty || quotaBytes <= 0 || !Enum.IsDefined(type) || recordId == Guid.Empty || envelope is null || envelope.Length < 1 || envelope.Length > EncryptedVaultRecordLimits.For(type)
            || (type == EncryptedVaultRecordType.VaultDocument
                ? contentId is not { } value || value == Guid.Empty
                : contentId is not null))
            throw new ArgumentException("Invalid create arguments.");
        await using var db = Context();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, ct, throwWhenBusy: true,
            requireGrowthAuthorization: true).ConfigureAwait(false)
            || !await SqlServerCloudQuotaAccounting.IsOwnerAsync(db, accountId, vaultId, ct).ConfigureAwait(false))
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.Conflict;
        }
        var globalLimit = await SqlServerCloudQuotaAccounting.ReadGlobalStorageLimitAsync(db, ct).ConfigureAwait(false);
        // Existência sem lock de intervalo: o lock da conta exclui escritores do cofre e a chave primária recusa duplicados.
        if (await SqlServerCloudQuotaAccounting.ReadRecords(db).AnyAsync(x => x.VaultId == vaultId && x.RecordType == type && x.RecordId == recordId, ct).ConfigureAwait(false))
        {
            if (contentId is { } unlinkedContent) await AbortUnlinkedContentAsync(db, vaultId, unlinkedContent, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.Conflict;
        }
        quotaBytes = await SqlServerCloudQuotaAccounting.EffectiveQuotaAsync(db, quotaBytes, ct).ConfigureAwait(false);
        var used = await SqlServerCloudQuotaAccounting.GetLogicalUsageAsync(db, accountId, ct).ConfigureAwait(false);
        if (used > quotaBytes || envelope.LongLength > quotaBytes - used)
        {
            if (contentId is { } unlinkedContent) await AbortUnlinkedContentAsync(db, vaultId, unlinkedContent, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.QuotaExceeded;
        }
        if (contentId is { } documentContent && !await LinkContentAsync(db, vaultId, documentContent, recordId, ct).ConfigureAwait(false))
        {
            await AbortUnlinkedContentAsync(db, vaultId, documentContent, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.Conflict;
        }

        // Relógio do servidor, lido da conta já bloqueada.
        var now = await db.QuotaAccounts.Where(x => x.AccountId == accountId).Select(_ => (DateTimeOffset?)DateTimeOffset.UtcNow)
            .SingleAsync(ct).ConfigureAwait(false);
        db.Records.Add(new VaultRecordRow
        {
            VaultId = vaultId, RecordType = type, RecordId = recordId, Revision = revision, Envelope = envelope,
            IsDeleted = false, UpdatedUtc = now!.Value
        });
        await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
        await AppendChangeAsync(db, vaultId, type, recordId, revision, isDeleted: false, envelope, ct).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, envelope.LongLength, globalLimit, ct).ConfigureAwait(false))
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            if (contentId is { } unlinkedContent) await AbortUnlinkedContentAfterRollbackAsync(vaultId, unlinkedContent).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.QuotaExceeded;
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return EncryptedVaultRecordMutationResult.Applied;
    }

    public Task<EncryptedVaultRecordMutationResult> UpdateAsync(Guid accountId, Guid v, EncryptedVaultRecordType t, Guid id, long expected, long revision, byte[] e, long quotaBytes, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => UpdateOnceAsync(accountId, v, t, id, expected, revision, e, quotaBytes, null, null, ct), ct);

    public Task<EncryptedVaultRecordMutationResult> UpdateDocumentAsync(Guid accountId, Guid vaultId, Guid recordId, long expected, long revision,
        byte[] envelope, long quotaBytes, Guid? previousContentId, Guid contentId, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => UpdateOnceAsync(accountId, vaultId, EncryptedVaultRecordType.VaultDocument,
            recordId, expected, revision, envelope, quotaBytes, previousContentId, contentId, ct), ct);

    private async Task<EncryptedVaultRecordMutationResult> UpdateOnceAsync(Guid accountId, Guid v, EncryptedVaultRecordType t, Guid id, long expected, long revision, byte[] e, long quotaBytes, Guid? previousContentId, Guid? contentId, CancellationToken ct)
    {
        if (accountId == Guid.Empty || v == Guid.Empty || quotaBytes <= 0 || !Enum.IsDefined(t) || id == Guid.Empty || e is null || e.Length < 1 || e.Length > EncryptedVaultRecordLimits.For(t)
            || (t == EncryptedVaultRecordType.VaultDocument
                ? contentId is not { } newId || newId == Guid.Empty
                    || previousContentId is { } oldId && (oldId == Guid.Empty || oldId == newId)
                : previousContentId is not null || contentId is not null))
            throw new ArgumentException("Invalid update arguments.");
        await using var db = Context();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, ct, throwWhenBusy: true,
            requireGrowthAuthorization: true).ConfigureAwait(false)
            || !await SqlServerCloudQuotaAccounting.IsOwnerAsync(db, accountId, v, ct).ConfigureAwait(false))
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.Conflict;
        }

        var globalLimit = await SqlServerCloudQuotaAccounting.ReadGlobalStorageLimitAsync(db, ct).ConfigureAwait(false);
        // Compare-and-set: só o registo vivo na revisão esperada pode ser alterado.
        var target = db.Records.Where(x => x.VaultId == v && x.RecordType == t && x.RecordId == id && !x.IsDeleted && x.Revision == expected);
        if (await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.Revision, x => x.Revision), ct).ConfigureAwait(false) != 1)
        {
            if (contentId is { } unlinkedContent) await AbortUnlinkedContentAsync(db, v, unlinkedContent, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.Conflict;
        }
        var currentBytes = (await target.Select(x => (long?)EF.Functions.DataLength(x.Envelope)).SingleAsync(ct).ConfigureAwait(false)) ?? 0;
        quotaBytes = await SqlServerCloudQuotaAccounting.EffectiveQuotaAsync(db, quotaBytes, ct).ConfigureAwait(false);
        var used = await SqlServerCloudQuotaAccounting.GetLogicalUsageAsync(db, accountId, ct).ConfigureAwait(false);
        var additional = Math.Max(0L, e.LongLength - currentBytes);
        var nonGrowingEnvelope = t != EncryptedVaultRecordType.VaultDocument && e.LongLength <= currentBytes;
        if (!nonGrowingEnvelope && (used > quotaBytes || additional > quotaBytes - used))
        {
            if (contentId is { } unlinkedContent) await AbortUnlinkedContentAsync(db, v, unlinkedContent, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.QuotaExceeded;
        }

        long retiredContentBytes = 0;
        if (t == EncryptedVaultRecordType.VaultDocument)
        {
            var linkedContentId = await FindLinkedContentIdAsync(db, v, id, ct).ConfigureAwait(false);
            if (previousContentId is { } declaredPrevious && linkedContentId is { } currentContent && declaredPrevious != currentContent)
            {
                await AbortUnlinkedContentAsync(db, v, contentId!.Value, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return EncryptedVaultRecordMutationResult.Conflict;
            }
            linkedContentId ??= previousContentId;
            if (linkedContentId is { } previous && previous != contentId)
            {
                var retired = await RetireContentAsync(db, v, id, previous, ct).ConfigureAwait(false);
                if (!retired.Succeeded)
                {
                    await AbortUnlinkedContentAsync(db, v, contentId!.Value, ct).ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                    return EncryptedVaultRecordMutationResult.Conflict;
                }
                retiredContentBytes = retired.RemovedBytes;
            }
            if (contentId is { } replacement && replacement != linkedContentId
                && !await LinkContentAsync(db, v, replacement, id, ct).ConfigureAwait(false))
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                return EncryptedVaultRecordMutationResult.Conflict;
            }
        }

        var updated = await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.Revision, revision)
            .SetProperty(x => x.Envelope, e).SetProperty(x => x.UpdatedUtc, x => DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        if (updated != 1)
        {
            // A ligação do conteúdo já foi alterada nesta transação: desfazer tudo, nunca confirmar parcialmente.
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.Conflict;
        }
        await AppendChangeAsync(db, v, t, id, revision, isDeleted: false, e, ct).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db,
                checked(e.LongLength - currentBytes - retiredContentBytes), globalLimit, ct).ConfigureAwait(false))
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            if (contentId is { } unlinkedContent) await AbortUnlinkedContentAfterRollbackAsync(v, unlinkedContent).ConfigureAwait(false);
            return EncryptedVaultRecordMutationResult.QuotaExceeded;
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return EncryptedVaultRecordMutationResult.Applied;
    }

    public Task<bool> DeleteAsync(Guid v, EncryptedVaultRecordType t, Guid id, long expected, long tombstoneRevision, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => DeleteOnceAsync(v, t, id, expected, tombstoneRevision, null, ct), ct);

    public Task<bool> DeleteDocumentAsync(Guid vaultId, Guid recordId, long expected, long tombstoneRevision, Guid? contentId, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => DeleteOnceAsync(vaultId, EncryptedVaultRecordType.VaultDocument,
            recordId, expected, tombstoneRevision, contentId, ct), ct);

    private async Task<bool> DeleteOnceAsync(Guid v, EncryptedVaultRecordType t, Guid id, long expected, long tombstoneRevision, Guid? contentId, CancellationToken ct)
    {
        if (v == Guid.Empty || !Enum.IsDefined(t) || id == Guid.Empty
            || (t == EncryptedVaultRecordType.VaultDocument
                ? contentId is { } value && value == Guid.Empty
                : contentId is not null))
            throw new ArgumentException("Invalid delete arguments.");
        await using var db = Context();
        await using var tx = await db.Database.BeginTransactionAsync(
            t == EncryptedVaultRecordType.VaultDocument ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
        var target = db.Records.Where(x => x.VaultId == v && x.RecordType == t && x.RecordId == id && !x.IsDeleted && x.Revision == expected);
        // Conserva o tamanho anterior sob o mesmo lock que decide o CAS e o decremento.
        if (await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.Revision, x => x.Revision), ct).ConfigureAwait(false) != 1)
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return false;
        }
        var currentBytes = (await target.Select(x => (long?)EF.Functions.DataLength(x.Envelope)).SingleAsync(ct).ConfigureAwait(false)) ?? 0;
        long retiredContentBytes = 0;
        if (t == EncryptedVaultRecordType.VaultDocument)
        {
            var linkedContentId = await FindLinkedContentIdAsync(db, v, id, ct).ConfigureAwait(false);
            if (contentId is { } declaredContent && linkedContentId is { } currentContent && declaredContent != currentContent)
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }
            linkedContentId ??= contentId;
            if (linkedContentId is { } documentContent)
            {
                var retired = await RetireContentAsync(db, v, id, documentContent, ct, allowMissing: true).ConfigureAwait(false);
                if (!retired.Succeeded)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return false;
                }
                retiredContentBytes = retired.RemovedBytes;
            }
        }
        // Compare-and-set atómico: duas eliminações concorrentes da mesma revisão não registam duas alterações.
        var deleted = await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.Revision, tombstoneRevision).SetProperty(x => x.Envelope, (byte[]?)null)
                .SetProperty(x => x.IsDeleted, true).SetProperty(x => x.UpdatedUtc, x => DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        if (deleted != 1)
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return false;
        }
        await AppendChangeAsync(db, v, t, id, tombstoneRevision, isDeleted: true, envelope: null, ct).ConfigureAwait(false);
        await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db,
            checked(-currentBytes - retiredContentBytes), null, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }

    // Ciclo de vida do conteúdo de documentos (migração 20261102_document_content_lifecycle). Corre dentro da transação da
    // mutação do registo, que já detém o lock da conta (record store) e da linha do registo.
    private static async Task<bool> LinkContentAsync(VaultDbContext db, Guid vaultId, Guid contentId, Guid recordId, CancellationToken ct) =>
        await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId && x.State == (short)DocumentContentState.Committed
                && x.DocumentRecordId == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.DocumentRecordId, (Guid?)recordId), ct).ConfigureAwait(false) == 1;

    private static Task<Guid?> FindLinkedContentIdAsync(VaultDbContext db, Guid vaultId, Guid recordId, CancellationToken ct) =>
        db.Contents.Where(x => x.VaultId == vaultId && x.DocumentRecordId == recordId && x.State == (short)DocumentContentState.Committed)
            .Select(x => (Guid?)x.ContentId).FirstOrDefaultAsync(ct);

    private static async Task AbortUnlinkedContentAsync(VaultDbContext db, Guid vaultId, Guid contentId, CancellationToken ct)
    {
        var removedBytes = await AbortCommittedContentAsync(db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId
            && x.State == (short)DocumentContentState.Committed && x.LifecycleManaged && x.DocumentRecordId == null), ct).ConfigureAwait(false);
        await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, -(removedBytes ?? 0), null, ct).ConfigureAwait(false);
    }

    private async Task AbortUnlinkedContentAfterRollbackAsync(Guid vaultId, Guid contentId)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, CancellationToken.None).ConfigureAwait(false);
        await AbortUnlinkedContentAsync(db, vaultId, contentId, CancellationToken.None).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task<(bool Succeeded, long RemovedBytes)> RetireContentAsync(VaultDbContext db, Guid vaultId, Guid recordId, Guid contentId,
        CancellationToken ct, bool allowMissing = false)
    {
        var removedBytes = await AbortCommittedContentAsync(db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId
            && x.State == (short)DocumentContentState.Committed
            && (x.DocumentRecordId == recordId || (x.DocumentRecordId == null && !x.LifecycleManaged))), ct).ConfigureAwait(false);
        if (removedBytes is { } bytes) return (true, bytes);
        var state = await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId)
            .Select(x => (short?)x.State).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return (state is { } existing ? existing == (short)DocumentContentState.Aborted : allowMissing, 0);
    }

    private static async Task<long?> AbortCommittedContentAsync(IQueryable<VaultDocumentContentRow> target, CancellationToken ct)
    {
        // O tamanho só é retirado pelo escritor que consegue a transição de estado sob este lock.
        if (await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, x => x.State), ct).ConfigureAwait(false) != 1)
            return null;
        var bytes = await target.Select(x => x.CiphertextBytes).SingleAsync(ct).ConfigureAwait(false) ?? 0;
        if (await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, (short)DocumentContentState.Aborted)
            .SetProperty(x => x.Header, (byte[]?)null).SetProperty(x => x.CiphertextBytes, (long?)null)
            .SetProperty(x => x.CommittedUtc, (DateTimeOffset?)null).SetProperty(x => x.DocumentRecordId, (Guid?)null), ct).ConfigureAwait(false) != 1)
            throw new InvalidOperationException("The committed content could not be retired.");
        return bytes;
    }

    public async Task<(long StoreVersion, IReadOnlyList<VaultChange> Changes)> ReadChangesAsync(Guid vaultId, long since, int limit, CancellationToken ct)
    {
        if (vaultId == Guid.Empty || since < 0 || limit is < 1 or > 500) throw new ArgumentException("Invalid read changes arguments.");
        await using var db = Context();
        var horizon = await db.States.Where(x => x.VaultId == vaultId).Select(x => x.MinCursor).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (horizon is { } minimum && since > 0 && since < minimum) throw new VaultChangeHistoryExpiredException();
        var rows = await db.Changes.Where(x => x.VaultId == vaultId && x.StoreVersion > since).OrderBy(x => x.StoreVersion).Take(limit)
            .ToListAsync(ct).ConfigureAwait(false);
        var changes = rows.Select(x => new VaultChange(x.StoreVersion, (EncryptedVaultRecordType)x.RecordType, x.RecordId, x.Revision, x.IsDeleted, x.Envelope)).ToList();
        return (changes.Count == 0 ? since : Math.Max(since, changes[^1].StoreVersion), changes);
    }

    public Task<VaultSyncSnapshot> CreateSnapshotAsync(Guid vaultId, DateTimeOffset expiresUtc, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => CreateSnapshotOnceAsync(vaultId, expiresUtc, ct), ct);

    private async Task<VaultSyncSnapshot> CreateSnapshotOnceAsync(Guid vaultId, DateTimeOffset expiresUtc, CancellationToken ct)
    {
        if (vaultId == Guid.Empty || expiresUtc <= DateTimeOffset.UtcNow) throw new ArgumentException("Invalid snapshot.");
        var snapshotId = Guid.NewGuid();
        await using var db = Context();
        // Os registos dos snapshots expirados desaparecem em cascata (FK ON DELETE CASCADE).
        await db.Snapshots.Where(x => x.ExpiresUtc <= DateTimeOffset.UtcNow).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        var version = await db.States.Where(x => x.VaultId == vaultId).Select(x => (long?)x.StoreVersion)
            .SingleOrDefaultAsync(ct).ConfigureAwait(false) ?? 0L;
        db.Snapshots.Add(new VaultSyncSnapshotRow { SnapshotId = snapshotId, VaultId = vaultId, StoreVersion = version, ExpiresUtc = expiresUtc });
        await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);

        // Copia os registos vivos em páginas por chave (tipo, id): memória limitada por página (até 100 registos e
        // SnapshotPageMaximumBytes de envelopes), não pelo cofre. Primeiro lêem-se só chaves e tamanhos; os envelopes
        // vêm numa segunda leitura do mesmo prefixo ordenado. RepeatableRead mantém bloqueadas as linhas já lidas (não
        // podem ser alteradas nem apagadas até ao commit) mas NÃO impede fantasmas: uma inserção concorrente pode entrar
        // no prefixo entre as duas leituras ou nas páginas seguintes. Isso é aceitável porque a continuação é por chave
        // (tipo, id) e não por posição: nunca se perde nem repete uma linha já lida, e a versão do store lida acima delimita
        // o que o cliente tem de reaplicar pelo feed de alterações.
        const int pageSize = 100;
        EncryptedVaultRecordType? lastType = null;
        Guid lastId = default;
        while (true)
        {
            var query = db.Records.Where(x => x.VaultId == vaultId && !x.IsDeleted);
            if (lastType is { } type)
            {
                var after = lastId;
                query = query.Where(x => x.RecordType > type || (x.RecordType == type && x.RecordId.CompareTo(after) > 0));
            }
            var ordered = query.OrderBy(x => x.RecordType).ThenBy(x => x.RecordId);
            var sizes = await ordered.Take(pageSize).Select(x => (long)EF.Functions.DataLength(x.Envelope)!.Value)
                .ToListAsync(ct).ConfigureAwait(false);
            var taken = TakeWithinBudget(sizes, SnapshotPageMaximumBytes);
            var page = taken == 0 ? [] : await ordered.Take(taken)
                .Select(x => new { x.RecordType, x.RecordId, x.Revision, x.Envelope }).ToListAsync(ct).ConfigureAwait(false);
            foreach (var record in page)
                db.SnapshotRecords.Add(new VaultSyncSnapshotRecordRow
                {
                    SnapshotId = snapshotId, RecordType = (short)record.RecordType, RecordId = record.RecordId,
                    Revision = record.Revision, Envelope = record.Envelope
                });
            if (page.Count > 0)
            {
                await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
                SnapshotPageRecords.Record(page.Count);
                SnapshotPageBytes.Record(page.Sum(record => (long)(record.Envelope?.Length ?? 0)));
            }
            db.ChangeTracker.Clear();
            // Só termina quando a leitura de chaves não encheu a página E nada ficou de fora pelo orçamento de bytes.
            if (sizes.Count < pageSize && taken == sizes.Count) break;
            lastType = page[^1].RecordType;
            lastId = page[^1].RecordId;
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new VaultSyncSnapshot(snapshotId, vaultId, version, expiresUtc);
    }

    public async Task<VaultSyncSnapshotPage?> ReadSnapshotAsync(Guid snapshotId, Guid vaultId, int offset, int limit, CancellationToken ct)
    {
        if (snapshotId == Guid.Empty || vaultId == Guid.Empty || offset < 0 || limit is < 1 or > 500) throw new ArgumentException("Invalid snapshot page.");
        await using var db = Context();
        var header = await db.Snapshots.Where(x => x.SnapshotId == snapshotId && x.VaultId == vaultId && x.ExpiresUtc > DateTimeOffset.UtcNow)
            .Select(x => new { x.StoreVersion, x.ExpiresUtc }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (header is null) return null;
        var snapshot = new VaultSyncSnapshot(snapshotId, vaultId, header.StoreVersion, header.ExpiresUtc);
        var rows = await db.SnapshotRecords.Where(x => x.SnapshotId == snapshotId).OrderBy(x => x.RecordType).ThenBy(x => x.RecordId)
            .Skip(offset).Take(limit + 1).ToListAsync(ct).ConfigureAwait(false);
        var more = rows.Count > limit;
        var records = rows.Take(limit).Select(x => new EncryptedVaultRecord(vaultId, (EncryptedVaultRecordType)x.RecordType, x.RecordId,
            x.Revision, x.Envelope, false, snapshot.ExpiresUtc)).ToList();
        return new VaultSyncSnapshotPage(snapshot, records, more);
    }

    // Avança a versão do cofre (criando o estado na primeira alteração) e regista a alteração na mesma transação.
    private static async Task AppendChangeAsync(VaultDbContext db, Guid vaultId, EncryptedVaultRecordType type, Guid recordId,
        long revision, bool isDeleted, byte[]? envelope, CancellationToken ct)
    {
        long version;
        if (await db.States.Where(x => x.VaultId == vaultId).ExecuteUpdateAsync(set => set.SetProperty(x => x.StoreVersion, x => x.StoreVersion + 1), ct).ConfigureAwait(false) == 0)
        {
            db.States.Add(new VaultStateRow { VaultId = vaultId, StoreVersion = 1 });
            await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
            version = 1;
        }
        else
        {
            version = await db.States.Where(x => x.VaultId == vaultId).Select(x => x.StoreVersion).SingleAsync(ct).ConfigureAwait(false);
        }
        db.Changes.Add(new VaultChangeRow
        {
            VaultId = vaultId, StoreVersion = version, RecordType = (short)type, RecordId = recordId, Revision = revision,
            IsDeleted = isDeleted, Envelope = envelope
        });
        await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
        // Compactação em linha (R4-A1): uma só linha por registo. Quem tem um cursor antigo recebe a versão final; as intermédias
        // (e os envelopes de registos entretanto apagados) deixam de existir no servidor. Mesma transação da escrita.
        await db.Changes.Where(x => x.VaultId == vaultId && x.RecordType == (short)type && x.RecordId == recordId && x.StoreVersion < version)
            .ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Apaga do feed os tombstones de registos eliminados antes de <paramref name="cutoffUtc"/> e avança o horizonte
    /// (<c>vault_state.min_cursor</c>): cursores abaixo dele recebem «ressincronização necessária».
    /// </summary>
    public async Task<int> PurgeExpiredTombstonesAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken ct)
    {
        if (batchSize is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(batchSize));
        await using var scan = Context();
        var keys = await scan.Records.Where(x => x.IsDeleted && x.UpdatedUtc < cutoffUtc)
            .OrderBy(x => x.UpdatedUtc).Take(batchSize)
            .Select(x => new { x.VaultId, x.RecordType, x.RecordId }).ToListAsync(ct).ConfigureAwait(false);
        var purged = 0;
        foreach (var key in keys)
        {
            ct.ThrowIfCancellationRequested();
            purged += await SqlServerStoreFailures.RetryOnDeadlockAsync(async () =>
            {
                await using var db = Context();
                await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                var highest = await db.Changes.Where(x => x.VaultId == key.VaultId && x.RecordType == (short)key.RecordType && x.RecordId == key.RecordId && x.IsDeleted)
                    .MaxAsync(x => (long?)x.StoreVersion, ct).ConfigureAwait(false);
                if (highest is not { } horizon) return 0;
                await db.States.Where(x => x.VaultId == key.VaultId)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.MinCursor, x => x.MinCursor == null || x.MinCursor < horizon ? horizon : x.MinCursor), ct).ConfigureAwait(false);
                var removed = await db.Changes.Where(x => x.VaultId == key.VaultId && x.RecordType == (short)key.RecordType && x.RecordId == key.RecordId && x.StoreVersion <= horizon)
                    .ExecuteDeleteAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return removed;
            }, ct).ConfigureAwait(false);
        }
        return purged;
    }

    /// <summary>Teto de bytes de envelopes carregados em memória por página da cópia do snapshot.</summary>
    internal const long SnapshotPageMaximumBytes = 16L * 1024 * 1024;

    /// <summary>Quantos registos iniciais cabem no orçamento (sempre pelo menos um, para a cópia progredir).</summary>
    internal static int TakeWithinBudget(IReadOnlyList<long> sizes, long budget)
    {
        long total = 0;
        for (var index = 0; index < sizes.Count; index++)
        {
            total += sizes[index];
            if (total > budget) return Math.Max(index, 1);
        }
        return sizes.Count;
    }

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
}
