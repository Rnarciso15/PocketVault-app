// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Auth;

internal sealed class ExtensionBearerEndpoint;
internal sealed class ExtensionEntryWriteEndpoint;

internal static class ExtensionAuthorizationEndpoints
{
    private const int MaximumOAuthRequestBytes = 16 * 1024;
    private const string OAuthTimeoutPolicy = "extension-oauth";
    // Toda a sessão Web nasce de um segundo fator (autenticador, código de recuperação ou passkey).
    private static readonly TimeSpan RecentSignIn = TimeSpan.FromMinutes(5);

    public static void AddExtensionOAuthRateLimits(this RateLimiterOptions options)
    {
        static RateLimitPartition<string> PerRemoteAddress(HttpContext context) =>
            RateLimitPartition.GetFixedWindowLimiter(
                GetAddressShard(context.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });

        options.AddPolicy("extension-oauth-token", PerRemoteAddress);
        options.AddPolicy("extension-oauth-revoke", PerRemoteAddress);
    }

    private static string GetAddressShard(IPAddress? address)
    {
        // Bound partition cardinality even when an upstream host does not provide a remote IP.
        // Collisions only share a conservative bucket; client-supplied forwarding headers are ignored.
        if (address is null) return "unattributed";
        var hash = 2166136261u;
        foreach (var value in address.GetAddressBytes()) hash = (hash ^ value) * 16777619u;
        return $"address-shard:{hash & 255}";
    }

    public static void UseExtensionOAuthRequestBoundary(this WebApplication app) => app.Use(async (context, next) =>
    {
        var tokenRequest = context.Request.Path.Equals("/connect/token", StringComparison.OrdinalIgnoreCase);
        var revokeRequest = context.Request.Path.Equals("/connect/revoke", StringComparison.OrdinalIgnoreCase);
        if (!HttpMethods.IsPost(context.Request.Method) || (!tokenRequest && !revokeRequest))
        {
            await next();
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (context.Request.ContentLength is > MaximumOAuthRequestBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        // Keep the small OAuth credentials in memory while checking chunked bodies; never buffer them to disk.
        context.Request.EnableBuffering(MaximumOAuthRequestBytes + 1, MaximumOAuthRequestBytes + 1);
        var buffer = new byte[4096];
        try
        {
            var total = 0;
            while (true)
            {
                var remaining = MaximumOAuthRequestBytes + 1 - total;
                var read = await context.Request.Body.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), context.RequestAborted);
                if (read == 0) break;
                total += read;
                if (total > MaximumOAuthRequestBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }
            }
            context.Request.Body.Position = 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }

        await next();
    });

    public static void MapExtensionAuthorization(this WebApplication app, ExtensionAuthOptions options)
    {
        if (!options.IsValid()) return;
        app.UseExtensionOAuthRequestBoundary();
        app.MapGet("/connect/authorize", AuthorizeAsync).RequireRateLimiting("auth");
        app.MapPost("/connect/authorize/authenticate", AuthenticateAsync).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
        app.MapPost("/connect/authorize/consent", ConsentAsync).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
        app.MapGet("/connect/authorized-apps", AuthorizedAppsAsync).RequireRateLimiting("auth");
        app.MapPost("/connect/authorized-apps/authenticate", AuthorizedAppsAuthenticateAsync).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
        app.MapPost("/connect/authorized-apps/revoke", RevokeGrantAsync).RequirePocketVaultAntiforgery().RequireRateLimiting("auth");
        app.MapPost("/connect/token", TokenAsync).RequireCors("extension")
            .RequireRateLimiting("extension-oauth-token").WithRequestTimeout(OAuthTimeoutPolicy);
        app.MapPost("/connect/revoke", RevokeAsync).RequireCors("extension")
            .RequireRateLimiting("extension-oauth-revoke").WithRequestTimeout(OAuthTimeoutPolicy);
        app.MapGet("/api/account/vaults", ListVaultsAsync).WithMetadata(new ExtensionBearerEndpoint()).RequireCors("extension").RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapGet("/api/vaults/{vaultId:guid}/header", ReadHeaderAsync).WithMetadata(new ExtensionBearerEndpoint()).RequireCors("extension").RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapGet("/api/vaults/{vaultId:guid}/entries", ReadEntriesAsync).WithMetadata(new ExtensionBearerEndpoint()).RequireCors("extension").RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext context, ExtensionAuthorizationService service, IAntiforgery antiforgery, CancellationToken ct)
    {
        var q = context.Request.Query;
        var options=service.Options;
        var client=q["client_id"].ToString(); var redirect=q["redirect_uri"].ToString(); var state=q["state"].ToString();
        var scope=q["scope"].ToString(); var challenge=q["code_challenge"].ToString();
        if (client != options.ClientId || !options.RedirectUris.Contains(redirect,StringComparer.Ordinal) || q["response_type"]!="code" ||
            !options.AllowsScope(scope) || !options.Scopes.Contains(scope, StringComparer.Ordinal) || state.Length is < 8 or > 256 || challenge.Length!=43 ||
            !IsValidChallenge(challenge) || q["code_challenge_method"]!="S256") return Results.BadRequest();
        // I1 (2026-11-18): a conta vem sempre de uma sessão Web (cookie); o TOTP é o segundo fator dessa conta, nunca a escolha da conta.
        if (!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid sessionAccount)
            return Results.Redirect("/login?returnUrl=" + Uri.EscapeDataString(context.Request.Path + context.Request.QueryString));
        var id=await service.StartAsync(new ExtensionAuthorizationRequest(client,redirect,state,challenge,scope),ct);
        context.Response.Headers.CacheControl="no-store";
        // Logo a seguir ao login o segundo fator acabou de ser provado; o consentimento continua a ser pedido.
        if (context.Items[WebAuthKeys.SessionCreatedUtc] is DateTimeOffset signedIn && DateTimeOffset.UtcNow - signedIn < RecentSignIn)
            return await ContinueAuthenticatedAsync(id, sessionAccount, context, service, antiforgery, ct);
        var tokens=antiforgery.GetAndStoreTokens(context);
        return Html(FormPage("Confirmar acesso", "Introduza o código do autenticador para continuar.", "/connect/authorize/authenticate", id, tokens.RequestToken!, "code", "Continuar"));
    }

    private static async Task<IResult> AuthenticateAsync([FromForm] Guid transactionId,[FromForm] string? code, HttpContext context,
        ExtensionAuthorizationService service, TotpAccountService totp, TotpOriginGuard originGuard, IAntiforgery antiforgery,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid sessionAccount) return Results.Unauthorized();
        var transaction=await service.GetAsync(transactionId,ct);
        if(transaction is null || transaction.AccountId is not null || transaction.ClientId!=service.Options.ClientId) return Results.BadRequest();
        var result=await VerifySecondFactorAsync(context,sessionAccount,code,totp,originGuard,ct);
        if(!result.Accepted || result.AccountId is null) return Html(FormPage("Acesso não autorizado", "Código inválido. Tente novamente.", "/connect/authorize/authenticate", transactionId, antiforgery.GetAndStoreTokens(context).RequestToken!, "code", "Continuar"),401);
        return await ContinueAuthenticatedAsync(transactionId,result.AccountId.Value,context,service,antiforgery,ct);
    }

    /// <summary>Depois do segundo fator: consentimento, ou o código de volta à extensão se já houver consentimento.</summary>
    private static async Task<IResult> ContinueAuthenticatedAsync(Guid transactionId,Guid accountId,HttpContext context,
        ExtensionAuthorizationService service,IAntiforgery antiforgery,CancellationToken ct)
    {
        if(!await service.AuthenticateAsync(transactionId,accountId,ct)) return Results.BadRequest();
        var transaction=await service.GetAsync(transactionId,ct);
        if(transaction is null) return Results.BadRequest();
        if(!transaction.ConsentRequired)
        {
            var issued=await service.IssueCodeAsync(transactionId,ct);
            return issued is null ? Results.BadRequest() : RedirectWithCode(transaction,issued);
        }
        var tokens=antiforgery.GetAndStoreTokens(context);
        return Html(ConsentPage(transaction,tokens.RequestToken!));
    }

    private static async Task<IResult> ConsentAsync([FromForm] Guid transactionId,[FromForm] string? decision,HttpContext context,
        ExtensionAuthorizationService service, IAntiforgery antiforgery,CancellationToken ct)
    {
        var transaction=await service.GetAsync(transactionId,ct);
        if(transaction is null || transaction.ClientId!=service.Options.ClientId || transaction.AccountId is null || !transaction.ConsentRequired) return Results.BadRequest();
        context.Response.Headers.CacheControl="no-store";
        if(decision!="allow")
        {
            await service.ConsentAsync(transactionId,false,ct);
            return Results.Redirect(transaction.RedirectUri+"?error=access_denied&state="+Uri.EscapeDataString(transaction.State));
        }
        var result=await service.ConsentAsync(transactionId,true,ct);
        if(!result.Success || result.Code is null) return Results.BadRequest();
        context.Response.Headers.CacheControl="no-store";
        return RedirectWithCode(transaction,result.Code);
    }

    private static async Task<IResult> TokenAsync(HttpContext context,ExtensionAuthorizationService service,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var request = await ReadTokenRequestAsync(context, ct);
        if (request is null) return Results.BadRequest();
        if(string.IsNullOrEmpty(request.GrantType) || string.IsNullOrEmpty(request.ClientId) || string.IsNullOrEmpty(request.RedirectUri) || string.IsNullOrEmpty(request.Code) || string.IsNullOrEmpty(request.CodeVerifier) || request.GrantType!="authorization_code" || request.ClientId!=service.Options.ClientId || !service.Options.RedirectUris.Contains(request.RedirectUri,StringComparer.Ordinal)) return Results.BadRequest();
        var token=await service.ExchangeAsync(request.Code,request.ClientId,request.RedirectUri,request.CodeVerifier,ct);
        if (token is null) return Results.BadRequest();
        var resolved = await context.RequestServices.GetRequiredService<IExtensionAuthStore>().ResolveTokenAsync(token.Token, ct);
        if (resolved is null || !service.Options.AllowsScope(resolved.Scope)) return Results.BadRequest();
        return Results.Json(new { access_token=token.Token,token_type="Bearer",
            expires_in=(int)Math.Max(1, (token.ExpiresUtc-DateTimeOffset.UtcNow).TotalSeconds),scope=resolved.Scope });
    }

    private static async Task<IResult> RevokeAsync(HttpContext context,IExtensionAuthStore store,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var token = await ReadRevokeTokenAsync(context, ct);
        if (string.IsNullOrEmpty(token)) return Results.BadRequest();
        await store.RevokeTokenAsync(token,ct);
        return Results.NoContent();
    }

    private static async Task<TokenRequest?> ReadTokenRequestAsync(HttpContext context, CancellationToken ct)
    {
        if (context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync(ct);
            if (!TrySingle(form, "grant_type", out var grantType) || !TrySingle(form, "code", out var code)
                || !TrySingle(form, "redirect_uri", out var redirectUri) || !TrySingle(form, "client_id", out var clientId)
                || !TrySingle(form, "code_verifier", out var codeVerifier)) return null;
            return new TokenRequest(grantType, code, redirectUri, clientId, codeVerifier);
        }

        if (context.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        try { return await context.Request.ReadFromJsonAsync<TokenRequest>(cancellationToken: ct); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static async Task<string?> ReadRevokeTokenAsync(HttpContext context, CancellationToken ct)
    {
        if (context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync(ct);
            return TrySingle(form, "token", out var token) ? token : null;
        }
        if (context.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        try { return (await context.Request.ReadFromJsonAsync<RevokeRequest>(cancellationToken: ct))?.Token; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static bool TrySingle(IFormCollection form, string key, out string value)
    {
        var values = form[key];
        value = values.Count == 1 ? values[0] ?? string.Empty : string.Empty;
        return values.Count == 1;
    }

    /// <summary>
    /// Segundo fator da conta da sessão Web: primeiro as falhas por origem+conta, só depois o contador da própria conta. A conta
    /// nunca é escolhida pelo TOTP (I1). <c>Accepted</c> só com a conta da sessão.
    /// </summary>
    private static async Task<ExtensionAuthResult> VerifySecondFactorAsync(HttpContext context,Guid accountId,string? code,
        TotpAccountService totp,TotpOriginGuard originGuard,CancellationToken ct)
    {
        var origin=ClientOrigin.Key(context);
        if(originGuard.IsBlocked(origin,accountId)) return new ExtensionAuthResult(false,null,true);
        var result=await totp.AuthenticateSessionAccountAsync(accountId,code,ct);
        if(result.Outcome==TotpSignInOutcome.Signed && result.AccountId==accountId) { originGuard.Reset(origin,accountId); return new ExtensionAuthResult(true,accountId,false); }
        if(result.Outcome!=TotpSignInOutcome.Locked) originGuard.RecordFailure(origin,accountId);
        return new ExtensionAuthResult(false,null,result.Outcome==TotpSignInOutcome.Locked);
    }

    private static IResult AuthorizedAppsAsync(HttpContext context,IAntiforgery antiforgery)
    {
        if(!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid)
            return Results.Redirect("/login?returnUrl="+Uri.EscapeDataString(context.Request.Path+context.Request.QueryString));
        context.Response.Headers.CacheControl="no-store"; var token=antiforgery.GetAndStoreTokens(context).RequestToken!; return Html(ManagementAuthPage(token)); }

    private static async Task<IResult> AuthorizedAppsAuthenticateAsync([FromForm] string? code,HttpContext context,ExtensionAuthorizationService service,TotpAccountService totp,TotpOriginGuard originGuard,IAccountIdentityStore identities,IAntiforgery antiforgery,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(!WebAuthKeys.IsWebCookie(context) || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid sessionAccount) return Results.Unauthorized();
        var result=await VerifySecondFactorAsync(context,sessionAccount,code,totp,originGuard,ct);
        if(!result.Accepted || result.AccountId is null) return Html(ManagementAuthPage(antiforgery.GetAndStoreTokens(context).RequestToken!),401);
        if(!await identities.HasCurrentEmailProofAsync(result.AccountId.Value,ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var grants=await service.ListGrantsAsync(result.AccountId.Value,ct); var tokens=antiforgery.GetAndStoreTokens(context);
        var forms=new System.Text.StringBuilder();
        foreach(var grant in grants)
        {
            var id=await service.StartManagementTransactionAsync(result.AccountId.Value,grant.GrantId,ct);
            forms.Append($"<li>{E(grant.ClientId)} — {E(grant.Scope)} <form method=\"post\" action=\"/connect/authorized-apps/revoke\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"{E(tokens.RequestToken!)}\"><input type=\"hidden\" name=\"transactionId\" value=\"{id:D}\"><input type=\"hidden\" name=\"grantId\" value=\"{grant.GrantId:D}\"><button>Revogar</button></form></li>");
        }
        return Html($"<!doctype html><html lang=\"pt-PT\"><meta charset=\"utf-8\"><title>Aplicações autorizadas</title><h1>Aplicações autorizadas</h1><ul>{forms}</ul></html>");
    }

    private static async Task<IResult> RevokeGrantAsync([FromForm] Guid transactionId,[FromForm] Guid grantId,HttpContext context,ExtensionAuthorizationService service,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var transaction=await service.GetAsync(transactionId,ct);
        if(transaction is null || transaction.ClientId!="__management__" || transaction.State!=grantId.ToString("D")) return Results.BadRequest();
        if(transaction.AccountId is null || !await service.ConsumeManagementTransactionAsync(transactionId,transaction.AccountId.Value,grantId,ct)) return Results.BadRequest();
        await service.RevokeGrantAsync(grantId,transaction.AccountId.Value,ct);
        return Results.Redirect("/connect/authorized-apps");
    }

    private static async Task<IResult> ListVaultsAsync(HttpContext context,IExtensionAuthStore store,VaultAuthorizationService authorization,CloudEntitlementService entitlements,CancellationToken ct)
    { context.Response.Headers.CacheControl="no-store"; var denial=await CloudAccessAuthorization.RequireExtensionAccountAsync(context,authorization,entitlements,ct); if(denial is not null) return denial; var accountId=(Guid)context.Items[WebAuthKeys.ValidatedExtensionAccountId]!; return Results.Json(new { vaults=await store.ListVaultsAsync(accountId,ct) }); }

    private static async Task<IResult> ReadHeaderAsync(Guid vaultId,HttpContext context,VaultAuthorizationService auth,CloudEntitlementService entitlements,IVaultHeaderStore headers,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store"; var denial=await CloudAccessAuthorization.RequireExtensionVaultAsync(context,vaultId,auth,entitlements,ct); if(denial is not null) return denial;
        var header=await headers.GetAsync(vaultId,ct); return header is null ? Results.NotFound() : Results.Json(EncryptedReplicaDocument.ToResponse(header));
    }

    private static async Task<IResult> ReadEntriesAsync(Guid vaultId, string? after, int? limit, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore records, CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var denial=await CloudAccessAuthorization.RequireExtensionVaultAsync(context,vaultId,authorization,entitlements,ct);
        if(denial is not null) return denial;
        if(vaultId==Guid.Empty) return Results.BadRequest();
        Guid? cursor=null;
        if(after is not null && (!Guid.TryParseExact(after,"D",out var parsed) || parsed==Guid.Empty || parsed.ToString("D")!=after)) return Results.BadRequest();
        if(after is not null) cursor=Guid.ParseExact(after,"D");
        // An encrypted entry may occupy just over 1 MiB.  Base64url expands that value, so a
        // one-entry page is the only shape that keeps this browser-facing endpoint bounded.
        // The cursor still permits the extension to enumerate a vault without accumulating it.
        var pageLimit=limit ?? 1;
        if(pageLimit != 1) return Results.BadRequest();
        if(cursor is Guid existing && !await records.CursorExistsAsync(vaultId,EncryptedVaultRecordType.VaultEntry,existing,ct)) return Results.BadRequest();
        var page=await records.ListPageAsync(vaultId,EncryptedVaultRecordType.VaultEntry,cursor,pageLimit,ct);
        var response=page.Records.Where(record=>record.Envelope is not null).Select(record=>new ExtensionEntryResponse(
            record.RecordId, Convert.ToBase64String(record.Envelope!).TrimEnd('=').Replace('+','-').Replace('/','_'),
            record.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        return Results.Json(new ExtensionEntryPageResponse(response,page.NextAfter));
    }

    private static IResult RedirectWithCode(ExtensionAuthTransaction transaction,ExtensionCode code) => Results.Redirect(transaction.RedirectUri+"?code="+Uri.EscapeDataString(code.Code)+"&state="+Uri.EscapeDataString(transaction.State));
    private static IResult Html(string html,int status=200)=>Results.Content(html,"text/html; charset=utf-8",statusCode:status);
    private static string E(string value)=>WebUtility.HtmlEncode(value);
    private static bool IsValidChallenge(string value)
    {
        if(value.Length!=43 || value.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))) return false;
        try { var bytes=Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+"="); var canonical=Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_'); return bytes.Length==32 && canonical==value; }
        catch(FormatException) { return false; }
    }
    private static string FormPage(string title,string description,string action,Guid id,string token,string field,string button)=>$"<!doctype html><html lang=\"pt-PT\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>{E(title)}</title><h1>{E(title)}</h1><p>{E(description)}</p><form method=\"post\" action=\"{action}\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"{E(token)}\"><input type=\"hidden\" name=\"transactionId\" value=\"{id:D}\"><label>Código do autenticador <input name=\"{field}\" inputmode=\"numeric\" autocomplete=\"one-time-code\" required></label><button>{E(button)}</button></form></html>";
    private static string ConsentPage(ExtensionAuthTransaction t,string token)=>$"<!doctype html><html lang=\"pt-PT\"><meta charset=\"utf-8\"><title>Autorizar aplicação</title><h1>Autorizar aplicação</h1><p>A aplicação {E(t.ClientId)} pede acesso de leitura aos identificadores, cabeçalho e entradas cifradas dos seus cofres. {(t.Scope == ExtensionAuthOptions.EntryWriteScope ? "Também poderá criar e atualizar entradas de login cifradas, com a sua confirmação na extensão; não poderá apagar entradas nem escrever notas ou documentos." : "")} As entradas só podem ser decifradas no seu browser depois de desbloquear o cofre.</p><form method=\"post\" action=\"/connect/authorize/consent\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"{E(token)}\"><input type=\"hidden\" name=\"transactionId\" value=\"{t.Id:D}\"><button name=\"decision\" value=\"allow\">Autorizar</button><button name=\"decision\" value=\"deny\">Cancelar</button></form></html>";
    private static string ManagementAuthPage(string token)=>$"<!doctype html><html lang=\"pt-PT\"><meta charset=\"utf-8\"><title>Aplicações autorizadas</title><h1>Aplicações autorizadas</h1><p>Introduza o código do autenticador para gerir os acessos.</p><form method=\"post\" action=\"/connect/authorized-apps/authenticate\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"{E(token)}\"><label>Código do autenticador <input name=\"code\" inputmode=\"numeric\" autocomplete=\"one-time-code\" required></label><button>Continuar</button></form></html>";
    public sealed record TokenRequest([property: System.Text.Json.Serialization.JsonPropertyName("grant_type")] string GrantType,
        [property: System.Text.Json.Serialization.JsonPropertyName("code")] string Code,
        [property: System.Text.Json.Serialization.JsonPropertyName("redirect_uri")] string RedirectUri,
        [property: System.Text.Json.Serialization.JsonPropertyName("client_id")] string ClientId,
        [property: System.Text.Json.Serialization.JsonPropertyName("code_verifier")] string CodeVerifier);
    public sealed record RevokeRequest([property: System.Text.Json.Serialization.JsonPropertyName("token")] string Token);
    private sealed record ExtensionEntryResponse(Guid RecordId,string Envelope,string Revision);
    private sealed record ExtensionEntryPageResponse(IReadOnlyList<ExtensionEntryResponse> Entries,Guid? NextAfter);
}
