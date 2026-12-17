// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Antiforgery;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Auth;

namespace PocketVault.Web.Administration;

internal static class AdminAuthEndpoints
{
    internal static void MapAdminAuth(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/auth").WithMetadata(new AdminEndpoint());
        group.MapGet("/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { requestToken = antiforgery.GetAndStoreTokens(context).RequestToken })).RequireRateLimiting("admin-auth");
        group.MapPost("/login", async (AdminLoginRequest request, HttpContext context, IAdminIdentityStore store, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Login) || request.Login.Length > 128 || request.Password is not { Length: >= 16 and <= 128 }
                || request.Code is not { Length: <= 16 }) return AdminHttpSecurity.Error(401, "invalid-admin-credentials");
            var token = await store.LoginAsync(request.Login, request.Password, request.Code, ct);
            if (token is null) return AdminHttpSecurity.Error(401, "invalid-admin-credentials");
            context.Response.Cookies.Append(AdminHttpSecurity.Cookie, token, AdminHttpSecurity.CookieOptions());
            return Results.Ok(new { authenticated = true });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("admin-auth");
        group.MapGet("/session", (HttpContext context) =>
        {
            var session = AdminHttpSecurity.Session(context);
            return session is null ? AdminHttpSecurity.Error(401, "admin-authentication-required")
                : Results.Ok(new { authenticated = true, administratorId = session.AdministratorId, permissions = session.Permissions,
                    expiresUtc = session.ExpiresUtc, mfaUtc = session.MfaUtc });
        }).RequireAdmin((AdminPermission)0);
        group.MapPost("/step-up", async (AdminStepUpRequest request, HttpContext context, IAdminIdentityStore store, CancellationToken ct) =>
        {
            if (request.Password is not { Length: >= 16 and <= 128 } || request.Code is not { Length: <= 16 }) return AdminHttpSecurity.Error(401, "invalid-admin-credentials");
            return await store.StepUpAsync(context.Request.Cookies[AdminHttpSecurity.Cookie]!, request.Password, request.Code, ct)
                ? Results.Ok(new { verified = true }) : AdminHttpSecurity.Error(401, "invalid-admin-credentials");
        }).RequireAdmin((AdminPermission)0).RequireRateLimiting("admin-auth");
        group.MapPost("/logout", async (HttpContext context, IAdminIdentityStore store, CancellationToken ct) =>
        {
            await store.RevokeAsync(context.Request.Cookies[AdminHttpSecurity.Cookie]!, ct);
            context.Response.Cookies.Delete(AdminHttpSecurity.Cookie, AdminHttpSecurity.CookieOptions());
            return Results.Ok(new { authenticated = false });
        }).RequireAdmin((AdminPermission)0);
    }
}
