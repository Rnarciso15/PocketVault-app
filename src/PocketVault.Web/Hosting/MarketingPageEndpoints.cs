// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.FileProviders;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.Hosting;

internal static class MarketingPageEndpoints
{
    public static PhysicalFileProvider CreateFileProvider(IWebHostEnvironment environment)
    {
        var publishedPath = Path.Combine(environment.WebRootPath, "marketing");
        if (Directory.Exists(publishedPath))
            return new PhysicalFileProvider(publishedPath);

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            var sourcePath = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "..", "marketing"));
            var builtPath = Path.Combine(sourcePath, "dist");
            if (Directory.Exists(builtPath))
                return new PhysicalFileProvider(builtPath);
            if (Directory.Exists(sourcePath))
                return new PhysicalFileProvider(sourcePath);
        }

        throw new InvalidOperationException("The PocketVault marketing content is missing from the published website.");
    }

    public static IEndpointRouteBuilder MapPocketVaultMarketingPages(
        this IEndpointRouteBuilder endpoints,
        IFileProvider files)
    {
        endpoints.MapGet("/", (HttpContext context, IFeedbackStore store, CancellationToken ct) => GetLandingPage(context, files, "index.html", store, ct));
        endpoints.MapGet("/en", (HttpContext context, IFeedbackStore store, CancellationToken ct) => GetLandingPage(context, files, "en/index.html", store, ct));
        foreach (var page in new[] { "feedback", "support", "guide", "trust" })
        {
            var path = page;
            endpoints.MapGet("/" + path, (HttpContext context) => GetPage(context, files, path + "/index.html"));
            endpoints.MapGet("/en/" + path, (HttpContext context) => GetPage(context, files, "en/" + path + "/index.html"));
        }
        // Páginas legais permanentes, sem autenticação: PT em /privacidade, /termos, /cookies; EN em /privacy, /terms, /en/cookies.
        foreach (var legalPath in new[] { "privacidade", "privacy", "termos", "terms", "cookies", "en/cookies" })
        {
            var legalPage = legalPath;
            endpoints.MapGet("/" + legalPage, (HttpContext context) => GetPage(context, files, legalPage + "/index.html"));
        }
        return endpoints;
    }

    private static async Task<IResult> GetLandingPage(HttpContext context, IFileProvider files, string path,
        IFeedbackStore store, CancellationToken ct)
    {
        // Um testemunho retirado não pode sobreviver em HTML ou caches partilhadas.
        context.Response.Headers.CacheControl = "no-store, max-age=0";
        context.Response.Headers.Pragma = "no-cache";
        var file = files.GetFileInfo(path);
        if (!file.Exists) return Results.NotFound();
        using var reader = new StreamReader(file.CreateReadStream());
        var html = await reader.ReadToEndAsync(ct);
        try
        {
            var testimonials = await store.ReadTestimonialsAsync(ct);
            if (testimonials.Count > 0)
            {
                var english = path.StartsWith("en/", StringComparison.Ordinal);
                var heading = english ? "Beta experiences" : "Experiências da beta";
                var explanation = english
                    ? "Comments published with permission. These selected experiences do not represent all users."
                    : "Comentários publicados com autorização. Estas experiências selecionadas não representam todos os utilizadores.";
                var cards = string.Concat(testimonials.Select(item =>
                    "<figure class=\"testimonial\"><blockquote><p>" + HtmlEncoder.Default.Encode(item.Comment)
                    + "</p></blockquote><figcaption>" + HtmlEncoder.Default.Encode(item.Name == "Anonymous" && !english ? "Anónimo" : item.Name)
                    + "</figcaption>" + (item.Rating.HasValue ? "<p class=\"testimonial-rating\">" + (english ? "Reported rating: " : "Avaliação indicada: ") + item.Rating.Value + " / 5</p>" : "") + "</figure>"));
                var section = "<section data-testimonials class=\"section wrap testimonials-section\" aria-labelledby=\"testimonials-title\"><h2 id=\"testimonials-title\">"
                    + heading + "</h2><p>" + explanation + "</p><div class=\"testimonial-cards\">" + cards + "</div></section>";
                html = Regex.Replace(html, "<section data-testimonials[^>]*></section>", _ => section, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }
        }
        catch (FeedbackUnavailableException) { /* A landing continua disponível sem testemunhos. */ }
        return Results.Content(html, "text/html; charset=utf-8");
    }

    private static IResult GetPage(HttpContext context, IFileProvider files, string path)
    {
        context.Response.Headers.CacheControl = path.Contains("feedback/", StringComparison.Ordinal) || path.Contains("support/", StringComparison.Ordinal)
            ? "no-store" : "no-cache";
        var file = files.GetFileInfo(path);
        return file.Exists
            ? Results.File(file.CreateReadStream(), "text/html; charset=utf-8")
            : Results.NotFound();
    }
}
