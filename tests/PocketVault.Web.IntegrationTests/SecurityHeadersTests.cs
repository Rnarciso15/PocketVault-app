// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Builder;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Hosting;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SecurityHeadersTests
{
    [Fact]
    public async Task Vault_Stylesheets_Are_Served_With_Content()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.UseStaticWebAssets();
        });
        using var client = factory.CreateClient();
        var page = await client.GetStringAsync("/vault");
        var links = Regex.Matches(page, "rel=\"stylesheet\" href=\"([^\"]+)\"");
        Assert.NotEmpty(links);
        Assert.Contains(links.Cast<Match>(), link => link.Groups[1].Value.Contains("drawer", StringComparison.Ordinal));
        foreach (Match link in links)
        {
            using var response = await client.GetAsync(link.Groups[1].Value);
            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
        }
    }

    [Fact]
    public async Task Design_System_Tokens_Are_Served_As_Local_Css()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.UseStaticWebAssets();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/design-tokens.css");
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
        var css = await response.Content.ReadAsStringAsync();
        Assert.Contains("--pv-color-surface-app-base: #141518", css, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--pv-radius-sm: 6px", css, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/checkout/test")]
    [InlineData("/login")]
    [InlineData("/vault")]
    [InlineData("/admin")]
    [InlineData("/")]
    [InlineData("/en")]
    public async Task No_route_allows_third_party_payment_sources(string path)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);
        var csp = GetSingleHeader(response, "Content-Security-Policy");

        Assert.DoesNotContain("https://js.stripe.com", csp, StringComparison.Ordinal);

        Assert.DoesNotContain("*", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-inline'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-eval'", csp, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/privacidade")]
    [InlineData("/privacy")]
    [InlineData("/termos")]
    [InlineData("/terms")]
    [InlineData("/cookies")]
    [InlineData("/en/cookies")]
    public async Task Legal_pages_are_public_html_and_keep_the_strict_policy_without_inline_code(string path)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var csp = GetSingleHeader(response, "Content-Security-Policy");
        Assert.DoesNotContain("'unsafe-inline'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-eval'", csp, StringComparison.Ordinal);
        Assert.Equal("nosniff", GetSingleHeader(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", GetSingleHeader(response, "X-Frame-Options"));

        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(" style=\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"<script(?![^>]*\ssrc=)[^>]*>\s*\S", System.Text.RegularExpressions.RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"gratuito,? e de código aberto|de código aberto e sem", System.Text.RegularExpressions.RegexOptions.IgnoreCase), html);
        Assert.DoesNotContain("open-source academic", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_Response_Uses_Strict_Security_Headers()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                IsolatedWebTestHost.Configure(builder);
            });

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

        using var response = await client.GetAsync("/login");

        Assert.True(response.IsSuccessStatusCode, $"Unexpected response: {(int)response.StatusCode} {response.Headers.Location}");

        Assert.Equal(
            "nosniff",
            GetSingleHeader(response, "X-Content-Type-Options"));

        Assert.Equal(
            "DENY",
            GetSingleHeader(response, "X-Frame-Options"));

        Assert.Equal(
            "no-referrer",
            GetSingleHeader(response, "Referrer-Policy"));

        Assert.Equal(
            "camera=(), microphone=(), geolocation=(), payment=(), usb=(), serial=(), bluetooth=()",
            GetSingleHeader(response, "Permissions-Policy"));

        var csp = GetSingleHeader(
            response,
            "Content-Security-Policy");

        var directives = csp
            .Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries);

        Assert.Contains("default-src 'self'", directives);
        Assert.Contains("base-uri 'self'", directives);
        Assert.Contains("object-src 'none'", directives);
        Assert.Contains("frame-ancestors 'none'", directives);
        Assert.Contains("form-action 'self'", directives);
        Assert.Contains(
            "script-src 'self' 'wasm-unsafe-eval'",
            directives);
        Assert.Contains("style-src 'self'", directives);
        Assert.Contains("img-src 'self'", directives);
        Assert.Contains("font-src 'self'", directives);
        Assert.Contains("connect-src 'self'", directives);
        // The installed app: a manifest and one worker, both from this origin and nowhere else.
        Assert.Contains("manifest-src 'self'", directives);
        Assert.Contains("worker-src 'self'", directives);

        Assert.DoesNotContain(
            directives,
            directive => directive
                .Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries)
                .Skip(1)
                .Contains("*"));

        Assert.DoesNotContain("'unsafe-inline'", csp);
        Assert.DoesNotContain("'unsafe-eval'", csp);
        Assert.DoesNotContain("http:", csp);
        Assert.DoesNotContain("https:", csp);
        Assert.DoesNotContain("data:", csp);
        Assert.DoesNotContain("blob:", csp);

        Assert.False(
            response.Headers.Contains("Strict-Transport-Security"),
            "HSTS must remain absent in Development.");
    }

    [Theory]
    [InlineData("/account/password-recovery", "pt-PT")]
    [InlineData("/account/password-reset", "pt-PT")]
    [InlineData("/en/account/password-recovery", "en")]
    [InlineData("/en/account/password-reset", "en")]
    public async Task Password_recovery_pages_are_not_cached_and_use_localized_local_assets(string path, string language)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        Assert.True(response.IsSuccessStatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var page = await response.Content.ReadAsStringAsync();
        Assert.Contains($"data-language=\"{language}\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", page, StringComparison.OrdinalIgnoreCase);
        var csp = GetSingleHeader(response, "Content-Security-Policy");
        Assert.DoesNotContain("'unsafe-inline'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-eval'", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Early_e2e_proxy_rejection_applies_no_store()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.UsePocketVaultSecurityHeaders();
        app.UseE2EReverseProxy(new Uri("https://vault.example:8443"));
        app.MapGet("/api/proxy-probe", () => Results.Ok());
        await app.StartAsync();

        using var response = await app.GetTestClient().GetAsync("/api/proxy-probe");

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Unhealthy_schema_lease_returns_503_with_no_store()
    {
        var lease = new SqlServerSchemaServingLease(new SqlConnection());
        await lease.DisposeAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.UsePocketVaultSecurityHeaders();
        app.Use(async (context, next) =>
        {
            if (!lease.IsHealthy)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            await next();
        });
        app.MapGet("/api/schema-probe", () => Results.Ok());
        await app.StartAsync();

        using var response = await app.GetTestClient().GetAsync("/api/schema-probe");

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Api_exception_reexecuted_at_error_route_keeps_no_store()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.UsePocketVaultSecurityHeaders();
        app.UseExceptionHandler("/Error");
        app.MapGet("/api/throw", (HttpContext _) => throw new InvalidOperationException("Synthetic test failure."));
        app.MapGet("/Error", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        await app.StartAsync();

        using var response = await app.GetTestClient().GetAsync("/api/throw");

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Non_api_route_does_not_receive_no_store()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.UsePocketVaultSecurityHeaders();
        app.MapGet("/login", () => Results.Ok());
        await app.StartAsync();

        using var response = await app.GetTestClient().GetAsync("/login");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.CacheControl?.NoStore ?? false);
    }

    private static string GetSingleHeader(
        HttpResponseMessage response,
        string name)
    {
        Assert.True(
            response.Headers.TryGetValues(name, out var values),
            $"Expected response header '{name}'.");

        return Assert.Single(values);
    }
}
