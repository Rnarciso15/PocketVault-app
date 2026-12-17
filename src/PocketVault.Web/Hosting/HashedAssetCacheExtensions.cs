// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using Microsoft.Net.Http.Headers;

namespace PocketVault.Web.Hosting;

internal static partial class HashedAssetCacheExtensions
{
    // O Vite escreve o hash do conteúdo no nome (`vault-Bw0qhncd.js`): um ficheiro com este nome nunca muda, por isso
    // o browser pode guardá-lo para sempre. O `MapStaticAssets` só reconhece o seu próprio formato de impressão digital
    // e servia estes com `no-cache`, ou seja, um pedido condicional por ficheiro em cada abertura do site.
    [GeneratedRegex(@"^/(?:dist/)?assets/[A-Za-z0-9._-]+-[A-Za-z0-9_-]{8}\.(js|css|webp|png)$")]
    private static partial Regex HashedName();

    /// <summary>
    /// Marca como imutáveis os recursos Vite do cliente e da landing com hash no nome. Nada que dependa
    /// de quem pede, e nunca <c>/api</c>, cujas respostas continuam <c>no-store</c>.
    /// </summary>
    public static IApplicationBuilder UseHashedAssetCaching(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsGet(context.Request.Method) && HashedName().IsMatch(context.Request.Path.Value ?? string.Empty))
            {
                context.Response.OnStarting(() =>
                {
                    if (context.Response.StatusCode is StatusCodes.Status200OK or StatusCodes.Status304NotModified)
                        context.Response.Headers[HeaderNames.CacheControl] = "public, max-age=31536000, immutable";
                    return Task.CompletedTask;
                });
            }

            await next();
        });
}
