// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.ExternalLogin;

namespace PocketVault.Web.Auth;

/// <summary>
/// Entrar com Google (ADR-0111). Ligado só com <c>PocketVault:ExternalLogin:Enabled=true</c>. O fornecedor prova apenas
/// quem é (<c>sub</c>); o segundo fator da conta continua obrigatório: o callback só emite o desafio que o ecrã de entrada já
/// conclui com o TOTP. Nunca cria contas nem liga por coincidência de email; ligar exige sessão e uma prova de fator existente.
/// </summary>
internal static class ExternalLoginEndpoints
{
    private const string CookieName = "__Host-PocketVault-External";
    private const string ProtectorPurpose = "PocketVault.ExternalLogin.v1";

    public static void MapExternalLogin(this WebApplication app)
    {
        app.MapGet("/api/auth/external/providers", async (HttpContext context, IEnumerable<IExternalIdentityProvider> providers,
            IExternalIdentityStore store, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            IReadOnlyList<ExternalProvider> linked = context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid accountId && WebAuthKeys.IsWebCookie(context)
                ? await store.ListAsync(accountId, ct) : [];
            return Results.Json(providers.Where(p => p.IsConfigured).Select(p => new
            {
                provider = ExternalLoginOptions.ProviderName(p.Provider), linked = linked.Contains(p.Provider)
            }));
        }).RequireRateLimiting("auth");

        app.MapPost("/api/auth/external/{provider}/start", async (string provider, ExternalStartRequest request, HttpContext context,
            IEnumerable<IExternalIdentityProvider> providers, IOptions<ExternalLoginOptions> options, IDataProtectionProvider protection,
            TimeProvider time, TotpAccountService totp, AccountRecoveryCodeService recoveryCodes, CancellationToken ct) =>
        {
            var selected = Select(provider, providers);
            if (selected is null) return Results.NotFound();
            var redirectUri = options.Value.RedirectUri(selected.Provider);
            if (redirectUri is null) return Results.NotFound();
            Guid? accountId = null;
            var purpose = ExternalLoginPurpose.SignIn;
            if (string.Equals(request.Purpose, "link", StringComparison.Ordinal))
            {
                if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid sessionAccount)
                    return Results.Unauthorized();
                // Um novo método de entrada exige a prova de um fator existente, como as passkeys.
                if (!await AccountAuthEndpoints.VerifyExistingFactorAsync(sessionAccount, request.CurrentTotpCode, request.RecoveryCode, totp, recoveryCodes, ct))
                    return Results.Unauthorized();
                purpose = ExternalLoginPurpose.Link;
                accountId = sessionAccount;
            }
            else if (!string.Equals(request.Purpose, "signin", StringComparison.Ordinal)) return Results.BadRequest();

            var transaction = ExternalLoginTransaction.Create(selected.Provider, purpose, accountId, time.GetUtcNow());
            context.Response.Cookies.Append(CookieName,
                Convert.ToBase64String(Protector(protection).Protect(JsonSerializer.SerializeToUtf8Bytes(transaction))),
                new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = ExternalLoginTransaction.Lifetime });
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new
            {
                url = selected.BuildAuthorizationUrl(redirectUri.AbsoluteUri, transaction.State, transaction.Nonce, transaction.CodeChallenge)
            });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");

        app.MapGet("/api/auth/external/{provider}/callback", async (string provider, string? code, string? state, string? error, HttpContext context,
            IEnumerable<IExternalIdentityProvider> providers, IOptions<ExternalLoginOptions> options, IDataProtectionProvider protection, TimeProvider time,
            IExternalIdentityStore store, IAccountIdentityStore identities, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var transaction = ReadTransaction(context, protection, time);
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/" });
            var selected = Select(provider, providers);
            var page = transaction?.Purpose == ExternalLoginPurpose.Link ? "/account" : "/login";
            if (selected is null || transaction is null || transaction.Provider != selected.Provider || error is not null
                || string.IsNullOrEmpty(code) || !transaction.StateMatches(state) || options.Value.RedirectUri(selected.Provider) is not { } redirectUri)
                return Back(page, "failed");

            var subject = await selected.ExchangeForSubjectAsync(code, redirectUri.AbsoluteUri, transaction.CodeVerifier, transaction.Nonce, ct);
            if (subject is null) return Back(page, "failed");
            var now = time.GetUtcNow();

            if (transaction.Purpose == ExternalLoginPurpose.Link)
            {
                if (transaction.AccountId is not { } accountId) return Back(page, "failed");
                var result = await store.LinkAsync(accountId, selected.Provider, subject, now, ct);
                return Back(page, result is ExternalLinkResult.Linked or ExternalLinkResult.AlreadyLinkedToThisAccount ? "linked" : "conflict");
            }

            var owner = await store.FindAccountAsync(selected.Provider, subject, ct);
            // Sem conta ligada: resposta igual a uma falha genérica de entrada, sem criar contas.
            if (owner is not { } ownerId) return Back(page, "unlinked");
            var challenge = await identities.CreateLoginChallengeAsync(ownerId, now, now.AddMinutes(5), ct);
            return challenge is { } id ? Back(page, "challenge:" + id.ToString("D")) : Back(page, "failed");
        }).RequireRateLimiting("auth");

        app.MapPost("/api/auth/external/{provider}/unlink", async (string provider, ExternalStartRequest request, HttpContext context,
            IEnumerable<IExternalIdentityProvider> providers, IExternalIdentityStore store, TotpAccountService totp,
            AccountRecoveryCodeService recoveryCodes, CancellationToken ct) =>
        {
            if (!ExternalLoginOptions.TryParseProvider(provider, out var kind)) return Results.NotFound();
            if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId) return Results.Unauthorized();
            if (!await AccountAuthEndpoints.VerifyExistingFactorAsync(accountId, request.CurrentTotpCode, request.RecoveryCode, totp, recoveryCodes, ct))
                return Results.Unauthorized();
            context.Response.Headers.CacheControl = "no-store";
            return await store.UnlinkAsync(accountId, kind, ct) ? Results.NoContent() : Results.NotFound();
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
    }

    private static IExternalIdentityProvider? Select(string name, IEnumerable<IExternalIdentityProvider> providers) =>
        ExternalLoginOptions.TryParseProvider(name, out var kind) ? providers.FirstOrDefault(p => p.Provider == kind && p.IsConfigured) : null;

    private static IDataProtector Protector(IDataProtectionProvider protection) => protection.CreateProtector(ProtectorPurpose);

    private static ExternalLoginTransaction? ReadTransaction(HttpContext context, IDataProtectionProvider protection, TimeProvider time)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrEmpty(value) || value.Length > 2048) return null;
        try
        {
            var transaction = JsonSerializer.Deserialize<ExternalLoginTransaction>(Protector(protection).Unprotect(Convert.FromBase64String(value)));
            return transaction is not null && transaction.ExpiresUtc > time.GetUtcNow() ? transaction : null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException) { return null; }
    }

    /// <summary>
    /// Volta ao ecrã de origem por <c>meta refresh</c> (e não por 302): o cookie de sessão é SameSite=Strict e uma cadeia de
    /// redirecionamentos iniciada pelo fornecedor chegaria sem ele. O resultado vai no fragmento, que não chega a servidores nem a registos.
    /// </summary>
    private static IResult Back(string page, string outcome)
    {
        var target = WebUtility.HtmlEncode($"{page}#external={outcome}");
        return Results.Content($"<!doctype html><html lang=\"pt-PT\"><head><meta charset=\"utf-8\"><meta name=\"referrer\" content=\"no-referrer\">" +
            $"<meta http-equiv=\"refresh\" content=\"0;url={target}\"><title>PocketVault</title></head><body></body></html>", "text/html; charset=utf-8");
    }
}

internal sealed record ExternalStartRequest(string? Purpose, string? CurrentTotpCode = null, string? RecoveryCode = null);
