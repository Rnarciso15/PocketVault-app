// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Security;
using PocketVault.Web.Infrastructure.Security;

namespace PocketVault.Web.Auth;

/// <summary>
/// Verificação opcional de passwords expostas (ADR-0113). Ligada só com <c>PocketVault:Security:PwnedRelayEnabled=true</c>
/// (desligada por omissão: é um pedido de saída para um serviço de terceiros). Só sessão Web + antiforgery; o prefixo vai no
/// corpo (POST) e não no URL, para não aparecer em registos de acesso; nunca é registado; resposta <c>no-store</c>.
/// Falha fechada: qualquer erro do serviço devolve 502 sem corpo (o cliente nunca o lê como «segura»).
/// </summary>
internal static class PwnedRangeEndpoints
{
    public static void MapPwnedRange(this WebApplication app)
    {
        app.MapPost("/api/account/security/pwned-range", async (PwnedRangeRequest request, HttpContext context, IPwnedRangeRelay relay, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid) return Results.Unauthorized();
            if (!PwnedRangeRelay.IsValidPrefix(request?.Prefix)) return Results.BadRequest();
            try { return Results.Text(await relay.GetRangeAsync(request!.Prefix!, ct), "text/plain"); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or TaskCanceledException or OperationCanceledException)
            { return Results.StatusCode(StatusCodes.Status502BadGateway); }
        }).RequirePocketVaultAntiforgery().RequireRateLimiting(AccountRateLimitPolicies.PwnedRangePolicy)
          .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(256));
    }

    internal sealed record PwnedRangeRequest(string? Prefix);
}
