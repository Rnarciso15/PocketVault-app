// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http.Headers;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Auth;

internal static class AccountAuthenticationMiddleware
{
    internal sealed class DesktopAccountBearerEndpoint { }

    /// <summary>
    /// Resolve exatamente um esquema. Cookie e bearer juntos são recusados para não haver um
    /// pedido cuja autorização e proteção CSRF dependam de credenciais diferentes.
    /// </summary>
    public static IApplicationBuilder UseAccountAuthentication(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) && IsPublicAsset(context))
            { await next(); return; }
            // A rota local só serve o shell estático; não consulta nem altera sessões de conta.
            if (HttpMethods.IsGet(context.Request.Method)
                && context.Request.Path.Equals("/vault-local", StringComparison.OrdinalIgnoreCase))
            { await next(); return; }
            // A página administrativa é apenas um shell: dados/sessões são resolvidos pela API própria.
            if (context.Request.Path.StartsWithSegments("/api/admin") || context.Request.Path.StartsWithSegments("/admin"))
            { await next(); return; }
            var hasCookie = context.Request.Cookies.TryGetValue(WebAuthKeys.SessionCookie, out var cookie);
            var hasAuthorization = context.Request.Headers.ContainsKey("Authorization");
            if (hasCookie && hasAuthorization)
            {
                await RefuseAsync(context);
                return;
            }

            if (hasAuthorization)
            {
                // Estas duas rotas validam o grant e scope da extensão no próprio endpoint.
                // O bearer da extensão não é uma credencial Desktop nem dá acesso às rotas de sync.
                if (context.GetEndpoint()?.Metadata.GetMetadata<ExtensionBearerEndpoint>() is not null
                    || context.GetEndpoint()?.Metadata.GetMetadata<ExtensionEntryWriteEndpoint>() is not null)
                {
                    if (context.Request.Headers.Authorization.Count == 1
                        && AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization.ToString(), out var extensionHeader)
                        && string.Equals(extensionHeader.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(extensionHeader.Parameter)
                        && !extensionHeader.Parameter.Any(char.IsWhiteSpace))
                    {
                        var extensionStore = context.RequestServices.GetRequiredService<IExtensionAuthStore>();
                        var extension = await extensionStore.ResolveTokenAsync(extensionHeader.Parameter, context.RequestAborted);
                        var extensionOptions = context.RequestServices.GetRequiredService<ExtensionAuthOptions>();
                        var onboarding = context.RequestServices.GetService<PocketVault.Web.Application.Auth.Onboarding.AcademicOnboardingService>();
                        var academicState = extension is null || onboarding is null ? null
                            : await onboarding.ReconcileAsync(extension.AccountId, context.RequestAborted).ConfigureAwait(false);
                        if (extension is not null && extension.ClientId == extensionOptions.ClientId
                            && extension.ExpiresUtc > DateTimeOffset.UtcNow && extensionOptions.AllowsScope(extension.Scope)
                            && extensionOptions.Scopes.Contains(extension.Scope, StringComparer.Ordinal)
                            && (academicState is null || academicState.ActivatedUtc.HasValue)
                            && await HasCurrentEmailProofAsync(context, extension.AccountId).ConfigureAwait(false))
                        {
                            context.Items[WebAuthKeys.ValidatedExtensionAccountId] = extension.AccountId;
                            if (extension.Scope == ExtensionAuthOptions.EntryWriteScope && extensionOptions.AllowsEntryWrites
                                && context.GetEndpoint()?.Metadata.GetMetadata<ExtensionEntryWriteEndpoint>() is not null
                                && context.Request.RouteValues["recordType"]?.ToString() == "entries"
                                && (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method)))
                            {
                                context.Items[WebAuthKeys.ValidatedExtensionEntryWriter] = true;
                                context.Items[WebAuthKeys.AuthenticatedAccountId] = extension.AccountId;
                            }
                        }
                        if (extension is not null
                            && context.GetEndpoint()?.Metadata.GetMetadata<ExtensionEntryWriteEndpoint>() is not null
                            && context.Items[WebAuthKeys.ValidatedExtensionEntryWriter] is not true)
                        {
                            await RefuseAsync(context).ConfigureAwait(false);
                            return;
                        }
                    }
                    if (context.GetEndpoint()?.Metadata.GetMetadata<ExtensionBearerEndpoint>() is not null
                        || context.Items[WebAuthKeys.ValidatedExtensionAccountId] is Guid)
                    {
                        await next();
                        return;
                    }
                }
                if (context.Request.Headers.Authorization.Count != 1
                    || !AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization.ToString(), out var header)
                    || !string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(header.Parameter)
                    || header.Parameter.Any(char.IsWhiteSpace))
                {
                    await RefuseAsync(context);
                    return;
                }

                if (context.GetEndpoint()?.Metadata.GetMetadata<DesktopAccountBearerEndpoint>() is not null)
                {
                    var desktopAuth = context.RequestServices.GetRequiredService<DesktopAccountAuthService>();
                    var device = await desktopAuth.ResolveTokenAsync(header.Parameter, context.RequestAborted).ConfigureAwait(false);
                    if (device is null)
                    {
                        await RefuseAsync(context).ConfigureAwait(false);
                        return;
                    }
                    context.Items[WebAuthKeys.AuthenticatedAccountId] = device.AccountId;
                    context.Items[WebAuthKeys.AuthenticatedAccountDeviceId] = device.DeviceId;
                    context.Items[WebAuthKeys.AuthenticatedAccountDeviceSession] = device;
                    context.Items[WebAuthKeys.AuthenticationScheme] = AccountAuthenticationScheme.DesktopAccountBearer;
                }
                else
                {
                    var store = context.RequestServices.GetRequiredService<IDesktopClientStore>();
                    var session = await store.ResolveAsync(header.Parameter, context.RequestAborted);
                    if (session is null)
                    {
                        await RefuseAsync(context);
                        return;
                    }
                    context.Items[WebAuthKeys.AuthenticatedAccountId] = session.AccountId;
                    context.Items[WebAuthKeys.AuthenticatedVaultId] = session.VaultId;
                    context.Items[WebAuthKeys.AuthenticationScheme] = AccountAuthenticationScheme.DesktopBearer;
                }
            }
            else if (hasCookie)
            {
                var store = context.RequestServices.GetRequiredService<IAuthStore>();
                var session = await store.ResolveSessionAsync(cookie!, context.RequestAborted);
                if (session is not null)
                {
                    context.Items[WebAuthKeys.AuthenticatedAccountId] = session.AccountId;
                    context.Items[WebAuthKeys.AuthenticationScheme] = AccountAuthenticationScheme.WebCookie;
                    context.Items[WebAuthKeys.SessionCreatedUtc] = session.CreatedUtc;
                }
            }

            if (WebAuthKeys.IsWebCookie(context) && HttpMethods.IsGet(context.Request.Method)
                && (context.Request.Path.Equals("/vault", StringComparison.OrdinalIgnoreCase)
                    || context.Request.Path.Equals("/app", StringComparison.OrdinalIgnoreCase)
                    || context.Request.Path.Equals("/account", StringComparison.OrdinalIgnoreCase))
                && context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid setupAccount
                && context.RequestServices.GetService<PocketVault.Web.Application.Auth.Onboarding.AcademicOnboardingService>() is { } setupCoordinator
                && await setupCoordinator.ReconcileAsync(setupAccount, context.RequestAborted).ConfigureAwait(false) is { ActivatedUtc: null })
            {
                context.Response.StatusCode = StatusCodes.Status302Found;
                context.Response.Headers.Location = "/account/setup";
                context.Response.Headers.CacheControl = "no-store";
                return;
            }

            if (context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid accountId
                && !await HasCurrentEmailProofAsync(context, accountId).ConfigureAwait(false)
                && !IsAllowedWithoutEmailProof(context))
            {
                // As páginas públicas (início, entrar, ajuda, legal…) nunca dependem da sessão: uma conta por confirmar
                // não as bloqueia nem devolve um corpo vazio. A sessão fica de fora do pedido e a página abre como anónima.
                if (IsPublicDocument(context))
                {
                    context.Items.Remove(WebAuthKeys.AuthenticatedAccountId);
                    await next();
                    return;
                }
                if (WebAuthKeys.IsWebCookie(context))
                {
                    // Uma página pedida pelo browser (não a API) leva ao ecrã que resolve o assunto, em vez de um 403 em branco.
                    if (IsPageNavigation(context))
                    {
                        context.Response.StatusCode = StatusCodes.Status302Found;
                        context.Response.Headers.Location = "/account/recovery";
                        context.Response.Headers.CacheControl = "no-store";
                        return;
                    }
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.Headers.CacheControl = "no-store";
                    return;
                }
                await RefuseAsync(context).ConfigureAwait(false);
                return;
            }

            if (context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid onboardingAccount
                && context.RequestServices.GetService<PocketVault.Web.Application.Auth.Onboarding.AcademicOnboardingService>() is { } academicCoordinator)
            {
                var progress = await academicCoordinator.ReconcileAsync(onboardingAccount, context.RequestAborted).ConfigureAwait(false);
                if (progress is { ActivatedUtc: null } && !IsAllowedDuringOnboarding(context))
                {
                    if (IsPublicDocument(context))
                    {
                        context.Items.Remove(WebAuthKeys.AuthenticatedAccountId);
                        await next();
                        return;
                    }
                    if (IsPageNavigation(context))
                    {
                        context.Response.StatusCode = StatusCodes.Status302Found;
                        context.Response.Headers.Location = "/account/setup";
                        context.Response.Headers.CacheControl = "no-store";
                        return;
                    }
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.Headers.CacheControl = "no-store";
                    return;
                }
            }

            var isApplicationEntry = context.Request.Path.Equals("/vault", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.Equals("/app", StringComparison.OrdinalIgnoreCase);
            if (HttpMethods.IsGet(context.Request.Method)
                && !hasAuthorization
                && isApplicationEntry
                && !WebAuthKeys.IsWebCookie(context))
            {
                context.Response.StatusCode = StatusCodes.Status302Found;
                context.Response.Headers.Location = "/entrar";
                context.Response.Headers.CacheControl = "no-store";
                return;
            }

            await next();
        });

    private static Task RefuseAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.CacheControl = "no-store";
        return Task.CompletedTask;
    }

    private static Task<bool> HasCurrentEmailProofAsync(HttpContext context, Guid accountId) =>
        RequestEmailProof.HasCurrentAsync(context, accountId, context.RequestAborted);

    /// <summary>Documento (não API) fora das áreas da conta e do cofre: pode abrir-se sem sessão válida.</summary>
    private static bool IsPublicDocument(HttpContext context)
    {
        if (!IsPageNavigation(context)) return false;
        var path = context.Request.Path;
        return !(path.StartsWithSegments("/vault") || path.StartsWithSegments("/app") || path.StartsWithSegments("/account")
            || path.StartsWithSegments("/admin") || path.StartsWithSegments("/api"));
    }

    private static bool IsPageNavigation(HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method) && !context.Request.Path.StartsWithSegments("/api")
        && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedDuringOnboarding(HttpContext context)
    {
        if (!WebAuthKeys.IsWebCookie(context)) return false;
        var path = context.Request.Path;
        return path.StartsWithSegments("/api/auth")
            || path.Equals("/api/account/onboarding", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/account/setup", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/criar-conta", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/entrar", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Estáticos públicos: os nomes sem impressão digital conhecidos e, para as páginas renderizadas com
    /// <c>@Assets[...]</c> (nomes como <c>/css/auth.i3i4zo448w.css</c>), os endpoints do <c>MapStaticAssets</c>. Estes só
    /// são aceites pelo descritor do próprio endpoint estático e por uma lista fechada de extensões de apresentação:
    /// ficheiros sem extensão (<c>LICENSE</c>), <c>.json</c>, <c>.map</c> ou qualquer rota de API/página nunca ficam
    /// públicos por esta via, e nada aqui concede sessão nem prova de email.
    /// </summary>
    private static bool IsPublicAsset(HttpContext context) =>
        IsPublicAsset(context.Request.Path) || IsFingerprintedStaticAsset(context);

    private static readonly HashSet<string> PublicStaticExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".css", ".js", ".mjs", ".wasm", ".png", ".svg", ".webp", ".ico", ".woff", ".woff2", ".webmanifest" };

    private static bool IsFingerprintedStaticAsset(HttpContext context) =>
        IsStaticAssetAllowedWithoutProof(context.Request.Path,
            context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.StaticAssets.StaticAssetDescriptor>() is not null);

    /// <summary>Decisão pura (testável): endpoint estático + extensão de apresentação + fora de /api e /admin.</summary>
    internal static bool IsStaticAssetAllowedWithoutProof(PathString path, bool isStaticAssetEndpoint) =>
        isStaticAssetEndpoint
        && !path.StartsWithSegments("/api") && !path.StartsWithSegments("/admin")
        && PublicStaticExtensions.Contains(Path.GetExtension(path.Value ?? string.Empty));

    private static bool IsPublicAsset(PathString path) =>
        path.StartsWithSegments("/dist") || path.StartsWithSegments("/_framework") || path.StartsWithSegments("/_content")
        || path.StartsWithSegments("/css") || path.StartsWithSegments("/icons") || path.StartsWithSegments("/images")
        || path.Equals("/app.css", StringComparison.OrdinalIgnoreCase) || path.Equals("/tokens.css", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase) || path.Equals("/favicon.png", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/PocketVault.Web.styles.css", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase) || path.Equals("/offline.html", StringComparison.OrdinalIgnoreCase)
        // Módulos WebAssembly estáticos do Argon2id (derivação da chave no browser): sem eles o desbloqueio falha com
        // uma sessão ainda em configuração. Só estes dois ficheiros; nada mais de /security fica público.
        || path.Equals("/security/argon2id/dist/simd.wasm", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/security/argon2id/dist/no-simd.wasm", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedWithoutEmailProof(HttpContext context)
    {
        var path = context.Request.Path;
        return (HttpMethods.IsGet(context.Request.Method)
                && (path.Equals("/api/auth/session", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/account/setup", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/account/onboarding", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/antiforgery", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/login", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/account/recovery", StringComparison.OrdinalIgnoreCase)))
            || (HttpMethods.IsPost(context.Request.Method)
                && (path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/sessions/revoke-others", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/email/verification/resend", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/email/verify", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/email/change/request", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/email/change/confirm", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/auth/legacy/upgrade", StringComparison.OrdinalIgnoreCase)));
    }
}
