// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Só lê; a eliminação passa por <see cref="SqlServerAccountDeletionStore"/> (ADR-0080).</summary>
public sealed class SqlServerUnverifiedAccountStore(string connectionString) : IUnverifiedAccountStore
{
    public async Task<IReadOnlyList<ExpiredUnverifiedAccount>> FindExpiredAsync(DateTimeOffset createdBefore, int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
        // Só contas criadas pelo registo público (academic_account_onboarding) ou por convite: nunca o proprietário do bootstrap.
        // Pagamento confirmado, sessão de checkout ou ativação excluem a conta (o limpador não toca em dinheiro).
        var rows = await db.Accounts
            .Where(a => a.Status == AccountStatus.Active && !a.EmailVerified && a.DeletedUtc == null && a.PasswordHash != null
                && a.CreatedUtc <= createdBefore
                && (db.AcademicOnboardings.Any(o => o.AccountId == a.AccountId) || db.Invites.Any(i => i.UsedByAccountId == a.AccountId))
                && !db.AcademicOnboardings.Any(o => o.AccountId == a.AccountId
                    && (o.PaymentConfirmed || o.ProviderSessionId != null || o.ActivatedUtc != null)))
            .OrderBy(a => a.CreatedUtc).Take(limit)
            .Select(a => new { a.AccountId, a.PasswordHash })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new ExpiredUnverifiedAccount(r.AccountId, r.PasswordHash!)).ToList();
    }
}
