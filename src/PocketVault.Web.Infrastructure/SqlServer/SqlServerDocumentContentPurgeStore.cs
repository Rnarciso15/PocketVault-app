// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Fila persistente da purga do disco depois da eliminação de uma conta (ADR-0080).</summary>
public sealed class SqlServerDocumentContentPurgeStore(string connectionString) : IDocumentContentPurgeStore
{
    private static readonly TimeSpan BaseBackoff = TimeSpan.FromMinutes(5);
    private const int MaximumBackoffExponent = 6;

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    public async Task<IReadOnlyList<DocumentContentPurgeItem>> ListDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var db = Context();
        var earliest = now - BaseBackoff;
        var candidates = await db.ContentPurges.Where(p => p.LastAttemptUtc == null || p.LastAttemptUtc <= earliest)
            .OrderBy(p => p.Attempts).ThenBy(p => p.RequestedUtc).Take(limit * 2)
            .Select(p => new { p.VaultId, p.ContentId, p.Attempts, p.LastAttemptUtc }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return candidates
            .Where(p => p.LastAttemptUtc is null || p.LastAttemptUtc <= now - BaseBackoff * Math.Pow(2, Math.Min(p.Attempts, MaximumBackoffExponent)))
            .Take(limit).Select(p => new DocumentContentPurgeItem(p.VaultId, p.ContentId, p.Attempts)).ToList();
    }

    public async Task<bool> IsVaultReleasedAsync(Guid vaultId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return !await db.Vaults.AnyAsync(v => v.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
            && !await db.ContentPurges.AnyAsync(p => p.VaultId == vaultId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasLiveContentAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return await db.Contents.AnyAsync(c => c.VaultId == vaultId && c.ContentId == contentId, cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordAttemptAsync(Guid vaultId, Guid contentId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await db.ContentPurges.Where(p => p.VaultId == vaultId && p.ContentId == contentId)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.Attempts, p => p.Attempts + 1).SetProperty(p => p.LastAttemptUtc, (DateTimeOffset?)now),
                cancellationToken).ConfigureAwait(false);
    }

    public async Task CompleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await db.ContentPurges.Where(p => p.VaultId == vaultId && p.ContentId == contentId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}
