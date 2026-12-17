// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Nome de apresentação da conta (<c>accounts.display_name</c>): o runtime já tem <c>UPDATE(display_name)</c>; nada novo.</summary>
public sealed class SqlServerAccountProfileNameStore(string connectionString) : IAccountProfileNameStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 8);

    public async Task<string?> ReadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        await using var db = _contexts.CreateDbContext();
        return await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.DeletedUtc == null)
            .Select(a => a.DisplayName).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> UpdateAsync(Guid accountId, string displayName, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || !AccountDisplayName.IsValid(displayName)) return false;
        await using var db = _contexts.CreateDbContext();
        return await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.DeletedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.DisplayName, displayName), cancellationToken).ConfigureAwait(false) == 1;
    }
}
