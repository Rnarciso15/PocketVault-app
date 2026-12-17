// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Application.Auth;
using PocketVault.Core.Accounts;

namespace PocketVault.Web.Auth;

internal static class DesktopAccountAuthEndpoints
{
    private const int MaximumRequestBytes = 16 * 1024;

    public static void MapDesktopAccountAuth(this WebApplication app)
    {
        app.MapGet("/connect/desktop/authorize", AuthorizeAsync).RequireRateLimiting("auth");
        app.MapPost("/connect/desktop/authorize/consent", ConsentAsync)
            .RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
        app.MapPost("/connect/desktop/token", ExchangeAsync)
            .RequireRateLimiting("auth").WithMetadata(new RequestSizeLimitAttribute(MaximumRequestBytes));
        app.MapGet("/api/account/desktop/profile", ProfileAsync)
            .RequireRateLimiting(AccountRateLimitPolicies.DesktopProfileReadsPolicy).WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint());
        app.MapDelete("/api/account/desktop/device", RevokeAsync)
            .RequireRateLimiting("auth").WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint());
    }

    private static IResult AuthorizeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = ReadAuthorizationRequest(context.Request.Query);
        if (request is null) return Results.BadRequest();
        if (!WebAuthKeys.IsWebCookie(context))
        {
            var returnPath = context.Request.Path + context.Request.QueryString;
            return Results.Redirect("/login?returnUrl=" + Uri.EscapeDataString(returnPath));
        }
        var token = antiforgery.GetAndStoreTokens(context).RequestToken;
        return token is null ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Html(ConsentPage(request, token));
    }

    private static async Task<IResult> ConsentAsync([FromForm] ConsentRequest form, HttpContext context,
        IAntiforgery antiforgery, DesktopAccountAuthService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsWebCookie(context)
            || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId) return Results.Unauthorized();
        var request = ReadAuthorizationRequest(form.ClientId ?? string.Empty, form.RedirectUri ?? string.Empty,
            form.ResponseType ?? string.Empty, form.State ?? string.Empty, form.Challenge ?? string.Empty,
            form.ChallengeMethod ?? string.Empty, form.Scope ?? string.Empty, form.DeviceId, form.DeviceName);
        if (request is null) return Results.BadRequest();
        if (form.Decision != "allow")
        {
            return Results.Redirect(request.RedirectUri + "?error=access_denied&state=" + Uri.EscapeDataString(request.State));
        }
        if (!context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var webSessionToken)) return Results.Unauthorized();
        var code = await service.IssueCodeAsync(accountId, webSessionToken, request, cancellationToken).ConfigureAwait(false);
        if (code is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        var separator = request.RedirectUri.Contains('?') ? '&' : '?';
        return Results.Redirect(request.RedirectUri + separator + "code=" + Uri.EscapeDataString(code)
            + "&state=" + Uri.EscapeDataString(request.State));
    }

    private static async Task<IResult> ExchangeAsync(HttpContext context, DesktopAccountAuthService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
            return Results.BadRequest();
        if (context.Request.ContentLength is > MaximumRequestBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        TokenRequest? request;
        try { request = await context.Request.ReadFromJsonAsync<TokenRequest>(cancellationToken: cancellationToken).ConfigureAwait(false); }
        catch (System.Text.Json.JsonException) { return Results.BadRequest(); }
        if (request is null || request.GrantType != "authorization_code" || !DesktopAccountProtocol.IsValidScope(request.Scope))
            return Results.BadRequest();
        var token = await service.ExchangeCodeAsync(request.Code, request.ClientId, request.RedirectUri,
            request.State, request.CodeVerifier, request.DeviceId, cancellationToken, request.Scope).ConfigureAwait(false);
        return token is null ? Results.BadRequest() : Results.Json(new
        {
            access_token = token.Value,
            token_type = "Bearer",
            expires_at = token.Session.ExpiresUtc,
            scope = token.Session.Scope,
            device_id = token.Session.DeviceId
        }, statusCode: StatusCodes.Status200OK);
    }

    private static async Task<IResult> ProfileAsync(HttpContext context, IAccountIdentityStore identities,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsDesktopAccountBearer(context)
            || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || context.Items[WebAuthKeys.AuthenticatedAccountDeviceId] is not Guid deviceId
            || context.Items[WebAuthKeys.AuthenticatedAccountDeviceSession] is not DesktopAccountDeviceSession device) return Results.Unauthorized();
        var identity = await identities.FindByAccountIdAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (identity is null) return Results.Unauthorized();
        return Results.Json(new
        {
            accountId,
            email = identity.EmailNormalized,
            emailVerified = identity.EmailVerified,
            displayName = (string?)null,
            deviceName = device.DeviceName,
            createdUtc = device.CreatedUtc,
            expiresUtc = device.ExpiresUtc,
            deviceId,
            canWriteProfilePhoto = DesktopAccountProtocol.AllowsProfilePhotoWrite(device.Scope),
            canShare = DesktopAccountProtocol.AllowsSharing(device.Scope),
            linked = true
        });
    }

    private static async Task<IResult> RevokeAsync(HttpContext context, DesktopAccountAuthService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsDesktopAccountBearer(context)
            || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || context.Items[WebAuthKeys.AuthenticatedAccountDeviceId] is not Guid deviceId) return Results.Unauthorized();
        return await service.RevokeDeviceAsync(accountId, deviceId, cancellationToken).ConfigureAwait(false)
            ? Results.NoContent() : Results.NotFound();
    }

    private static DesktopAccountAuthorizationRequest? ReadAuthorizationRequest(IQueryCollection query) =>
        ReadAuthorizationRequest(query["client_id"].ToString() ?? string.Empty, query["redirect_uri"].ToString() ?? string.Empty,
            query["response_type"].ToString() ?? string.Empty, query["state"].ToString() ?? string.Empty, query["code_challenge"].ToString() ?? string.Empty,
            query["code_challenge_method"].ToString() ?? string.Empty, query["scope"].ToString() ?? string.Empty,
            Guid.TryParse(query["device_id"], out var deviceId) ? deviceId : Guid.Empty,
            query["device_name"].ToString());

    private static DesktopAccountAuthorizationRequest? ReadAuthorizationRequest(string clientId, string redirectUri,
        string responseType, string state, string challenge, string challengeMethod, string scope, Guid deviceId,
        string? deviceName) => clientId == DesktopAccountProtocol.ClientId && responseType == "code"
        && challengeMethod == "S256" && DesktopAccountProtocol.IsValidScope(scope)
        && DesktopAccountProtocol.IsValidRedirectUri(redirectUri)
        && DesktopAccountProtocol.IsValidChallenge(challenge)
        && state is { Length: >= 43 and <= 128 }
        && state.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
        && deviceId != Guid.Empty && !string.IsNullOrWhiteSpace(deviceName)
        && deviceName.Length <= DesktopAccountProtocol.MaximumDeviceNameLength
        && !deviceName.Any(char.IsControl)
        ? new DesktopAccountAuthorizationRequest(clientId, redirectUri, state, challenge, deviceId, deviceName.Trim(), scope)
        : null;

    private static IResult Html(string value) => Results.Content(value, "text/html; charset=utf-8");
    private static string E(string value) => WebUtility.HtmlEncode(value);

    private static string ConsentPage(DesktopAccountAuthorizationRequest request, string token) =>
        "<!doctype html><html lang=\"pt-PT\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Autorizar dispositivo — PocketVault</title>"
        + "<h1>Ligar dispositivo ao PocketVault</h1><p>Confirma que autorizas <strong>" + E(request.DeviceName)
        + "</strong> a consultar o perfil desta conta e o estado desta associação. Por si só, esta credencial não dá acesso a cofres, sincronização ou licenças; ligar a sincronização continua a exigir o código do teu autenticador, pedido no Desktop.</p>"
        + (DesktopAccountProtocol.AllowsProfilePhotoWrite(request.Scope)
            ? "<p>Também poderá consultar, substituir ou remover a fotografia de perfil desta conta. A fotografia é armazenada no serviço e pode ser acedida pelos administradores da base de dados. Este âmbito é opcional e pode ser recusado sem bloquear as restantes funções.</p>"
                            : string.Empty)
        + (DesktopAccountProtocol.AllowsSharing(request.Scope)
                ? "<p>Também poderá enviar, receber, aceitar, recusar e revogar partilhas de credenciais com outras contas, em nome desta conta. O conteúdo partilhado é cifrado no Desktop e o serviço nunca o consegue ler. Este âmbito é opcional e pode ser recusado sem bloquear as restantes funções.</p>"
                : string.Empty)
        + "<p>A autenticação da conta não desbloqueia nem altera o teu cofre local.</p><form method=\"post\" action=\"/connect/desktop/authorize/consent\">"
        + "<input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"" + E(token) + "\">"
        + "<input type=\"hidden\" name=\"clientId\" value=\"" + E(request.ClientId) + "\"><input type=\"hidden\" name=\"redirectUri\" value=\"" + E(request.RedirectUri) + "\">"
        + "<input type=\"hidden\" name=\"responseType\" value=\"code\"><input type=\"hidden\" name=\"state\" value=\"" + E(request.State) + "\">"
        + "<input type=\"hidden\" name=\"challenge\" value=\"" + E(request.Challenge) + "\"><input type=\"hidden\" name=\"challengeMethod\" value=\"S256\">"
        + "<input type=\"hidden\" name=\"scope\" value=\"" + E(request.Scope) + "\"><input type=\"hidden\" name=\"deviceId\" value=\"" + request.DeviceId.ToString("D") + "\">"
        + "<input type=\"hidden\" name=\"deviceName\" value=\"" + E(request.DeviceName) + "\"><button name=\"decision\" value=\"allow\">Autorizar dispositivo</button>"
        + "<button name=\"decision\" value=\"deny\">Cancelar</button></form></html>";

    private sealed record ConsentRequest(string? ClientId, string? RedirectUri, string? ResponseType, string? State,
        string? Challenge, string? ChallengeMethod, string? Scope, Guid DeviceId, string? DeviceName, string? Decision);

    private sealed record TokenRequest(
        [property: System.Text.Json.Serialization.JsonPropertyName("grant_type")] string? GrantType,
        [property: System.Text.Json.Serialization.JsonPropertyName("code")] string? Code,
        [property: System.Text.Json.Serialization.JsonPropertyName("client_id")] string? ClientId,
        [property: System.Text.Json.Serialization.JsonPropertyName("redirect_uri")] string? RedirectUri,
        [property: System.Text.Json.Serialization.JsonPropertyName("state")] string? State,
        [property: System.Text.Json.Serialization.JsonPropertyName("code_verifier")] string? CodeVerifier,
        [property: System.Text.Json.Serialization.JsonPropertyName("device_id")] Guid DeviceId,
        [property: System.Text.Json.Serialization.JsonPropertyName("scope")] string? Scope);
}

