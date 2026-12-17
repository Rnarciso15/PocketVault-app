// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Commercial;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Partilha o lock por conta e a contabilização da quota lógica entre records e reservas (ADR-0066).
/// O lock é uma linha dedicada por conta em <c>account_quota_locks</c>, atualizada na transação (exclusivo até ao commit).
/// Só os escritores da quota a tocam, por isso leitores da conta (sessões, logins) nunca esperam — um UPDATE na própria
/// linha de <c>accounts</c> bloqueava-os. Versões antigas e novas não se excluem mutuamente: o deploy tem de parar a versão
/// anterior antes de arrancar esta e executar a migração <c>20261110_account_quota_locks</c>.
/// </summary>
internal static class SqlServerCloudQuotaAccounting
{
    private const int LockTimeoutSeconds = 10;

    /// <summary>
    /// Devolve false se a conta não existir. Se o lock não for obtido dentro do tempo limite: com
    /// <paramref name="throwWhenBusy"/> lança <see cref="CloudQuotaLockUnavailableException"/> (operações que decidem
    /// quota ou conflito, que não podem converter uma espera em resposta de negócio); sem ele devolve false (libertações
    /// e limpezas, que são best-effort e não devem mascarar o erro original).
    /// </summary>
    internal static async Task<bool> AcquireAccountLockAsync(VaultDbContext db, Guid accountId, CancellationToken cancellationToken,
        bool throwWhenBusy = false, bool requireGrowthAuthorization = false)
    {
        db.Database.SetCommandTimeout(LockTimeoutSeconds);
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var touched = await db.QuotaLocks.Where(x => x.AccountId == accountId)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.TouchedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow),
                        cancellationToken).ConfigureAwait(false);
                if (touched == 1) return true;

                // Conta criada depois da migração: cria a linha de lock (esta transação passa a detê-la). Chave duplicada =
                // outra transação criou-a entretanto, volta a tentar o UPDATE; violação de FK = a conta não existe.
                db.QuotaLocks.Add(new AccountQuotaLockRow { AccountId = accountId });
                try
                {
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return true;
                }
                catch (DbUpdateException error) when (HasSqlNumber(error, 2601, 2627))
                {
                    db.ChangeTracker.Clear();
                }
                catch (DbUpdateException error) when (HasSqlNumber(error, 547))
                {
                    db.ChangeTracker.Clear();
                    return false;
                }
            }
            return false;
        }
        catch (Exception error) when (IsLockTimeout(error) && !cancellationToken.IsCancellationRequested)
        {
            if (throwWhenBusy) throw new CloudQuotaLockUnavailableException();
            return false;
        }
        finally { db.Database.SetCommandTimeout((int?)null); }
    }

    /// <summary>Serializa a alteração administrativa dos limites com as transações que leem o teto atual.</summary>
    internal static Task<bool> AcquireGlobalStorageLockAsync(VaultDbContext db, CancellationToken cancellationToken, bool throwWhenBusy = true) =>
        AcquireGlobalStorageLockAsync(db.Database, db.BetaSettings, cancellationToken, throwWhenBusy);

    internal static Task<bool> AcquireGlobalStorageLockAsync(AuthDbContext db, CancellationToken cancellationToken, bool throwWhenBusy = true) =>
        AcquireGlobalStorageLockAsync(db.Database, db.BetaSettings, cancellationToken, throwWhenBusy);

    private static async Task<bool> AcquireGlobalStorageLockAsync(DatabaseFacade database, IQueryable<BetaAccessSettingsRow> settings,
        CancellationToken cancellationToken, bool throwWhenBusy)
    {
        var transaction = database.CurrentTransaction?.GetDbTransaction() as SqlTransaction;
        if (transaction?.Connection is null) throw new InvalidOperationException("A global storage lock requires an active SQL transaction.");
        var previousCommandTimeout = database.GetCommandTimeout();
        database.SetCommandTimeout(LockTimeoutSeconds);
        try
        {
            if (await settings.Where(x => x.Singleton)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.MaxStorageBytes, x => x.MaxStorageBytes), cancellationToken)
                .ConfigureAwait(false) == 1) return true;
            if (throwWhenBusy) throw new CloudQuotaLockUnavailableException();
            return false;
        }
        catch (Exception error) when (IsLockTimeout(error) && !cancellationToken.IsCancellationRequested)
        {
            if (throwWhenBusy) throw new CloudQuotaLockUnavailableException();
            return false;
        }
        finally { database.SetCommandTimeout(previousCommandTimeout); }
    }

    /// <summary>Lê o limite enquanto os escritores ainda não bloquearam records, documentos ou reservas.</summary>
    internal static async Task<long> ReadGlobalStorageLimitAsync(VaultDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Global storage capacity requires an active transaction.");
        var previousCommandTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(LockTimeoutSeconds);
        try
        {
            var limit = await db.BetaSettings.Where(x => x.Singleton).Select(x => x.MaxStorageBytes)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            return limit > 0 ? limit : throw new CloudQuotaLockUnavailableException();
        }
        catch (Exception error) when (IsLockTimeout(error) && !cancellationToken.IsCancellationRequested)
        {
            throw new CloudQuotaLockUnavailableException();
        }
        finally { db.Database.SetCommandTimeout(previousCommandTimeout); }
    }

    /// <summary>Aplica o delta no contador global como última operação SQL da transação.</summary>
    internal static async Task<bool> TryApplyGlobalStorageDeltaAsync(VaultDbContext db, long deltaBytes, long? globalStorageLimitBytes,
        CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Global storage accounting requires an active transaction.");
        if (deltaBytes == 0) return true;
        if (deltaBytes == long.MinValue) throw new CloudQuotaLockUnavailableException();

        var previousCommandTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(LockTimeoutSeconds);
        try
        {
            int updated;
            if (deltaBytes > 0)
            {
                var limit = globalStorageLimitBytes ?? throw new InvalidOperationException("A positive global storage delta requires a previously read limit.");
                if (limit <= 0) throw new CloudQuotaLockUnavailableException();
                updated = await db.CloudStorageUsage.Where(x => x.Singleton && x.UsedBytes >= 0 && x.UsedBytes <= limit - deltaBytes)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedBytes, x => x.UsedBytes + deltaBytes), cancellationToken)
                    .ConfigureAwait(false);
                if (updated == 1) return true;

                var current = await db.CloudStorageUsage.Where(x => x.Singleton).Select(x => x.UsedBytes)
                    .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                if (current is null or < 0) throw new CloudQuotaLockUnavailableException();
                if (current > limit - deltaBytes) return false;
                throw new CloudQuotaLockUnavailableException();
            }

            updated = await db.CloudStorageUsage.Where(x => x.Singleton && x.UsedBytes >= 0 && x.UsedBytes >= -deltaBytes)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedBytes, x => x.UsedBytes + deltaBytes), cancellationToken)
                .ConfigureAwait(false);
            if (updated == 1) return true;

            var remaining = await db.CloudStorageUsage.Where(x => x.Singleton).Select(x => x.UsedBytes)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (remaining is null or < 0 || remaining >= -deltaBytes) throw new CloudQuotaLockUnavailableException();

            // Libertar nunca fica preso a uma contabilidade em atraso (a eliminação de conta é um direito): o contador estava
            // abaixo da soma real, satura-se a zero e o desvio fica sinalizado para o comando --recount-storage.
            if (await db.CloudStorageUsage.Where(x => x.Singleton && x.UsedBytes == remaining)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedBytes, (long?)0), cancellationToken).ConfigureAwait(false) != 1)
                throw new CloudQuotaLockUnavailableException();
            CloudStorageTelemetry.RecordSaturation();
            return true;
        }
        catch (Exception error) when (IsLockTimeout(error) && !cancellationToken.IsCancellationRequested)
        {
            throw new CloudQuotaLockUnavailableException();
        }
        finally { db.Database.SetCommandTimeout(previousCommandTimeout); }
    }

    internal static async Task<bool> IsOwnerAsync(VaultDbContext db, Guid accountId, Guid vaultId, CancellationToken cancellationToken) =>
        await db.QuotaMemberships.CountAsync(x => x.AccountId == accountId && x.VaultId == vaultId && x.Role == 1, cancellationToken)
            .ConfigureAwait(false) == 1;

    // As operações de quota obtêm primeiro o lock da conta; bloquear ranges desta tabela serializável entre
    // contas sem relação não acrescenta exclusão e provoca conversões de range em reservas inexistentes.
    internal static IQueryable<CloudQuotaReservationRow> ReadReservations(VaultDbContext db) =>
        db.QuotaReservations.FromSqlRaw("SELECT * FROM dbo.cloud_quota_reservations WITH (READCOMMITTEDLOCK)");

    // Leituras de contabilização e de existência que correm DEPOIS do lock da conta. Sob SERIALIZABLE seguravam
    // RangeS-S até à primeira chave do cofre seguinte (de outra conta); os INSERT de outras contas pediam RangeI-N nessa
    // chave e os grafos XE do teste de carga mostraram ciclos entre escritores sem relação (ADR-0066, adenda 2026-11-18).
    // O lock da conta já exclui os escritores da mesma conta/família e a chave primária continua a recusar duplicados;
    // os registos e conteúdos da própria conta só são alterados por quem detém esse lock, logo a leitura confirmada é exata.
    internal static IQueryable<VaultRecordRow> ReadRecords(VaultDbContext db) =>
        db.Records.FromSqlRaw("SELECT * FROM dbo.encrypted_vault_records WITH (READCOMMITTEDLOCK)");

    internal static IQueryable<VaultDocumentContentRow> ReadContents(VaultDbContext db) =>
        db.Contents.FromSqlRaw("SELECT * FROM dbo.document_contents WITH (READCOMMITTEDLOCK)");

    /// <summary>Soma envelopes vivos, documentos confirmados e reservas ativas dos cofres de que a conta é membro.</summary>
    internal static Task<long> GetLogicalUsageAsync(VaultDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        GetAccountLogicalUsageAsync(db, accountId, cancellationToken);

    internal static async Task<long> GetAccountLogicalUsageAsync(VaultDbContext db, Guid accountId, CancellationToken cancellationToken)
    {
        var vaultIds = await db.QuotaMemberships.Where(m => m.AccountId == accountId).OrderBy(m => m.VaultId)
            .Select(m => m.VaultId).ToListAsync(cancellationToken).ConfigureAwait(false);
        long records = 0;
        long documents = 0;
        // A igualdade na primeira coluna das chaves primárias mantém os locks de intervalo dentro de cada cofre.
        foreach (var vaultId in vaultIds)
        {
            var recordBytes = await ReadRecords(db).Where(r => r.VaultId == vaultId && !r.IsDeleted && r.Envelope != null)
                .Select(r => (long?)EF.Functions.DataLength(r.Envelope)).SumAsync(cancellationToken).ConfigureAwait(false);
            records += recordBytes ?? 0;

            var documentBytes = await ReadContents(db).Where(d => d.VaultId == vaultId && d.State == 2 && d.CiphertextBytes != null)
                .Select(d => d.CiphertextBytes).SumAsync(cancellationToken).ConfigureAwait(false);
            documents += documentBytes ?? 0;
        }

        var reservations = await ReadReservations(db).Where(x => x.AccountId == accountId)
            .Select(x => (long?)x.ReservedBytes).SumAsync(cancellationToken).ConfigureAwait(false);
        return records + documents + (reservations ?? 0) + await GetShareBytesAsync(db, accountId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Bytes das partilhas enviadas (ADR-0100 §9): contam para a quota do remetente como registos e documentos.</summary>
    internal static async Task<long> GetShareBytesAsync(VaultDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<long>(
                $"SELECT COALESCE(SUM({PocketVault.Web.Application.Sharing.ShareStorage.RowBytesSql}),0) AS [Value] FROM dbo.account_shares WITH (READCOMMITTEDLOCK) WHERE owner_account_id={{0}}", accountId)
            .SingleAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>A quota é sempre individual (2026-12-02): o limite técnico configurado, sem bolsas partilhadas.</summary>
    internal static Task<long> EffectiveQuotaAsync(VaultDbContext db, long quotaBytes, CancellationToken ct) => Task.FromResult(quotaBytes);

    /// <summary>Contador global de envelopes vivos, documentos confirmados e reservas.</summary>
    internal static async Task<long> GetGlobalUsageAsync(VaultDbContext db, CancellationToken cancellationToken)
    {
        var used = await db.CloudStorageUsage.Where(x => x.Singleton).Select(x => x.UsedBytes)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return used is >= 0 ? used.Value : throw new CloudQuotaLockUnavailableException();
    }

    internal static async Task<long> GetGlobalUsageAsync(AuthDbContext db, CancellationToken cancellationToken)
    {
        var used = await db.CloudStorageUsage.Where(x => x.Singleton).Select(x => x.UsedBytes)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return used is >= 0 ? used.Value : throw new CloudQuotaLockUnavailableException();
    }

    private static bool HasSqlNumber(Exception error, params int[] numbers)
    {
        for (var current = error; current is not null; current = current.InnerException)
            if (current is SqlException sql && numbers.Contains(sql.Number)) return true;
        return false;
    }

    // 1222 = tempo limite do pedido de lock; -2 = tempo limite do comando no cliente.
    private static bool IsLockTimeout(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1222 or -2 } || current is TimeoutException) return true;
        return false;
    }
}
