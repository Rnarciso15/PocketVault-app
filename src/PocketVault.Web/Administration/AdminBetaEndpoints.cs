// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.RateLimiting;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Application.Quotas;

namespace PocketVault.Web.Administration;

/// <summary>Convites, limites do beta e renovação da demonstração (ADR-0078). Só identidade administrativa; o ator vem sempre da sessão.</summary>
internal static class AdminBetaEndpoints
{
    internal static void MapAdminBeta(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/beta").WithMetadata(new AdminEndpoint());

        group.MapGet("/summary", async (IBetaAccessStore store, AccountLimitsOptions accountLimits, TimeProvider time, CancellationToken ct) =>
        {
            var limits = await store.GetLimitsAsync(ct);
            var usage = await store.GetUsageAsync(time.GetUtcNow(), ct);
            return Results.Ok(new SummaryDto(limits.MaxActiveAccounts, limits.MaxStorageBytes, limits.EmergencyStop, limits.UpdatedUtc,
                usage.ActiveAccounts, usage.PendingInvites, usage.UsedInvites, usage.ExpiredInvites, usage.RevokedInvites, usage.StorageBytes,
                usage.VerifiedAccounts, usage.UnverifiedAccounts, accountLimits.MaxUnverifiedAccounts,
                CapacityThresholds.Evaluate(usage.ActiveAccounts, limits.MaxActiveAccounts).ToString().ToLowerInvariant(),
                CapacityThresholds.Evaluate(usage.StorageBytes, limits.MaxStorageBytes).ToString().ToLowerInvariant()));
        }).RequireAdmin(AdminPermission.CustomerSupportRead);

        group.MapGet("/storage-reconciliation", async (HttpContext http, CancellationToken ct) =>
        {
            var reconciliation = http.RequestServices.GetService<ICloudStorageReconciliation>();
            if (reconciliation is null) return AdminHttpSecurity.Error(503, "reconciliation-unavailable");
            CloudStorageReconciliation result;
            try { result = await reconciliation.CheckAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { return AdminHttpSecurity.Error(503, "reconciliation-unavailable"); }
            return Results.Ok(new ReconciliationDto(result.Status switch { CloudStorageReconciliationStatus.InSync => "in-sync", CloudStorageReconciliationStatus.Drift => "drift", _ => "unstable" }, result.CounterBytes, result.ActualBytes, result.DifferenceBytes,
                result.Status == CloudStorageReconciliationStatus.Drift ? "Executar --recount-storage com o Server parado (docs/operations)." : null));
        }).RequireAdmin(AdminPermission.CustomerSupportRead).RequireRateLimiting("admin-diagnostics");

        group.MapGet("/invites", async (int? offset, int? limit, IBetaAccessStore store, TimeProvider time, CancellationToken ct) =>
        {
            if ((offset ?? 0) is < 0 or > 100_000 || (limit ?? 50) is < 1 or > 100) return AdminHttpSecurity.Error(400, "invalid-pagination");
            var items = await store.ListInvitesAsync(offset ?? 0, limit ?? 50, time.GetUtcNow(), ct);
            return Results.Ok(items.Select(InviteDto.From));
        }).RequireAdmin(AdminPermission.CustomerSupportRead);

        group.MapPost("/invites", async (CreateInviteRequest request, HttpContext http, BetaInviteService invites, TimeProvider time, CancellationToken ct) =>
        {
            if (!TryInviteId(http, out var inviteId) || !TryDelivery(request.Delivery, out var delivery)) return AdminHttpSecurity.Error(400, "invalid-request");
            var creation = await invites.CreateAsync(inviteId, request.Label, request.Email, delivery, Actor(http, time), null, ct);
            return Created(creation);
        }).RequireAdmin(AdminPermission.CustomerSupportOperate);

        group.MapPost("/invites/{id:guid}/revoke", async (Guid id, HttpContext http, BetaInviteService invites, TimeProvider time, CancellationToken ct) =>
            await invites.RevokeAsync(id, Actor(http, time), ct) ? Results.NoContent() : AdminHttpSecurity.Error(409, "invite-not-pending"))
            .RequireAdmin(AdminPermission.CustomerSupportOperate);

        group.MapPost("/invites/{id:guid}/resend", async (Guid id, CreateInviteRequest request, HttpContext http, IBetaAccessStore store,
            BetaInviteService invites, TimeProvider time, CancellationToken ct) =>
        {
            if (!TryInviteId(http, out var newId) || newId == id || !TryDelivery(request.Delivery, out var delivery)) return AdminHttpSecurity.Error(400, "invalid-request");
            var actor = Actor(http, time);
            var previous = await store.FindInviteAsync(id, actor.Now, ct);
            if (previous is null) return AdminHttpSecurity.Error(404, "invite-not-found");
            var creation = await invites.CreateAsync(newId, previous.Label, request.Email, delivery, actor, id, ct);
            return Created(creation);
        }).RequireAdmin(AdminPermission.CustomerSupportOperate);

        group.MapPut("/limits", async (LimitsRequest request, HttpContext http, IBetaAccessStore store, IBetaAccessGate gate, TimeProvider time, CancellationToken ct) =>
        {
            if (request.MaxActiveAccounts is < 1 or > BetaCapacityLimits.MaximumActiveAccounts
                || request.MaxStorageBytes is <= 0 or > BetaCapacityLimits.MaximumStorageBytes)
                return AdminHttpSecurity.Error(400, "invalid-limits");
            var updated = await store.UpdateLimitsAsync(request.MaxActiveAccounts, request.MaxStorageBytes, Actor(http, time), ct);
            gate.Invalidate();
            return updated ? Results.NoContent() : AdminHttpSecurity.Error(503, "beta-settings-unavailable");
        }).RequireAdmin(AdminPermission.CustomerSupportOperate, recentMfa: true);

        group.MapPost("/emergency-stop", async (EmergencyStopRequest request, HttpContext http, IBetaAccessStore store, IBetaAccessGate gate, TimeProvider time, CancellationToken ct) =>
        {
            var updated = await store.SetEmergencyStopAsync(request.Active, Actor(http, time), ct);
            gate.Invalidate();
            return updated ? Results.NoContent() : AdminHttpSecurity.Error(503, "beta-settings-unavailable");
        }).RequireAdmin(AdminPermission.CustomerSupportOperate, recentMfa: true);

        group.MapGet("/audit", async (int? offset, int? limit, IBetaAccessStore store, CancellationToken ct) =>
        {
            if ((offset ?? 0) is < 0 or > 100_000 || (limit ?? 50) is < 1 or > 100) return AdminHttpSecurity.Error(400, "invalid-pagination");
            return Results.Ok(await store.ReadAuditAsync(offset ?? 0, limit ?? 50, ct));
        }).RequireAdmin(AdminPermission.AuditRead);

    }

    private static AdminActionContext Actor(HttpContext http, TimeProvider time) =>
        new(AdminHttpSecurity.Session(http)!.AdministratorId, Guid.NewGuid(), time.GetUtcNow());

    private static bool TryInviteId(HttpContext http, out Guid id)
    {
        id = Guid.Empty;
        return http.Request.Headers["Idempotency-Key"].Count == 1 && Guid.TryParse(http.Request.Headers["Idempotency-Key"], out id) && id != Guid.Empty;
    }

    private static bool TryDelivery(string? value, out InviteDelivery delivery)
    {
        delivery = value == "link" ? InviteDelivery.Link : InviteDelivery.Email;
        return value is null or "email" or "link";
    }

    private static IResult Created(InviteCreation creation) => creation.Outcome switch
    {
        InviteCreateOutcome.Created => Results.Json(new CreatedDto(creation.InviteId, false, creation.Link), statusCode: StatusCodes.Status201Created),
        InviteCreateOutcome.AlreadyExists => Results.Ok(new CreatedDto(creation.InviteId, true, null)),
        InviteCreateOutcome.AccountCeilingReached => AdminHttpSecurity.Error(409, "account-ceiling-reached"),
        InviteCreateOutcome.EmergencyStop => AdminHttpSecurity.Error(409, "registration-stopped"),
        InviteCreateOutcome.NotReplaceable => AdminHttpSecurity.Error(409, "invite-not-replaceable"),
        _ => AdminHttpSecurity.Error(503, "email-queue-full")
    };

    private sealed record CreateInviteRequest(string? Email, string? Label, string? Delivery);
    private sealed record LimitsRequest(int MaxActiveAccounts, long MaxStorageBytes);
    private sealed record ReconciliationDto(string Status, long? CounterBytes, long ActualBytes, long DifferenceBytes, string? Action);
    private sealed record EmergencyStopRequest(bool Active);
    private sealed record RenewDemoRequest(DateTimeOffset ExpectedExpiresUtc);
    private sealed record CreatedDto(Guid InviteId, bool Replayed, string? Link);
    private sealed record SummaryDto(int MaxActiveAccounts, long MaxStorageBytes, bool EmergencyStop, DateTimeOffset LimitsUpdatedUtc,
        int ActiveAccounts, int PendingInvites, int UsedInvites, int ExpiredInvites, int RevokedInvites, long StorageBytes,
        int VerifiedAccounts, int UnverifiedAccounts, int MaxUnverifiedAccounts, string AccountsCapacity, string StorageCapacity);
    private sealed record InviteDto(Guid InviteId, string? Label, DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc, DateTimeOffset? UsedUtc,
        DateTimeOffset? RevokedUtc, Guid? UsedByAccountId, string Status)
    {
        public static InviteDto From(InviteSummary i) => new(i.InviteId, i.Label, i.CreatedUtc, i.ExpiresUtc, i.UsedUtc, i.RevokedUtc,
            i.UsedByAccountId, i.Status.ToString().ToLowerInvariant());
    }
}
