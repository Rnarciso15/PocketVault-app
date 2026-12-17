// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Commercial;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Eliminação da conta (ADR-0080, revista a 2026-11-18 por I7). Respeita sempre a ordem de locks dos escritores da quota
/// (bolsa, depois conta) e corre em três fases: (A) uma transação SERIALIZABLE curta valida a password, revoga o acesso e marca
/// a conta <c>Disabled</c> sem credenciais; (B) o cofre apaga-se em lotes <c>TOP n</c>, cada um numa transação curta com
/// tempo-limite de comando explícito e abate dos bytes exatos ao contador global; (C) uma transação final apaga o que sobrou,
/// os dependentes da conta e as reservas, enfileira a purga do disco e escreve o tombstone sem dados pessoais, para que as FK
/// da faturação continuem válidas. Se a fase B/C for interrompida, a conta fica <c>Disabled</c> e <see cref="ResumeInterruptedAsync"/> conclui-a.
/// </summary>
public sealed class SqlServerAccountDeletionStore : IAccountDeletionStore
{
    private const string TombstoneName = "deleted";
    private const int MaximumMembershipAttempts = 3;
    private const int BatchCommandTimeoutSeconds = 30;
    private const int MaximumBatchRounds = 1_000_000;
    // Registos (envelopes até 1 MiB), conteúdos (metadados) e linhas pequenas (alterações, idempotência, snapshots) por lote.
    private const int DefaultRecordBatch = 100;
    private const int DefaultContentBatch = 200;
    private const int DefaultRowBatch = 1000;
    private readonly string _connectionString;
    private readonly SqlServerEmailOutbox _outbox;
    private readonly ILogger<SqlServerAccountDeletionStore>? logger;
    private readonly int _recordBatch;
    private readonly int _contentBatch;
    private readonly int _rowBatch;

    /// <param name="rowsPerBatch">Só para testes: força o mesmo tamanho de lote em todas as tabelas (0 = valores por omissão).</param>
    public SqlServerAccountDeletionStore(string connectionString, SqlServerEmailOutbox emailOutbox, int rowsPerBatch = 0,
        ILogger<SqlServerAccountDeletionStore>? logger = null)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
        _outbox = emailOutbox ?? throw new ArgumentNullException(nameof(emailOutbox));
        if (rowsPerBatch is < 0 or > 10_000) throw new ArgumentOutOfRangeException(nameof(rowsPerBatch));
        _recordBatch = rowsPerBatch > 0 ? rowsPerBatch : DefaultRecordBatch;
        _contentBatch = rowsPerBatch > 0 ? rowsPerBatch : DefaultContentBatch;
        _rowBatch = rowsPerBatch > 0 ? rowsPerBatch : DefaultRowBatch;
        this.logger = logger;
    }

    public Task<AccountDeletionStoreOutcome> DeleteAsync(Guid accountId, string expectedPasswordHash, TransactionalEmail? confirmation,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || string.IsNullOrWhiteSpace(expectedPasswordHash) || expectedPasswordHash.Length > 2048)
            return Task.FromResult(AccountDeletionStoreOutcome.Rejected);
        return SqlServerStoreFailures.RetryOnDeadlockAsync(
            () => DeleteOnceAsync(accountId, expectedPasswordHash, confirmation, now, cancellationToken),
            cancellationToken);
    }

    private async Task<AccountDeletionStoreOutcome> DeleteOnceAsync(Guid accountId, string expectedPasswordHash,
        TransactionalEmail? confirmation, DateTimeOffset now, CancellationToken ct)
    {
        // O cancelamento no fornecedor corre ANTES de abrir a transação e de tomar os locks da bolsa/conta: uma chamada
        // lenta não pode bloquear os outros escritores da família nem segurar uma ligação do pool (ADR-0080). Como é
        // idempotente, repete-se se a pertença mudar entre a fotografia e os locks, ou se sob os locks aparecer uma subscrição viva
        // que o cancelamento não cobriu.
        for (var attempt = 0; attempt < MaximumMembershipAttempts; attempt++)
        {
            var start = await BeginDeletionAsync(accountId, expectedPasswordHash, confirmation, now, ct).ConfigureAwait(false);
            switch (start)
            {
                case StartResult.Retry: continue;
                case StartResult.Rejected: return AccountDeletionStoreOutcome.Rejected;
                case StartResult.AlreadyDeleted: return AccountDeletionStoreOutcome.AlreadyDeleted;
            }

            // A conta já está Disabled e sem credenciais (fase A confirmada): a eliminação é irreversível. O resto (apagar o
            // cofre em lotes e escrever o tombstone) conclui-se aqui; se for interrompido, o ciclo de retoma termina-o. Uma falha
            // nesta fase já não deve dizer ao titular que a eliminação falhou (não pode ser desfeita), por isso fica registada.
            try { await CompleteDeletionAsync(accountId, now, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                logger?.LogWarning(new EventId(4538, "AccountDeletionPending"),
                    "A eliminação da conta foi aceite mas a limpeza dos dados ficou por concluir; será retomada. Tipo={ExceptionType}",
                    error.GetType().Name);
            }
            return AccountDeletionStoreOutcome.Deleted;
        }
        throw new CloudQuotaLockUnavailableException();
    }

    /// <summary>
    /// Conclui as eliminações aceites mas interrompidas (conta <c>Disabled</c> sem <c>deleted_utc</c>: só a eliminação produz este
    /// estado). Apaga o resto do cofre em lotes e escreve o tombstone. Falha de uma conta não impede as seguintes.
    /// </summary>
    /// <returns>O número de contas concluídas.</returns>
    public async Task<int> ResumeInterruptedAsync(DateTimeOffset now, int maximumAccounts, CancellationToken cancellationToken)
    {
        if (maximumAccounts < 1) return 0;
        List<Guid> pending;
        await using (var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options))
        {
            pending = await db.Accounts.Where(a => a.Status == AccountStatus.Disabled && a.DeletedUtc == null)
                .OrderBy(a => a.CreatedUtc).Select(a => a.AccountId).Take(maximumAccounts).ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        var completed = 0;
        foreach (var accountId in pending)
        {
            try
            {
                await CompleteDeletionAsync(accountId, now, cancellationToken).ConfigureAwait(false);
                completed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                logger?.LogWarning(new EventId(4539, "AccountDeletionResumeFailure"),
                    "Falha ao retomar uma eliminação de conta; fica para a próxima ronda. Tipo={ExceptionType}", error.GetType().Name);
            }
        }
        return completed;
    }

    private enum StartResult { Started, Retry, Rejected, AlreadyDeleted }

    /// <summary>
    /// Fase A, uma transação curta SERIALIZABLE (locks bolsa → conta como os escritores da quota): valida a password, revoga
    /// o acesso, termina a pertença à família, apaga as leases de upload dos cofres próprios, enfileira o aviso por email e marca
    /// a conta <c>Disabled</c> sem credenciais nem dados pessoais. Daqui em diante nada resolve a conta e a eliminação só avança.
    /// </summary>
    private async Task<StartResult> BeginDeletionAsync(Guid accountId, string expectedPasswordHash,
        TransactionalEmail? confirmation, DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        await using var vault = new VaultDbContext(new DbContextOptionsBuilder<VaultDbContext>().UseSqlServer(db.Database.GetDbConnection())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
        await vault.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct).ConfigureAwait(false);

        // Bolsa → conta, a ordem dos escritores da quota; devolve false se a conta não existir.
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, accountId, ct, throwWhenBusy: true).ConfigureAwait(false))
            return await RejectedOrDeletedAsync(db, transaction, accountId, ct).ConfigureAwait(false);
        if (await db.Accounts.Where(a => a.AccountId == accountId && a.DeletedUtc == null && a.Status == AccountStatus.Active
                && a.PasswordHash == expectedPasswordHash)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), ct).ConfigureAwait(false) != 1)
            return await RejectedOrDeletedAsync(db, transaction, accountId, ct).ConfigureAwait(false);

        await AccountAccessRevocation.RevokeAsync(db, accountId, now, ct).ConfigureAwait(false);

        // Uploads em curso perdem a lease já aqui (atómico com a revogação): nenhum upload continua a escrever no disco para um
        // conteúdo que os lotes seguintes vão apagar.
        var owned = await ReadOwnedVaultsAsync(db, accountId, ct).ConfigureAwait(false);
        if (owned.Count > 0) await vault.UploadLeases.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);

        // O aviso sobrevive à conta (account_id nulo) e é best-effort: uma fila cheia não impede a eliminação. Enfileira-se já na
        // fase A para não depender de a fase seguinte correr neste processo.
        if (confirmation is not null)
            await _outbox.TryInsertNoticeAsync(db, null, confirmation, now, now.AddHours(24), ct).ConfigureAwait(false);

        if (await db.Accounts.Where(a => a.AccountId == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.DisplayName, TombstoneName).SetProperty(a => a.Status, AccountStatus.Disabled)
                .SetProperty(a => a.EmailNormalized, (string?)null).SetProperty(a => a.PasswordHash, (string?)null)
                .SetProperty(a => a.EmailVerified, false).SetProperty(a => a.AuthRevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false) != 1)
            throw new InvalidOperationException("The account could not be disabled for deletion.");
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return StartResult.Started;
    }

    /// <summary>Cofres de que a conta é o único membro (os partilhados só perdem a pertença desta conta).</summary>
    private static async Task<List<Guid>> ReadOwnedVaultsAsync(AuthDbContext db, Guid accountId, CancellationToken ct)
    {
        var memberOf = await db.Memberships.Where(m => m.AccountId == accountId).Select(m => m.VaultId).ToListAsync(ct).ConfigureAwait(false);
        var shared = await db.Memberships.Where(m => memberOf.Contains(m.VaultId) && m.AccountId != accountId).Select(m => m.VaultId)
            .Distinct().ToListAsync(ct).ConfigureAwait(false);
        return memberOf.Except(shared).ToList();
    }

    private async Task CompleteDeletionAsync(Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        List<Guid> owned;
        await using (var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options))
            owned = await ReadOwnedVaultsAsync(db, accountId, ct).ConfigureAwait(false);

        foreach (var vaultId in owned)
            await DrainVaultAsync(accountId, vaultId, now, ct).ConfigureAwait(false);
        await FinishDeletionAsync(accountId, now, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Fase B: apaga os dados volumosos do cofre em lotes (<c>TOP n</c>). Cada volta é <b>uma</b> transação curta que apaga até
    /// «n» linhas de cada tabela (um cofre pequeno acaba numa volta); repete-se enquanto alguma tabela encher o lote.
    /// </summary>
    private async Task DrainVaultAsync(Guid accountId, Guid vaultId, DateTimeOffset now, CancellationToken ct)
    {
        for (var round = 0; round < MaximumBatchRounds; round++)
        {
            var full = await RunBatchAsync(accountId, async vault =>
            {
                var tablesAtCapacity = 0;
                long bytes = 0;
                // Os registos de snapshot saem em cascata com o snapshot (o papel de runtime não tem DELETE na tabela filha e os
                // grants não se alteram): um snapshot por volta limita a cascata ao tamanho desse snapshot (expiram em minutos).
                var (rows, removed) = await DeleteSnapshotBatchAsync(vault, vaultId, ct).ConfigureAwait(false);
                if (rows >= 1) tablesAtCapacity++;
                bytes += removed;
                (rows, removed) = await DeleteChangeBatchAsync(vault, vaultId, _rowBatch, ct).ConfigureAwait(false);
                if (rows >= _rowBatch) tablesAtCapacity++;
                bytes += removed;
                (rows, removed) = await DeleteIdempotencyBatchAsync(vault, vaultId, _rowBatch, ct).ConfigureAwait(false);
                if (rows >= _rowBatch) tablesAtCapacity++;
                bytes += removed;
                (rows, removed) = await DeleteContentBatchAsync(vault, vaultId, _contentBatch, now, ct).ConfigureAwait(false);
                if (rows >= _contentBatch) tablesAtCapacity++;
                bytes += removed;
                (rows, removed) = await DeleteRecordBatchAsync(vault, vaultId, _recordBatch, ct).ConfigureAwait(false);
                if (rows >= _recordBatch) tablesAtCapacity++;
                bytes += removed;
                return (tablesAtCapacity, bytes);
            }, ct).ConfigureAwait(false);
            if (full == 0) return;
        }
        throw new InvalidOperationException("The account deletion batches did not converge.");
    }

    /// <summary>
    /// Um lote numa transação curta SERIALIZABLE: locks bolsa → conta (os escritores falham fechado ou esperam), confirma que a
    /// conta continua em eliminação, apaga até «size» linhas com tempo-limite de comando explícito e abate os bytes exatos
    /// apagados do contador global na mesma transação (o contador nunca fica por acertar se o lote seguinte falhar).
    /// </summary>
    private Task<int> RunBatchAsync(Guid accountId, Func<VaultDbContext, Task<(int Rows, long Bytes)>> work, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(async () =>
        {
            await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_connectionString)
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
            await using var vault = new VaultDbContext(new DbContextOptionsBuilder<VaultDbContext>().UseSqlServer(db.Database.GetDbConnection())
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
            await vault.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct).ConfigureAwait(false);

            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, accountId, ct, throwWhenBusy: true).ConfigureAwait(false)
                || !await db.Accounts.AnyAsync(a => a.AccountId == accountId && a.Status == AccountStatus.Disabled && a.DeletedUtc == null, ct)
                    .ConfigureAwait(false))
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return 0;
            }

            vault.Database.SetCommandTimeout(BatchCommandTimeoutSeconds);
            var (rows, bytes) = await work(vault).ConfigureAwait(false);
            if (bytes > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -bytes, null, ct).ConfigureAwait(false))
                throw new CloudQuotaLockUnavailableException();
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }, ct);

    private static async Task<(int Rows, long Bytes)> DeleteRecordBatchAsync(VaultDbContext vault, Guid vaultId, int size, CancellationToken ct)
    {
        var batch = vault.Records.Where(r => r.VaultId == vaultId).OrderBy(r => r.RecordType).ThenBy(r => r.RecordId).Take(size);
        var bytes = await batch.Select(r => !r.IsDeleted && r.Envelope != null ? (long?)EF.Functions.DataLength(r.Envelope) : 0L)
            .SumAsync(ct).ConfigureAwait(false) ?? 0;
        return (await batch.ExecuteDeleteAsync(ct).ConfigureAwait(false), bytes);
    }

    private static async Task<(int Rows, long Bytes)> DeleteChangeBatchAsync(VaultDbContext vault, Guid vaultId, int size, CancellationToken ct) =>
        (await vault.Changes.Where(c => c.VaultId == vaultId).OrderBy(c => c.StoreVersion).ThenBy(c => c.RecordId).Take(size)
            .ExecuteDeleteAsync(ct).ConfigureAwait(false), 0);

    private static async Task<(int Rows, long Bytes)> DeleteIdempotencyBatchAsync(VaultDbContext vault, Guid vaultId, int size, CancellationToken ct) =>
        (await vault.Idempotency.Where(i => i.VaultId == vaultId).OrderBy(i => i.Key).Take(size)
            .ExecuteDeleteAsync(ct).ConfigureAwait(false), 0);

    private static async Task<(int Rows, long Bytes)> DeleteSnapshotBatchAsync(VaultDbContext vault, Guid vaultId, CancellationToken ct) =>
        (await vault.Snapshots.Where(s => s.VaultId == vaultId).OrderBy(s => s.SnapshotId).Take(1)
            .ExecuteDeleteAsync(ct).ConfigureAwait(false), 0);

    /// <summary>Enfileira a purga do disco dos conteúdos do lote na mesma transação que apaga as suas linhas.</summary>
    private static async Task<(int Rows, long Bytes)> DeleteContentBatchAsync(VaultDbContext vault, Guid vaultId, int size,
        DateTimeOffset now, CancellationToken ct)
    {
        var contents = await vault.Contents.Where(c => c.VaultId == vaultId).OrderBy(c => c.ContentId).Take(size)
            .Select(c => new { c.ContentId, Bytes = c.State == 2 ? c.CiphertextBytes ?? 0 : 0 }).ToListAsync(ct).ConfigureAwait(false);
        if (contents.Count == 0) return (0, 0);
        var ids = contents.Select(c => c.ContentId).ToList();
        var queued = (await vault.ContentPurges.Where(p => p.VaultId == vaultId && ids.Contains(p.ContentId)).Select(p => p.ContentId)
            .ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        foreach (var id in ids.Where(id => !queued.Contains(id)))
            vault.ContentPurges.Add(new DocumentContentPurgeRow { VaultId = vaultId, ContentId = id, RequestedUtc = now });
        await vault.SaveChangesAsync(ct).ConfigureAwait(false);
        vault.ChangeTracker.Clear();
        var deleted = await vault.Contents.Where(c => c.VaultId == vaultId && ids.Contains(c.ContentId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        if (deleted != ids.Count) throw new InvalidOperationException("The document content batch could not be deleted as read.");
        return (deleted, contents.Sum(c => c.Bytes));
    }

    /// <summary>
    /// Fase C, a transação final SERIALIZABLE: apaga o que sobrou dos cofres próprios (o que um escritor tardio possa ter deixado),
    /// os dependentes da conta e o resto da contabilidade, e escreve o tombstone. Sem nada por apagar, é só o tombstone.
    /// </summary>
    private Task FinishDeletionAsync(Guid accountId, DateTimeOffset now, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync<int>(async () =>
        {
            await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_connectionString)
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
            await using var vault = new VaultDbContext(new DbContextOptionsBuilder<VaultDbContext>().UseSqlServer(db.Database.GetDbConnection())
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
            await vault.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct).ConfigureAwait(false);

            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, accountId, ct, throwWhenBusy: true).ConfigureAwait(false)
                || !await db.Accounts.AnyAsync(a => a.AccountId == accountId && a.Status == AccountStatus.Disabled && a.DeletedUtc == null, ct)
                    .ConfigureAwait(false))
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return 0;
            }
            db.Database.SetCommandTimeout(BatchCommandTimeoutSeconds);
            vault.Database.SetCommandTimeout(BatchCommandTimeoutSeconds);

            var owned = await ReadOwnedVaultsAsync(db, accountId, ct).ConfigureAwait(false);
            var recordBytes = await vault.Records.Where(r => owned.Contains(r.VaultId) && !r.IsDeleted && r.Envelope != null)
                .Select(r => (long?)EF.Functions.DataLength(r.Envelope)).SumAsync(ct).ConfigureAwait(false) ?? 0;
            var contentBytes = await vault.Contents.Where(c => owned.Contains(c.VaultId) && c.State == 2 && c.CiphertextBytes != null)
                .Select(c => c.CiphertextBytes).SumAsync(ct).ConfigureAwait(false) ?? 0;
            var ownedReservationBytes = await vault.QuotaReservations.Where(r => owned.Contains(r.VaultId))
                .Select(r => (long?)r.ReservedBytes).SumAsync(ct).ConfigureAwait(false) ?? 0;
            var accountReservationBytes = await vault.QuotaReservations.Where(r => r.AccountId == accountId && !owned.Contains(r.VaultId))
                .Select(r => (long?)r.ReservedBytes).SumAsync(ct).ConfigureAwait(false) ?? 0;
            // ADR-0100 §9: as partilhas enviadas e recebidas desaparecem com a conta e libertam a quota dos respetivos remetentes.
            var shareBytes = await vault.Database.SqlQueryRaw<long>(
                    $"SELECT COALESCE(SUM({PocketVault.Web.Application.Sharing.ShareStorage.RowBytesSql}),0) AS [Value] FROM dbo.account_shares WHERE owner_account_id={{0}} OR recipient_account_id={{0}}", accountId)
                .SingleAsync(ct).ConfigureAwait(false);
            var removedBytes = checked(recordBytes + contentBytes + ownedReservationBytes + accountReservationBytes + shareBytes);

            await QueueContentPurgesAsync(vault, owned, now, ct).ConfigureAwait(false);
            await DeleteVaultsAsync(db, vault, owned, ct).ConfigureAwait(false);
            await DeleteAccountDataAsync(db, vault, accountId, ct).ConfigureAwait(false);

            if (await db.Accounts.Where(a => a.AccountId == accountId)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.DisplayName, TombstoneName).SetProperty(a => a.Status, AccountStatus.Disabled)
                    .SetProperty(a => a.EmailNormalized, (string?)null).SetProperty(a => a.PasswordHash, (string?)null)
                    .SetProperty(a => a.EmailVerified, false).SetProperty(a => a.AuthRevokedUtc, (DateTimeOffset?)now)
                    .SetProperty(a => a.DeletedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false) != 1)
                throw new InvalidOperationException("The account tombstone could not be written.");
            if (removedBytes > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -removedBytes, null, ct).ConfigureAwait(false))
                throw new CloudQuotaLockUnavailableException();
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return 1;
        }, ct);


    private static bool IsLockTimeout(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1222 or -2 } || current is TimeoutException) return true;
        return false;
    }

    private static async Task<StartResult> RejectedOrDeletedAsync(AuthDbContext db, IDbContextTransaction transaction,
        Guid accountId, CancellationToken ct)
    {
        // «Disabled» sem deleted_utc é uma eliminação aceite e ainda a concluir: para o chamador já está eliminada.
        var deleted = await db.Accounts.AnyAsync(a => a.AccountId == accountId && (a.DeletedUtc != null || a.Status == AccountStatus.Disabled), ct)
            .ConfigureAwait(false);
        await transaction.RollbackAsync(ct).ConfigureAwait(false);
        return deleted ? StartResult.AlreadyDeleted : StartResult.Rejected;
    }

    private static async Task QueueContentPurgesAsync(VaultDbContext vault, List<Guid> owned, DateTimeOffset now, CancellationToken ct)
    {
        if (owned.Count == 0) return;
        var contents = await vault.Contents.Where(c => owned.Contains(c.VaultId)).Select(c => new { c.VaultId, c.ContentId })
            .ToListAsync(ct).ConfigureAwait(false);
        if (contents.Count == 0) return;
        var queued = (await vault.ContentPurges.Where(p => owned.Contains(p.VaultId)).Select(p => new { p.VaultId, p.ContentId })
            .ToListAsync(ct).ConfigureAwait(false)).Select(p => (p.VaultId, p.ContentId)).ToHashSet();
        foreach (var content in contents.Where(c => !queued.Contains((c.VaultId, c.ContentId))))
            vault.ContentPurges.Add(new DocumentContentPurgeRow { VaultId = content.VaultId, ContentId = content.ContentId, RequestedUtc = now });
        await vault.SaveChangesAsync(ct).ConfigureAwait(false);
        vault.ChangeTracker.Clear();
    }

    private static async Task DeleteVaultsAsync(AuthDbContext db, VaultDbContext vault, List<Guid> owned, CancellationToken ct)
    {
        if (owned.Count == 0) return;
        await vault.UploadLeases.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        // As linhas de vault_sync_snapshot_records saem em cascata (FK com ON DELETE CASCADE).
        await vault.Snapshots.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.Contents.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.Idempotency.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.QuotaReservations.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.Changes.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.Records.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.States.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.Headers.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.DesktopClients.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Memberships.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Vaults.Where(x => owned.Contains(x.VaultId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    private static async Task DeleteAccountDataAsync(AuthDbContext db, VaultDbContext vault, Guid accountId, CancellationToken ct)
    {
        await vault.QuotaReservations.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Memberships.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.DesktopClients.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.AccountDeviceCodes.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.AccountDevices.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ProfilePhotos.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExternalIdentities.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        // ADR-0100: partilhas enviadas e recebidas e a identidade de partilha desaparecem com a conta; a outra conta mantém os seus dados.
        await db.AccountShares.Where(x => x.OwnerAccountId == accountId || x.RecipientAccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ShareBlocks.Where(x => x.BlockerAccountId == accountId || x.BlockedAccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.SharingIdentities.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExtensionTokens.Where(x => db.ExtensionGrants.Any(g => g.GrantId == x.GrantId && g.AccountId == accountId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExtensionCodes.Where(x => db.ExtensionGrants.Any(g => g.GrantId == x.GrantId && g.AccountId == accountId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExtensionGrants.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExtensionTransactions.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.IdentityPasskeys.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.PasskeyChallenges.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.LoginChallenges.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.TotpCredentials.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Enrollments.Where(x => x.AccountId == accountId
                || db.Registrations.Any(r => r.AccountId == accountId && r.RegistrationId == x.RegistrationId))
            .ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Registrations.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.RecoveryCodes.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.EmailTokens.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.EmailProofs.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.EmailOutbox.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.WebSessions.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await vault.QuotaLocks.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.DemoTerms.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        // Guarda o id da sessão de checkout do fornecedor: não pode sobreviver ao tombstone (ADR-0080).
        await db.AcademicOnboardings.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        // Convite único ao feedback (ADR-0098): só guarda o hash do token de recusa, mas é um dado da conta e não fica à espera da
        // retenção de 365 dias. Idempotente, por isso a retoma de uma eliminação interrompida volta a passar aqui sem efeitos.
        await db.FeedbackInvitations.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }
}
