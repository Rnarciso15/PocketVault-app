// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO.Compression;
using Microsoft.AspNetCore.ResponseCompression;

namespace PocketVault.Web.Hosting;

internal static class ReplicaCompressionExtensions
{
    /// <summary>A rota que leva o texto cifrado do cofre. É a única resposta dinâmica com tamanho que justifique comprimir.</summary>
    public const string ReplicaPath = "/api/vault/replica";

    /// <summary>
    /// Brotli e gzip para a réplica. O corpo é texto cifrado em base64url: comprime só o excesso do base64 (cerca de 29 %,
    /// medido em <c>scripts/web-measure.ps1</c>), mas num telemóvel isso é um terço menos a descarregar.
    /// </summary>
    /// <remarks>
    /// Comprimir por HTTPS é o que a família BREACH explora quando uma resposta mistura um segredo com texto que o
    /// atacante escolhe. Esta não o faz: o corpo é o mesmo ficheiro para toda a gente autorizada, não reflete nada do
    /// pedido e não leva tokens nem cookies. Por isso se liga só nesta rota e nunca ao site inteiro (o
    /// <c>/api/auth/antiforgery</c> devolve um token e fica fora).
    /// </remarks>
    public static IServiceCollection AddReplicaResponseCompression(this IServiceCollection services)
    {
        // O nível por omissão (Fastest) só chegava a 93 % em gzip: base64 tem 6 bits de informação em cada 8, e é o
        // codificador de entropia que os recupera, não a procura de repetições. Optimal chega perto do limite.
        services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Optimal);
        services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Optimal);
        return services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ["application/json"];
        });
    }

    public static IApplicationBuilder UseReplicaResponseCompression(this IApplicationBuilder app) =>
        app.UseWhen(
            context => IsReplicaPath(context.Request.Path),
            branch => branch.UseResponseCompression());

    private static bool IsReplicaPath(PathString path)
    {
        if (path.Equals(ReplicaPath, StringComparison.OrdinalIgnoreCase)) return true;
        var segments = path.Value?.Split('/');
        return segments is { Length: 5 }
            && string.Equals(segments[1], "api", StringComparison.OrdinalIgnoreCase)
            && string.Equals(segments[2], "vaults", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(segments[3], out var vaultId) && vaultId != Guid.Empty
            && string.Equals(segments[4], "replica", StringComparison.OrdinalIgnoreCase);
    }
}
