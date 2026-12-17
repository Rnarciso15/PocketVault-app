// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Auth;

internal static class PasskeyAuthEndpoints
{
    public static void MapPasskeyAuth(this WebApplication app)
    {
        app.MapPost("/api/auth/passkey/register/begin", async (HttpContext context, PasskeyService passkeys, CancellationToken ct) =>
        {
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            var result = await passkeys.BeginRegistrationAsync(accountId, context, ct);
            if (result is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            context.Response.Headers.CacheControl = "no-store";
            return Options(result.ChallengeId, result.OptionsJson);
        }).AddEndpointFilter(HandleStoreUnavailable).RequirePocketVaultAntiforgery().RequireRateLimiting("auth").WithMetadata(new RequestSizeLimitAttribute(256_000));

        app.MapPost("/api/auth/passkey/register/complete", async (PasskeyCeremonyRequest request, HttpContext context, PasskeyService passkeys,
            TotpAccountService totp, AccountRecoveryCodeService recoveryCodes, CancellationToken ct) =>
        {
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
                return Results.Unauthorized();
            if (!context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var sessionToken)) return Results.Unauthorized();
            // Uma sessão sozinha não regista uma passkey; exige uma prova do fator MFA ou um código de recuperação.
            if (!await AccountAuthEndpoints.VerifyExistingFactorAsync(accountId, request.CurrentTotpCode, request.RecoveryCode,
                totp, recoveryCodes, ct)) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(request.CredentialJson) || request.CredentialJson.Length > 256_000 ||
                !await passkeys.CompleteRegistrationAsync(accountId, request.ChallengeId, request.CredentialJson, context, sessionToken, ct))
                return Results.BadRequest();
            context.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).AddEndpointFilter(HandleStoreUnavailable).RequirePocketVaultAntiforgery().RequireRateLimiting("auth").WithMetadata(new RequestSizeLimitAttribute(256_000));

        app.MapPost("/api/auth/login/passkey/begin", async (HttpContext context, PasskeyService passkeys, CancellationToken ct) =>
        {
            try
            {
                var result = await passkeys.BeginAuthenticationAsync(context, ct);
                context.Response.Headers.CacheControl = "no-store";
                return Options(result.ChallengeId, result.OptionsJson);
            }
            catch (InvalidOperationException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        }).AddEndpointFilter(HandleStoreUnavailable).RequirePocketVaultAntiforgery().RequireRateLimiting("auth").WithMetadata(new RequestSizeLimitAttribute(256_000));

        app.MapPost("/api/auth/login/passkey/complete", async (PasskeyCeremonyRequest request, HttpContext context, PasskeyService passkeys, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.CredentialJson) || request.CredentialJson.Length > 256_000)
                return Results.Unauthorized();
            var signedIn = await passkeys.CompleteAuthenticationAsync(request.ChallengeId, request.CredentialJson, context, ct);
            if (signedIn is null) return Results.Unauthorized();
            context.Response.Cookies.Append(WebAuthKeys.SessionCookie, signedIn.Value.Token, WebAuthKeys.SessionCookieOptions(signedIn.Value.Session.ExpiresUtc));
            context.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).AddEndpointFilter(HandleStoreUnavailable).RequirePocketVaultAntiforgery().RequireRateLimiting("auth").WithMetadata(new RequestSizeLimitAttribute(256_000));
    }

    private static async ValueTask<object?> HandleStoreUnavailable(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try { return await next(context); }
        catch (PasskeyChallengeUnavailableException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }

    private static IResult Options(Guid challengeId, string optionsJson)
    {
        using var document = System.Text.Json.JsonDocument.Parse(optionsJson);
        return Results.Json(new { challengeId, options = document.RootElement.Clone() });
    }
}

internal sealed record PasskeyCeremonyRequest(Guid ChallengeId, string? CredentialJson, string? CurrentTotpCode = null, string? RecoveryCode = null);
