// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.ExternalLogin;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed class SqlServerExternalIdentityStore(string connectionString) : IExternalIdentityStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 8);

    public async Task<Guid?> FindAccountAsync(ExternalProvider provider, string subject, CancellationToken cancellationToken)
    {
        if (!Valid(provider, subject)) return null;
        await using var db = _contexts.CreateDbContext();
        var account = (short)provider;
        return await db.ExternalIdentities.Where(x => x.Provider == account && x.Subject == subject)
            .Select(x => (Guid?)x.AccountId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ExternalLinkResult> LinkAsync(Guid accountId, ExternalProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || !Valid(provider, subject)) throw new ArgumentException("Invalid external identity.");
        await using var db = _contexts.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var kind = (short)provider;
        var owner = await db.ExternalIdentities.Where(x => x.Provider == kind && x.Subject == subject)
            .Select(x => (Guid?)x.AccountId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (owner is { } existing) return existing == accountId ? ExternalLinkResult.AlreadyLinkedToThisAccount : ExternalLinkResult.LinkedToAnotherAccount;
        if (await db.ExternalIdentities.AnyAsync(x => x.AccountId == accountId && x.Provider == kind, cancellationToken).ConfigureAwait(false))
            return ExternalLinkResult.AccountAlreadyHasProvider;
        // Só contas ativas ligam identidades.
        if (!await db.Accounts.AnyAsync(a => a.AccountId == accountId && a.Status == AccountStatus.Active, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("The account is not active.");
        db.ExternalIdentities.Add(new ExternalIdentityRow { AccountId = accountId, Provider = kind, Subject = subject, CreatedUtc = now });
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ExternalLinkResult.Linked;
    }

    public async Task<bool> UnlinkAsync(Guid accountId, ExternalProvider provider, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || !Enum.IsDefined(provider)) return false;
        await using var db = _contexts.CreateDbContext();
        var kind = (short)provider;
        return await db.ExternalIdentities.Where(x => x.AccountId == accountId && x.Provider == kind)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<IReadOnlyList<ExternalProvider>> ListAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        var kinds = await db.ExternalIdentities.Where(x => x.AccountId == accountId).Select(x => x.Provider).ToListAsync(cancellationToken).ConfigureAwait(false);
        return kinds.Select(k => (ExternalProvider)k).ToList();
    }

    private static bool Valid(ExternalProvider provider, string subject) => Enum.IsDefined(provider) && subject is { Length: > 0 and <= 255 };
}
