// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Auth.Onboarding;

namespace PocketVault.Web.Administration;

internal static class AdminCustomerEndpoints
{
    internal static void MapAdminCustomers(this WebApplication app)
    {
        app.MapGroup("/api/admin/customers").WithMetadata(new AdminEndpoint())
            .MapGet("/{id:guid}", async (Guid id, IAccountIdentityStore identities, HttpContext context, CancellationToken ct) =>
            {
                if (id == Guid.Empty) return AdminHttpSecurity.Error(400, "invalid-account");
                var identity = await identities.FindByAccountIdAsync(id, ct);
                if (identity is null) return AdminHttpSecurity.Error(404, "account-not-found");
                // Só ids: o email e os restantes dados do cliente nunca vão para o registo. A leitura só prossegue com o registo
                // durável gravado (append-only em admin_auth_audit); sem ele responde 503 e não devolve dados.
                var administrator = AdminHttpSecurity.Session(context)?.AdministratorId;
                var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("PocketVault.AdminHttp");
                try
                {
                    if (administrator is not { } administratorId) return AdminHttpSecurity.Error(401, "admin-authentication-required");
                    await context.RequestServices.GetRequiredService<IAdminIdentityStore>().RecordCustomerReadAsync(administratorId, id, Guid.NewGuid(), ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    logger?.LogWarning(new EventId(4411, "AdminCustomerReadAuditUnavailable"),
                        "The read of customer {Account} by {Administrator} was refused because it could not be audited.", id, administrator);
                    return AdminHttpSecurity.Error(503, "audit-unavailable");
                }
                logger?.LogInformation(new EventId(4410, "AdminCustomerRead"), "Administrator {Administrator} read customer {Account}.", administrator, id);
                var onboarding = context.RequestServices.GetService<IAcademicOnboardingStore>();
                var pending = onboarding is null ? null : await onboarding.ReadAsync(id, ct);
                return Results.Ok(AdminCustomerView.From(identity, pending));
            }).RequireAdmin(AdminPermission.CustomerSupportRead, recentMfa: true);
    }
}

// Projeção explícita: nunca serializar AccountIdentity (inclui hash da password).
internal sealed record AdminCustomerView(Guid AccountId, string? Email, bool EmailVerified, bool HasTotp, bool? OnboardingActivated)
{
    internal static AdminCustomerView From(AccountIdentity identity, StoredAcademicOnboarding? onboarding) =>
        new(identity.AccountId, identity.EmailNormalized, identity.EmailVerified, identity.HasTotp,
            onboarding is null ? null : onboarding.State.ActivatedUtc.HasValue);
}