// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminDashboardHttpTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("__Host-PocketVault-Session=synthetic-customer-session")]
    [InlineData("__Host-PocketVault-Admin=synthetic-invalid-session")]
    public async Task Dashboard_is_an_anonymous_shell_without_customer_resolution_or_commercial_data(string? cookie)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/admin");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"pt-PT\"", html);
        Assert.Matches("<script type=\"module\" src=\"/dist/assets/admin-[A-Za-z0-9_-]{8}\\.js\"", html);
        Assert.DoesNotContain("/dist/assets/vault-", html);
        Assert.DoesNotContain("/dist/assets/account-", html);
        Assert.DoesNotContain("_framework/blazor.web", html);
        Assert.DoesNotContain("rel=\"manifest\"", html);
        Assert.DoesNotContain("synthetic-customer-session", html);
        Assert.DoesNotContain("administratorId", html);
        Assert.DoesNotContain("publishedAtUtc", html);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("script-src 'self';", csp);
        Assert.DoesNotContain("unsafe", csp);
        Assert.Contains("style-src 'self';", csp);
        Assert.Contains("object-src 'none';", csp);
        Assert.Contains("frame-ancestors 'none';", csp);
    }

    [Fact]
    public async Task Administrative_page_requires_https_outside_local_development()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new("http://localhost"), AllowAutoRedirect = false });
        using var response = await client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("https-required", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Administrative_entry_does_not_load_on_the_customer_vault()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        var html = await client.GetStringAsync("/vault");
        Assert.DoesNotContain("/dist/assets/admin-", html);
        Assert.Contains("/dist/assets/vault-", html);
        Assert.Matches("<script src=\"_framework/blazor\\.web(?:\\.[A-Za-z0-9_-]+)?\\.js\"", html);
    }

    [Theory]
    [InlineData("/vault")]
    [InlineData("/account")]
    public async Task Customer_pages_declare_their_Portuguese_document_language(string path)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });

        var html = await client.GetStringAsync(path);

        Assert.Contains("<html lang=\"pt-PT\"", html);
    }

    private static WebApplicationFactory<Program> Factory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
}
