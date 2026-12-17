// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Auth;

namespace PocketVault.Web.Hosting;

internal static class TestingEndpoints
{
    /// <summary>Sondas que os testes de integração usam. Só existem no ambiente <c>Testing</c>.</summary>
    public static void MapTestingProbes(this WebApplication app)
    {
        app.MapGet("/api/test/authentication", (HttpContext context) =>
            Results.Json(new { authenticated = context.Items.ContainsKey(WebAuthKeys.AuthenticatedAccountId) }));
        // Qualquer método: o 405 das escritas (PUT/POST) vinha de reexecutar o pedido numa página só GET.
        app.MapMethods("/api/test/unhandled-exception", ["GET", "POST", "PUT", "DELETE"], (HttpContext _) =>
        {
            throw new InvalidOperationException("synthetic-secret-marker; password=synthetic-password-value; vault=synthetic-vault-field");
        });
        app.MapMethods("/api/test/transient-database-failure", ["GET", "POST", "PUT", "DELETE"], (HttpContext _) =>
        {
            throw new TimeoutException("synthetic-secret-marker; Execution Timeout Expired.");
        });
        app.MapGet("/api/test/vaults/{vaultId:guid}/owner", async (Guid vaultId, HttpContext context, VaultAuthorizationService authorization, CancellationToken ct) =>
        {
            if (!WebAuthKeys.TryGetAccountForVault(context, vaultId, out var accountId) ||
                !await authorization.RequiresOwnerAsync(accountId, vaultId, ct)) return Results.NotFound();
            return Results.NoContent();
        });
    }
}
