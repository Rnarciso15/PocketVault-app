// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

internal static class SecurityHeadersExtensions
{
    /// <summary>A política de conteúdo e os cabeçalhos de proteção, postos em todas as respostas.</summary>
    public static IApplicationBuilder UsePocketVaultSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                var administrative = context.Request.Path.StartsWithSegments("/api/admin")
                    || context.Request.Path.StartsWithSegments("/admin");
                var feedback = context.Request.Path.StartsWithSegments("/feedback") || context.Request.Path.StartsWithSegments("/support")
                    || context.Request.Path.StartsWithSegments("/en/feedback") || context.Request.Path.StartsWithSegments("/en/support");
                var api = context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/connect");
                var passwordRecovery = context.Request.Path.StartsWithSegments("/account/password-recovery")
                    || context.Request.Path.StartsWithSegments("/account/password-reset")
                    || context.Request.Path.StartsWithSegments("/en/account/password-recovery")
                    || context.Request.Path.StartsWithSegments("/en/account/password-reset");
                if (administrative || api || passwordRecovery || context.Request.Path.StartsWithSegments("/account/setup"))
                {
                    var cacheControl = headers.CacheControl.ToString();
                    if (!cacheControl.Split(',').Any(value => value.Trim().Equals("no-store", StringComparison.OrdinalIgnoreCase)))
                        headers.CacheControl = string.IsNullOrWhiteSpace(cacheControl) ? "no-store" : cacheControl + ", no-store";
                }

                // Uma resposta que já se declarou sem qualquer recurso (avatar de família: só bytes de imagem) mantém a política
                // mais estrita; nenhuma outra resposta pode ver a sua política substituída por uma mais fraca.
                headers["Content-Security-Policy"] = headers.ContentSecurityPolicy.ToString() == "default-src 'none'"
                    ? "default-src 'none'; frame-ancestors 'none'; sandbox"
                    : "default-src 'self'; " +
                    "base-uri 'self'; " +
                    "object-src 'none'; " +
                    "frame-ancestors 'none'; " +
                    "form-action 'self'; " +
                    (administrative || feedback ? "script-src 'self'; " : "script-src 'self' 'wasm-unsafe-eval'; ") +
                    "style-src 'self'; " +
                    "img-src 'self'; " +
                    "font-src 'self'; " +
                    "manifest-src 'self'; " +
                    "worker-src 'self'; " +
                    "connect-src 'self';";

                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                // Isolamento de origem (2026-11-18). A página de teste do Stripe (iframe de js.stripe.com) fica fora do COOP; o CORP
                // só afeta carregamentos no-cors: pedidos CORS da extensão e navegações/descargas não são afetados.
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] =
                    "camera=(), microphone=(), geolocation=(), " +
                    "payment=(), usb=(), serial=(), bluetooth=()";

                return Task.CompletedTask;
            });

            await next();
        });
}
