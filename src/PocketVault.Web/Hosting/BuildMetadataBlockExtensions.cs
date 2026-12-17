// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

internal static class BuildMetadataBlockExtensions
{
    /// <summary>
    /// O Vite escreve <c>dist/.vite/manifest.json</c> (lista de módulos, imports e nomes internos do build). O anfitrião lê-o do
    /// disco (<c>ClientAssetManifest</c>) e tem de o publicar, mas nada do que está em <c>dist/.vite</c> é para o browser: o prefixo
    /// <c>/dist</c> é público, pelo que sem esta barreira o ficheiro seria servido a qualquer visitante anónimo.
    /// Decisão pura (testável): qualquer segmento a começar por «.» debaixo de <c>/dist</c> (insensível a maiúsculas).
    /// </summary>
    internal static bool IsBuildMetadata(PathString path)
    {
        if (!path.StartsWithSegments("/dist", StringComparison.OrdinalIgnoreCase, out var remainder)) return false;
        foreach (var segment in (remainder.Value ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (segment.StartsWith('.')) return true;
        return false;
    }

    /// <summary>404 neutro, antes da autenticação, dos ficheiros estáticos e dos endpoints (sem corpo nem pista sobre a existência).</summary>
    public static IApplicationBuilder UseBuildMetadataBlock(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (IsBuildMetadata(context.Request.Path)) { context.Response.StatusCode = StatusCodes.Status404NotFound; return; }
            await next();
        });
}
