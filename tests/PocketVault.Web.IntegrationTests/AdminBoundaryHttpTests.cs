// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminBoundaryHttpTests
{
    [Fact]
    public async Task Unknown_admin_routes_do_not_resolve_credential_or_access_database()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        // Credencial com formato válido; DB não configurada. Resolver a sessão daria 503.
        for (var i = 0; i < 125; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/unmapped-" + i);
            request.Headers.Add("Cookie", "__Host-PocketVault-Admin=" + new string('a', 43));
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request)).StatusCode);
        }
    }
    [Theory]
    [InlineData(null)]
    [InlineData("__Host-PocketVault-Session=synthetic-customer-token")]
    [InlineData("__Host-PocketVault-Admin=synthetic-admin-token")]
    public async Task Anonymous_or_untrusted_cookie_cannot_read_admin_customer(string? cookie)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/customers/00000000-0000-0000-0000-000000000001");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static WebApplicationFactory<Program> Factory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
}
