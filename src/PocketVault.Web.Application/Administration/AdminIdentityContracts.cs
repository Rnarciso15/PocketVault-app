// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Administration;

[Flags]
public enum AdminPermission
{
    AdminRead = 1,
    CommercialDraftEdit = 2,
    CommercialPublish = 4,
    CustomerSupportRead = 8,
    CustomerSupportOperate = 16,
    AuditRead = 32
}

public sealed record AdminSession(
    Guid AdministratorId,
    AdminPermission Permissions,
    DateTimeOffset CreatedUtc,
    DateTimeOffset LastSeenUtc,
    DateTimeOffset ExpiresUtc,
    DateTimeOffset MfaUtc)
{
    public bool HasPermission(AdminPermission permission) =>
        permission != 0 && (Permissions & permission) == permission;

    public bool HasRecentMfa(DateTimeOffset now) =>
        now >= MfaUtc && now - MfaUtc < TimeSpan.FromMinutes(5);
}

public interface IAdminIdentityStore
{
    Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct);
    Task<AdminSession?> ResolveAsync(string token, CancellationToken ct);
    Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct);
    Task RevokeAsync(string token, CancellationToken ct);
    Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct);

    /// <summary>Registo durável (append-only) de que o administrador leu os dados de um cliente; só ids, nunca dados do cliente.</summary>
    /// <exception cref="AdminIdentityUnavailableException">O registo não ficou gravado; a leitura não deve prosseguir.</exception>
    Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct);
}

public sealed class AdminIdentityUnavailableException : Exception
{
    public AdminIdentityUnavailableException() : base("Admin identity persistence is unavailable.") { }
}
