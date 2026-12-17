// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed class SqlServerCloudQuotaReservationStore(SqlServerConnectionProvider provider) : ICloudQuotaReservationStore
{
    public async Task<bool> TryReserveAsync(Guid accountId, Guid vaultId, Guid reservationId, long bytes, long quotaBytes,
        TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || vaultId == Guid.Empty || reservationId == Guid.Empty || bytes <= 0
            || quotaBytes <= 0 || lifetime.TotalSeconds < 1 || lifetime > TimeSpan.FromDays(30))
            throw new ArgumentOutOfRangeException(nameof(bytes));

        return await SqlServerStoreFailures.RetryOnDeadlockAsync(
            () => TryReserveOnceAsync(accountId, vaultId, reservationId, bytes, quotaBytes, lifetime, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> TryReserveOnceAsync(Guid accountId, Guid vaultId, Guid reservationId, long bytes, long quotaBytes,
        TimeSpan lifetime, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, cancellationToken,
            throwWhenBusy: true, requireGrowthAuthorization: true).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        var globalLimit = await SqlServerCloudQuotaAccounting.ReadGlobalStorageLimitAsync(db, cancellationToken).ConfigureAwait(false);
        var existing = await SqlServerCloudQuotaAccounting.ReadReservations(db)
            .Where(x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == reservationId)
            .Select(x => new { x.ReservedBytes, Active = x.ExpiresUtc > DateTimeOffset.UtcNow })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var existingActive = existing is { Active: true };
        if (existing is not null && (!existing.Active || existing.ReservedBytes != bytes))
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (!await SqlServerCloudQuotaAccounting.IsOwnerAsync(db, accountId, vaultId, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        quotaBytes = await SqlServerCloudQuotaAccounting.EffectiveQuotaAsync(db, quotaBytes, cancellationToken).ConfigureAwait(false);
        var used = await SqlServerCloudQuotaAccounting.GetLogicalUsageAsync(db, accountId, cancellationToken).ConfigureAwait(false);
        if (used > quotaBytes || (!existingActive && bytes > quotaBytes - used))
        {
            if (existingActive) await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            else await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (existingActive)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (await SqlServerCloudQuotaAccounting.ReadReservations(db).CountAsync(x => x.AccountId == accountId, cancellationToken).ConfigureAwait(false)
            >= CloudQuotaReservationPolicy.MaximumIncompleteUploadsPerAccount)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        // Relógio do servidor, lido da conta já bloqueada.
        var now = await ServerNowAsync(db, accountId, cancellationToken).ConfigureAwait(false);
        db.QuotaReservations.Add(new CloudQuotaReservationRow
        {
            AccountId = accountId, VaultId = vaultId, ReservationId = reservationId, ReservedBytes = bytes,
            CreatedUtc = now, ExpiresUtc = now.AddSeconds(checked((int)lifetime.TotalSeconds))
        });
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, bytes, globalLimit, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> RenewAsync(Guid accountId, Guid vaultId, Guid reservationId, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || vaultId == Guid.Empty || reservationId == Guid.Empty || quotaBytes <= 0 || lifetime.TotalSeconds < 1 || lifetime > TimeSpan.FromDays(30))
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        return await SqlServerStoreFailures.RetryOnDeadlockAsync(
            () => RenewOnceAsync(accountId, vaultId, reservationId, quotaBytes, lifetime, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> RenewOnceAsync(Guid accountId, Guid vaultId, Guid reservationId, long quotaBytes,
        TimeSpan lifetime, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, cancellationToken, throwWhenBusy: true, requireGrowthAuthorization: true).ConfigureAwait(false)
            || !await SqlServerCloudQuotaAccounting.IsOwnerAsync(db, accountId, vaultId, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        quotaBytes = await SqlServerCloudQuotaAccounting.EffectiveQuotaAsync(db, quotaBytes, cancellationToken).ConfigureAwait(false);
        var used = await SqlServerCloudQuotaAccounting.GetLogicalUsageAsync(db, accountId, cancellationToken).ConfigureAwait(false);
        if (used > quotaBytes)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        var seconds = checked((int)lifetime.TotalSeconds);
        var renewed = await Reservation(db, accountId, vaultId, reservationId).Where(x => x.ExpiresUtc > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresUtc, x => DateTimeOffset.UtcNow.AddSeconds(seconds)), cancellationToken)
            .ConfigureAwait(false) == 1;
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return renewed;
    }

    public async Task ReleaseAsync(Guid accountId, Guid vaultId, Guid reservationId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || vaultId == Guid.Empty || reservationId == Guid.Empty) return;
        await SqlServerStoreFailures.RetryOnDeadlockAsync(
            async () => { await ReleaseOnceAsync(accountId, vaultId, reservationId, cancellationToken).ConfigureAwait(false); return true; },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ReleaseOnceAsync(Guid accountId, Guid vaultId, Guid reservationId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        await DeleteReservationAsync(db, x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == reservationId,
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReleaseUploadAsync(Guid vaultId, Guid reservationId, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty || reservationId == Guid.Empty) return;
        await SqlServerStoreFailures.RetryOnDeadlockAsync(
            async () => { await ReleaseUploadOnceAsync(vaultId, reservationId, cancellationToken).ConfigureAwait(false); return true; },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> CleanupExpiredUploadAsync(Guid accountId, Guid vaultId, Guid reservationId,
        Func<CancellationToken, Task<bool>> cleanupIfMissing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cleanupIfMissing);
        if (accountId == Guid.Empty || vaultId == Guid.Empty || reservationId == Guid.Empty) return false;
        // O trabalho de metadados/ficheiros corre FORA de qualquer transação (não segura o lock da conta nem a linha da
        // reserva durante I/O). A garantia de «reserva expirada não é reutilizada até a pasta órfã sair» vem de a própria
        // linha expirada continuar a existir (TryReserve/Renew recusam-na) e de cleanupIfMissing ser atómico e idempotente
        // face aos metadados. Fases: 1) existe reserva expirada? 2) limpeza 3) apaga a reserva, só se ainda estiver expirada.
        // Uma falha ou interrupção entre 2 e 3 deixa a reserva para a próxima ronda, que repete a limpeza.
        await using (var probe = Context())
        {
            if (!await Reservation(probe, accountId, vaultId, reservationId).Where(x => x.ExpiresUtc <= DateTimeOffset.UtcNow)
                    .AnyAsync(cancellationToken).ConfigureAwait(false))
                return false;
        }

        if (!await cleanupIfMissing(cancellationToken).ConfigureAwait(false)) return false;

        return await SqlServerStoreFailures.RetryOnDeadlockAsync(async () =>
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }

            // Libertada entretanto (ou já recriada e ativa): nada a apagar, a ronda seguinte reavalia.
            var deleted = await DeleteReservationAsync(db,
                x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == reservationId
                    && x.ExpiresUtc <= DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return deleted;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(bool HasActiveReservation, T? Result)> ExecuteWithActiveUploadReservationAsync<T>(Guid accountId,
        Guid vaultId, Guid reservationId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) where T : struct
    {
        ArgumentNullException.ThrowIfNull(action);
        if (accountId == Guid.Empty || vaultId == Guid.Empty || reservationId == Guid.Empty)
            return (false, default);
        return await SqlServerStoreFailures.RetryOnDeadlockAsync<(bool HasActiveReservation, T? Result)>(async () =>
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, cancellationToken, throwWhenBusy: true, requireGrowthAuthorization: true).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return (false, default);
            }

            var active = await SqlServerCloudQuotaAccounting.ReadReservations(db)
                .AnyAsync(x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == reservationId
                    && x.ExpiresUtc > DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            if (!active)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return (false, default);
            }

            // O lock da conta/família impede a reserva de ser libertada durante a criação dos metadados.
            var result = await action(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (true, result);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task ReleaseUploadOnceAsync(Guid vaultId, Guid reservationId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        // Descobre o account_id sem locks de escrita. A ordem global é sempre lock da conta → linha da reserva,
        // igual a TryReserveAsync/RenewAsync; inverter esta ordem permite deadlock durante a limpeza.
        var owners = await db.QuotaReservations.Where(x => x.VaultId == vaultId && x.ReservationId == reservationId)
            .OrderBy(x => x.AccountId).Select(x => x.AccountId).Take(2).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (owners.Count == 0) return;
        if (owners.Count > 1) throw new InvalidOperationException("The upload reservation is ambiguous for this vault.");
        var accountId = owners[0];

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(db, accountId, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        await DeleteReservationAsync(db, x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == reservationId,
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> DeleteReservationAsync(VaultDbContext db,
        System.Linq.Expressions.Expression<Func<CloudQuotaReservationRow, bool>> predicate,
        CancellationToken cancellationToken)
    {
        var bytes = await SqlServerCloudQuotaAccounting.ReadReservations(db).Where(predicate)
            .Select(x => (long?)x.ReservedBytes).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (bytes is null) return false;
        if (await db.QuotaReservations.Where(predicate).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1)
            throw new CloudQuotaLockUnavailableException();
        await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(db, -bytes.Value, null, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<ExpiredCloudUploadReservation>> ListExpiredUploadsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var rows = await db.QuotaReservations.Where(x => x.ExpiresUtc <= now)
            .OrderBy(x => x.ExpiresUtc).ThenBy(x => x.AccountId).ThenBy(x => x.VaultId).ThenBy(x => x.ReservationId).Take(500)
            .Select(x => new { x.AccountId, x.VaultId, x.ReservationId }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(x => new ExpiredCloudUploadReservation(x.AccountId, x.VaultId, x.ReservationId)).ToList().AsReadOnly();
    }

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(provider.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    private static IQueryable<CloudQuotaReservationRow> Reservation(VaultDbContext db, Guid accountId, Guid vaultId, Guid reservationId) =>
        db.QuotaReservations.Where(x => x.AccountId == accountId && x.VaultId == vaultId && x.ReservationId == reservationId);

    private static async Task<DateTimeOffset> ServerNowAsync(VaultDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        (await db.QuotaAccounts.Where(x => x.AccountId == accountId).Select(_ => (DateTimeOffset?)DateTimeOffset.UtcNow)
            .SingleAsync(cancellationToken).ConfigureAwait(false))!.Value;
}
