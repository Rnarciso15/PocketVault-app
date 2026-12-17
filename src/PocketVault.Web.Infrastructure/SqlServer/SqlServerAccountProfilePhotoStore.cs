// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed class SqlServerAccountProfilePhotoStore(string connectionString) : IAccountProfilePhotoStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 8);

    public async Task<byte[]?> ReadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        return await db.ProfilePhotos.Where(photo => photo.AccountId == accountId
                && db.AccountsWithCurrentEmailProof().Any(account => account.AccountId == photo.AccountId && account.Status == AccountStatus.Active && account.DeletedUtc == null))
            .Select(photo => photo.PhotoData).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ReplaceAsync(Guid accountId, byte[] photo, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || photo is not { Length: > 0 and <= 50_000 }) return false;
        await using var db = _contexts.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (await LockActiveAccountAsync(db, accountId, cancellationToken).ConfigureAwait(false) != 1) return false;

        if (await db.ProfilePhotos.Where(row => row.AccountId == accountId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.PhotoData, photo), cancellationToken).ConfigureAwait(false) == 0)
            db.ProfilePhotos.Add(new AccountProfilePhotoRow { AccountId = accountId, PhotoData = photo });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task RemoveAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return;
        await using var db = _contexts.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (await LockActiveAccountAsync(db, accountId, cancellationToken).ConfigureAwait(false) != 1) return;
        await db.ProfilePhotos.Where(row => row.AccountId == accountId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Task<int> LockActiveAccountAsync(AuthDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        db.AccountsWithCurrentEmailProof().Where(account => account.AccountId == accountId && account.Status == AccountStatus.Active && account.DeletedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(account => account.AuthRevokedUtc, account => account.AuthRevokedUtc), cancellationToken);
}
