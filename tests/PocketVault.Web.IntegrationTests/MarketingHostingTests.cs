// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Text.RegularExpressions;

namespace PocketVault.Web.IntegrationTests;

public sealed class MarketingHostingTests
{
    [Fact]
    public async Task Root_serves_the_existing_Portuguese_landing_with_a_strict_CSP()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/");
        var page = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<html lang=\"pt-PT\"", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Content-Security-Policy", page);
        Assert.DoesNotContain("https://localhost:7083", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("'unsafe-inline'", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("'unsafe-eval'", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("script-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task English_landing_and_its_relative_assets_are_served_from_the_same_origin()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient();

        using var pageResponse = await client.GetAsync("/en/");
        var page = await pageResponse.Content.ReadAsStringAsync();
        var stylesheetPath = Regex.Match(page, "href=\"([^\"]+\\.css)\"").Groups[1].Value;
        var imagePath = Regex.Match(page, "src=\"([^\"]+\\.webp)\"").Groups[1].Value;
        Assert.NotEmpty(stylesheetPath);
        Assert.NotEmpty(imagePath);
        using var stylesheet = await client.GetAsync(stylesheetPath);
        using var image = await client.GetAsync(imagePath);

        Assert.Equal(HttpStatusCode.OK, pageResponse.StatusCode);
        Assert.Contains("<html lang=\"en\"", page, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, stylesheet.StatusCode);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Contains("immutable", stylesheet.Headers.CacheControl?.ToString());
        Assert.Contains("immutable", image.Headers.CacheControl?.ToString());
        Assert.Equal(TimeSpan.FromDays(365), stylesheet.Headers.CacheControl?.MaxAge);
    }

    [Fact]
    public async Task Crawler_files_and_HTML_are_revalidated_instead_of_cached_as_immutable_assets()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient();
        foreach (var path in new[] { "/", "/en/", "/robots.txt", "/sitemap.xml", "/assets/showcase/desktop-entries.png" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            if (path is "/" or "/en/") Assert.True(response.Headers.CacheControl?.NoStore);
            else Assert.True(response.Headers.CacheControl?.NoCache);
        }
        using var robots = await client.GetAsync("/robots.txt");
        Assert.Equal("text/plain", robots.Content.Headers.ContentType?.MediaType);
        Assert.Contains("User-agent: *", await robots.Content.ReadAsStringAsync());
    }
}
