// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Auth;

internal static class DesktopClientAuthEndpoints
{
    public static void MapDesktopClientAuth(this WebApplication app)
    {
        // O bearer aqui é o token de dispositivo da ligação da conta (não o de sincronização): o middleware resolve-o como tal.
        app.MapPost("/api/auth/desktop/register", RegisterAsync).RequireRateLimiting("auth")
            .WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint());
        app.MapGet("/api/auth/desktop/clients", ListAsync);
        // Sessão Web (cookie + anti-forgery) ou token de dispositivo da conta: o Desktop usa o segundo para retirar o cliente que
        // ficou órfão se o registo falhar a meio (M4). A conta e o dispositivo vêm só do token validado, nunca do pedido.
        app.MapDelete("/api/auth/desktop/clients/{clientId:guid}", RevokeAsync)
            .WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint())
            .RequireWebAntiforgeryOrDesktopAccountBearer().RequireRateLimiting("auth");
    }

    private static async Task<IResult> RegisterAsync(RegisterRequest request, HttpContext context,
        DesktopClientService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        // Conta e dispositivo só do token já validado pelo middleware; email, password e identificadores do corpo não contam.
        if (!WebAuthKeys.IsDesktopAccountBearer(context)
            || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || context.Items[WebAuthKeys.AuthenticatedAccountDeviceId] is not Guid deviceId)
            return Results.Unauthorized();
        var result = await service.RegisterAsync(accountId, deviceId, request.VaultId, request.ClientId, request.DisplayName,
            request.Code, cancellationToken, ClientOrigin.Key(context));
        if (result.Outcome == DesktopClientRegistrationOutcome.Locked)
        {
            context.Response.Headers.RetryAfter = ((int)TotpPolicy.LockDuration.TotalSeconds).ToString();
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }
        if (result.Outcome == DesktopClientRegistrationOutcome.LimitReached)
            return Results.Json(new { error = "device-limit-reached", message = "Esta conta já tem o máximo de dispositivos Desktop ligados. Remove um dispositivo na página da conta e tenta novamente." },
                statusCode: StatusCodes.Status409Conflict);
        // 401 fica reservado à ligação de dispositivo inválida (decidida no middleware); cofre alheio e código errado
        // recebem a mesma recusa neutra para o cliente os distinguir da ligação caducada sem aprender qual dos dois falhou.
        if (result.Outcome != DesktopClientRegistrationOutcome.Registered)
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        return Results.Json(new RegisterResponse(result.Session!.ClientId, result.Token!, result.Session.ExpiresUtc),
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ListAsync(HttpContext context, IDesktopClientStore store,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsWebCookie(context)
            || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
            return Results.Unauthorized();
        return Results.Json(await store.ListAsync(accountId, cancellationToken));
    }

    private static async Task<IResult> RevokeAsync(Guid clientId, HttpContext context, IDesktopClientStore store,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (clientId == Guid.Empty || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
            return Results.Unauthorized();
        bool revoked;
        if (WebAuthKeys.IsDesktopAccountBearer(context))
        {
            if (context.Items[WebAuthKeys.AuthenticatedAccountDeviceId] is not Guid deviceId) return Results.Unauthorized();
            revoked = await store.RevokeForDeviceAsync(accountId, deviceId, clientId, cancellationToken);
        }
        else if (WebAuthKeys.IsWebCookie(context))
            revoked = await store.RevokeAsync(accountId, clientId, cancellationToken);
        else
            return Results.Unauthorized();
        return revoked ? Results.NoContent() : Results.NotFound();
    }

    internal sealed record RegisterRequest(Guid VaultId, Guid ClientId, string? DisplayName, string? Code);
    private sealed record RegisterResponse(Guid ClientId, string Token, DateTimeOffset ExpiresUtc);
}
