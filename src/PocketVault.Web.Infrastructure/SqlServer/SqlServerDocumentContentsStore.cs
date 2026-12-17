// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Metadados de upload de documentos cifrados; os bytes ficam no armazenamento de ficheiros.</summary>
public sealed class SqlServerDocumentContentsStore(string connectionString) : IDocumentContentsStore
{
    private const short Uploading = (short)DocumentContentState.Uploading;
    private const short Committed = (short)DocumentContentState.Committed;
    private const short Aborted = (short)DocumentContentState.Aborted;

    private readonly string _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

    public async Task<DocumentContentRow?> GetAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return await ReadAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DocumentContentBeginOutcome> BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty || contentId == Guid.Empty) throw new ArgumentException("Identifiers are required.");
        if (totalChunks is < 1 or > 250) throw new ArgumentOutOfRangeException(nameof(totalChunks));
        if (totalPlaintextBytes is < 1 or > 262_144_000) throw new ArgumentOutOfRangeException(nameof(totalPlaintextBytes));
        if (!DocumentContentLimits.HasExpectedChunkCount(totalChunks, totalPlaintextBytes)) throw new ArgumentOutOfRangeException(nameof(totalChunks));

        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await LockAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false))
        {
            // Relógio do servidor; o cofre inexistente falha sem deixar linha, como a FK fazia.
            var now = await db.Vaults.Where(x => x.VaultId == vaultId).Select(_ => (DateTimeOffset?)DateTimeOffset.UtcNow)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The vault does not exist.");
            db.Contents.Add(new VaultDocumentContentRow
            {
                VaultId = vaultId, ContentId = contentId, State = Uploading, TotalChunks = totalChunks,
                TotalPlaintextBytes = totalPlaintextBytes, CreatedUtc = now, LastActivityUtc = now, LifecycleManaged = true
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return DocumentContentBeginOutcome.Created;
        }

        var existing = await ReadAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return existing is { State: DocumentContentState.Uploading, TotalChunks: var chunks, TotalContentBytes: var bytes }
            && chunks == totalChunks && bytes == totalPlaintextBytes ? DocumentContentBeginOutcome.AlreadyPresent : DocumentContentBeginOutcome.Conflict;
    }

    public async Task<DocumentContentCommitOutcome> CommitAsync(Guid vaultId, Guid contentId, byte[] header, long ciphertextBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.Length is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(header));
        if (ciphertextBytes < 1) throw new ArgumentOutOfRangeException(nameof(ciphertextBytes));
        long overhead = DocumentContentLimits.EnvelopeOverheadBytes;

        await using var db = Context();
        // Descobre a chave fora da transação para não conservar um scan de reservas ao bloquear o conteúdo.
        var owners = await db.QuotaReservations.Where(x => x.VaultId == vaultId && x.ReservationId == contentId)
            .OrderBy(x => x.AccountId).Select(x => x.AccountId).Take(2).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (owners.Count > 1) throw new InvalidOperationException("The upload reservation is ambiguous for this vault.");
        var accountId = owners.Count == 1 ? owners[0]
            : await db.QuotaMemberships.Where(x => x.VaultId == vaultId && x.Role == 1).Select(x => x.AccountId)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (accountId != Guid.Empty && !await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId,
                cancellationToken, throwWhenBusy: true).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new CloudQuotaLockUnavailableException();
        }
        var globalLimit = await SqlServerCloudQuotaAccounting.ReadGlobalStorageLimitAsync(db, cancellationToken).ConfigureAwait(false);
        var reservation = db.QuotaReservations.Where(x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == contentId);
        var reservedBytes = accountId == Guid.Empty ? null : await SqlServerCloudQuotaAccounting.ReadReservations(db)
            .Where(x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == contentId)
            .Select(x => (long?)x.ReservedBytes).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        // O tamanho cifrado tem de corresponder exatamente ao esperado para o número de blocos declarado.
        var updated = await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId && x.State == Uploading
                && x.TotalPlaintextBytes + x.TotalChunks * overhead == ciphertextBytes)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, Committed).SetProperty(x => x.Header, header)
                .SetProperty(x => x.CiphertextBytes, (long?)ciphertextBytes)
                .SetProperty(x => x.CommittedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        if (updated == 1)
        {
            if (reservedBytes is not null && await reservation.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw new CloudQuotaLockUnavailableException();
            var delta = checked(ciphertextBytes - (reservedBytes ?? 0));
            if (!await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, delta, delta > 0 ? globalLimit : null, cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw new CloudQuotaLockUnavailableException();
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return DocumentContentCommitOutcome.Committed;
        }

        var existing = await ReadAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false);
        var alreadyCommitted = existing is { State: DocumentContentState.Committed, Header: { } oldHeader, CiphertextBytes: { } oldBytes }
            && oldHeader.AsSpan().SequenceEqual(header) && oldBytes == ciphertextBytes;
        if (alreadyCommitted && reservedBytes is { } staleReservationBytes)
        {
            if (await reservation.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw new CloudQuotaLockUnavailableException();
            await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, -staleReservationBytes, null, cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return alreadyCommitted ? DocumentContentCommitOutcome.AlreadyCommitted : DocumentContentCommitOutcome.Conflict;
    }

    public async Task<DocumentContentAbortOutcome> AbortAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var updated = await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId && x.State == Uploading)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, Aborted), cancellationToken).ConfigureAwait(false);
        if (updated == 1)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return DocumentContentAbortOutcome.Aborted;
        }

        var existing = await ReadAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return existing?.State == DocumentContentState.Aborted ? DocumentContentAbortOutcome.AlreadyAborted : DocumentContentAbortOutcome.Conflict;
    }

    /// <summary>
    /// Aborta um commit antigo gerido pelo ciclo de vida que continua sem registo; o mesmo lock protege a transição
    /// e os bytes retirados, por isso uma ligação concorrente ao registo ganha ou perde de forma exclusiva.
    /// </summary>
    public async Task<bool> AbortOrphanAsync(Guid vaultId, Guid contentId, DateTimeOffset olderThan, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var target = db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId && x.State == Committed
            && x.LifecycleManaged && x.DocumentRecordId == null && x.CreatedUtc < olderThan);
        if (await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, x => x.State), cancellationToken).ConfigureAwait(false) == 1)
        {
            var bytes = await target.Select(x => x.CiphertextBytes).SingleAsync(cancellationToken).ConfigureAwait(false) ?? 0;
            if (await target.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, Aborted).SetProperty(x => x.Header, (byte[]?)null)
                .SetProperty(x => x.CiphertextBytes, (long?)null).SetProperty(x => x.CommittedUtc, (DateTimeOffset?)null), cancellationToken).ConfigureAwait(false) != 1)
                throw new CloudQuotaLockUnavailableException();
            await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, -bytes, null, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        var row = await ReadAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return row is { State: DocumentContentState.Aborted };
    }

    public async Task TouchAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var updated = await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId && x.State == Uploading)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.LastActivityUtc, x => DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        if (updated != 1) throw new DocumentContentNotFoundException();
    }

    public async Task<IReadOnlyList<DocumentContentRow>> ListStaleUploadsAsync(DateTimeOffset olderThan, DateTimeOffset retryBefore, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var rows = await db.Contents
            .Where(x => (x.State == Uploading && x.LastActivityUtc < olderThan)
                || (x.State == Aborted && (x.CleanupAttemptedUtc == null || x.CleanupAttemptedUtc < retryBefore))
                || (x.State == Committed && x.LifecycleManaged && x.DocumentRecordId == null && x.CreatedUtc < olderThan))
            .OrderBy(x => x.CleanupAttemptedUtc ?? x.LastActivityUtc).ThenBy(x => x.LastActivityUtc)
            .ThenBy(x => x.VaultId).ThenBy(x => x.ContentId)
            .Take(100).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToRow).ToList().AsReadOnly();
    }

    public async Task MarkCleanupAttemptedAsync(Guid vaultId, Guid contentId, DateTimeOffset attemptedUtc, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId && x.State == Aborted)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CleanupAttemptedUtc, (DateTimeOffset?)attemptedUtc), cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteIfMissingAsync(Guid vaultId, Guid contentId,
        Func<CancellationToken, Task<bool>> delete, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delete);
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (await LockAsync(db, vaultId, contentId, cancellationToken).ConfigureAwait(false))
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        // A chave ausente fica bloqueada até ao fim da remoção no sistema de ficheiros, para BeginAsync não inserir
        // metadados entre a verificação de ausência e a remoção do diretório órfão.
        if (!await delete(cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // O UPDATE sem alteração conserva o lock de linha/intervalo até ao commit, incluindo chaves ausentes.
    private static async Task<bool> LockAsync(VaultDbContext db, Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
        await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, x => x.State), cancellationToken).ConfigureAwait(false) != 0;

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    private static async Task<DocumentContentRow?> ReadAsync(VaultDbContext db, Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        var row = await db.Contents.Where(x => x.VaultId == vaultId && x.ContentId == contentId)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? null : ToRow(row);
    }

    private static DocumentContentRow ToRow(VaultDocumentContentRow row) => new(row.VaultId, row.ContentId,
        (DocumentContentState)row.State, row.TotalChunks, row.TotalPlaintextBytes, row.CiphertextBytes, row.Header,
        row.CreatedUtc, row.CommittedUtc, row.LastActivityUtc, row.DocumentRecordId, row.LifecycleManaged);
}
