// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Convites, limites e auditoria do beta (ADR-0078). O convite guarda só o hash; o email viaja no payload cifrado da fila.</summary>
public sealed class SqlServerBetaAccessStore(string connectionString, SqlServerEmailOutbox outbox, AccountLimitsOptions? limits = null) : IBetaAccessStore
{
    private static readonly TimeSpan EmailQueueLifetime = TimeSpan.FromHours(24);
    private readonly DbContextOptions<AuthDbContext> _options = new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options;
    private readonly string _connectionString = connectionString;
    private readonly int _maxUnverifiedAccounts = (limits ?? new AccountLimitsOptions()).Validate().MaxUnverifiedAccounts;

    private AuthDbContext Context() => new(_options);

    public async Task<InviteCreateOutcome> CreateInviteAsync(Guid inviteId, byte[] codeHash, string? label, AdminActionContext actor,
        DateTimeOffset expiresUtc, TransactionalEmail? email, Guid? replaces, CancellationToken cancellationToken)
    {
        if (inviteId == Guid.Empty || codeHash is not { Length: 32 } || actor.AdministratorId == Guid.Empty || expiresUtc <= actor.Now)
            throw new ArgumentException("The invitation is invalid.");
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        try
        {
            if (await db.Invites.AnyAsync(x => x.InviteId == inviteId, cancellationToken).ConfigureAwait(false))
                return InviteCreateOutcome.AlreadyExists;
            var settings = await ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            if (settings.EmergencyStop) return InviteCreateOutcome.EmergencyStop;
            if (await db.Accounts.CountedAgainstCeiling().CountAsync(cancellationToken).ConfigureAwait(false) >= settings.MaxActiveAccounts
                || await db.Accounts.AwaitingVerification().CountAsync(cancellationToken).ConfigureAwait(false) >= _maxUnverifiedAccounts)
                return InviteCreateOutcome.AccountCeilingReached;

            if (replaces is { } previous)
            {
                var revoked = await db.Invites.Where(x => x.InviteId == previous && x.UsedUtc == null && x.RevokedUtc == null && x.ExpiresUtc > actor.Now)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)actor.Now)
                        .SetProperty(x => x.RevokedByAdminId, (Guid?)actor.AdministratorId), cancellationToken).ConfigureAwait(false);
                if (revoked != 1) return InviteCreateOutcome.NotReplaceable;
                AddAudit(db, "invite-revoked", actor, previous, "resend");
            }

            db.Invites.Add(new AccountInviteRow
            {
                InviteId = inviteId, CodeHash = codeHash, Label = label, CreatedByAdminId = actor.AdministratorId,
                CreatedUtc = actor.Now, ExpiresUtc = expiresUtc
            });
            AddAudit(db, "invite-created", actor, inviteId, replaces is null ? null : "resend");
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
            db.ChangeTracker.Clear();

            if (email is not null)
            {
                try { await outbox.InsertAsync(db, null, email, actor.Now, actor.Now.Add(EmailQueueLifetime), cancellationToken).ConfigureAwait(false); }
                catch (InvalidOperationException) { return InviteCreateOutcome.EmailQueueFull; }
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return InviteCreateOutcome.Created;
        }
        catch (Exception error) when (IsDuplicate(error)) { return InviteCreateOutcome.AlreadyExists; }
    }

    public async Task<IReadOnlyList<InviteSummary>> ListInvitesAsync(int offset, int limit, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var rows = await db.Invites.OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.InviteId).Skip(offset).Take(limit)
            .Select(x => new { x.InviteId, x.Label, x.CreatedUtc, x.ExpiresUtc, x.UsedUtc, x.RevokedUtc, x.UsedByAccountId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(x => new InviteSummary(x.InviteId, x.Label, x.CreatedUtc, x.ExpiresUtc, x.UsedUtc, x.RevokedUtc, x.UsedByAccountId,
            StatusOf(x.UsedUtc, x.RevokedUtc, x.ExpiresUtc, now))).ToList().AsReadOnly();
    }

    public async Task<InviteSummary?> FindInviteAsync(Guid inviteId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var x = await db.Invites.Where(i => i.InviteId == inviteId)
            .Select(i => new { i.InviteId, i.Label, i.CreatedUtc, i.ExpiresUtc, i.UsedUtc, i.RevokedUtc, i.UsedByAccountId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return x is null ? null : new InviteSummary(x.InviteId, x.Label, x.CreatedUtc, x.ExpiresUtc, x.UsedUtc, x.RevokedUtc, x.UsedByAccountId,
            StatusOf(x.UsedUtc, x.RevokedUtc, x.ExpiresUtc, now));
    }

    public async Task<bool> RevokeInviteAsync(Guid inviteId, AdminActionContext actor, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var revoked = await db.Invites.Where(x => x.InviteId == inviteId && x.UsedUtc == null && x.RevokedUtc == null && x.ExpiresUtc > actor.Now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)actor.Now)
                .SetProperty(x => x.RevokedByAdminId, (Guid?)actor.AdministratorId), cancellationToken).ConfigureAwait(false);
        if (revoked != 1) return false;
        AddAudit(db, "invite-revoked", actor, inviteId, null);
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<BetaLimits> GetLimitsAsync(CancellationToken cancellationToken)
    {
        await using var db = Context();
        var settings = await ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
        return new BetaLimits(settings.MaxActiveAccounts, settings.MaxStorageBytes, settings.EmergencyStop, settings.UpdatedUtc);
    }

    public async Task<BetaUsage> GetUsageAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var accounts = await db.Accounts.CountAsync(x => x.Status == AccountStatus.Active, cancellationToken).ConfigureAwait(false);
        var verified = await db.Accounts.CountedAgainstCeiling().CountAsync(cancellationToken).ConfigureAwait(false);
        var unverified = await db.Accounts.AwaitingVerification().CountAsync(cancellationToken).ConfigureAwait(false);
        var pending = await db.Invites.CountAsync(x => x.UsedUtc == null && x.RevokedUtc == null && x.ExpiresUtc > now, cancellationToken).ConfigureAwait(false);
        var used = await db.Invites.CountAsync(x => x.UsedUtc != null, cancellationToken).ConfigureAwait(false);
        var revoked = await db.Invites.CountAsync(x => x.RevokedUtc != null, cancellationToken).ConfigureAwait(false);
        var expired = await db.Invites.CountAsync(x => x.UsedUtc == null && x.RevokedUtc == null && x.ExpiresUtc <= now, cancellationToken).ConfigureAwait(false);
        return new BetaUsage(accounts, pending, used, expired, revoked, await ReadStorageBytesAsync(cancellationToken).ConfigureAwait(false))
        {
            VerifiedAccounts = verified,
            UnverifiedAccounts = unverified
        };
    }

    public async Task<long> ReadStorageBytesAsync(CancellationToken cancellationToken)
    {
        await using var db = Context();
        return await SqlServerCloudQuotaAccounting.GetGlobalUsageAsync(db, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> UpdateLimitsAsync(int maxActiveAccounts, long maxStorageBytes, AdminActionContext actor, CancellationToken cancellationToken)
    {
        if (maxActiveAccounts is < 1 or > BetaCapacityLimits.MaximumActiveAccounts
            || maxStorageBytes is <= 0 or > BetaCapacityLimits.MaximumStorageBytes) return false;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await SqlServerCloudQuotaAccounting.AcquireGlobalStorageLockAsync(db, cancellationToken, throwWhenBusy: false).ConfigureAwait(false)
            || await SqlServerCloudQuotaAccounting.GetGlobalUsageAsync(db, cancellationToken).ConfigureAwait(false) > maxStorageBytes) return false;
        var updated = await db.BetaSettings.Where(x => x.Singleton).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.MaxActiveAccounts, maxActiveAccounts).SetProperty(x => x.MaxStorageBytes, maxStorageBytes)
            .SetProperty(x => x.UpdatedUtc, actor.Now).SetProperty(x => x.UpdatedByAdminId, (Guid?)actor.AdministratorId), cancellationToken).ConfigureAwait(false);
        if (updated != 1) return false;
        AddAudit(db, "limits-updated", actor, null, $"accounts={maxActiveAccounts};storage={maxStorageBytes}");
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> SetEmergencyStopAsync(bool stopped, AdminActionContext actor, CancellationToken cancellationToken)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var updated = await db.BetaSettings.Where(x => x.Singleton).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.EmergencyStop, stopped).SetProperty(x => x.UpdatedUtc, actor.Now)
            .SetProperty(x => x.UpdatedByAdminId, (Guid?)actor.AdministratorId), cancellationToken).ConfigureAwait(false);
        if (updated != 1) return false;
        AddAudit(db, stopped ? "emergency-stop-set" : "emergency-stop-cleared", actor, null, null);
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<BetaAuditEntry>> ReadAuditAsync(int offset, int limit, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return (await db.BetaAudit.OrderByDescending(x => x.AtUtc).ThenBy(x => x.AuditId).Skip(offset).Take(limit)
            .Select(x => new BetaAuditEntry(x.AuditId, x.AtUtc, x.AdministratorId, x.Action, x.InviteId, x.Detail, x.CorrelationId))
            .ToListAsync(cancellationToken).ConfigureAwait(false)).AsReadOnly();
    }

    internal static void AddAudit(AuthDbContext db, string action, AdminActionContext actor, Guid? inviteId, string? detail) =>
        db.BetaAudit.Add(new BetaAccessAuditRow
        {
            AuditId = Guid.NewGuid(), AtUtc = actor.Now, AdministratorId = actor.AdministratorId, Action = action, InviteId = inviteId,
            Detail = detail, CorrelationId = actor.CorrelationId
        });

    internal static async Task<BetaAccessSettingsRow> ReadSettingsAsync(AuthDbContext db, CancellationToken cancellationToken) =>
        await db.BetaSettings.Where(x => x.Singleton).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The beta access settings are missing.");

    internal static InviteStatus StatusOf(DateTimeOffset? used, DateTimeOffset? revoked, DateTimeOffset expires, DateTimeOffset now) =>
        used is not null ? InviteStatus.Used : revoked is not null ? InviteStatus.Revoked : expires <= now ? InviteStatus.Expired : InviteStatus.Pending;

    private static bool IsDuplicate(Exception error) => error is SqlException { Number: 2601 or 2627 }
        or DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } };
}
