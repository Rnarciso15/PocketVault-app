// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminCustomerBoundaryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("__Host-PocketVault-Session=synthetic-customer")]
    [InlineData("__Host-PocketVault-Admin=synthetic-invalid-admin")]
    public async Task CustomerMetadataRequiresOwnAdministrativeIdentity(string? cookie)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/customers/00000000-0000-0000-0000-000000000001");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        Assert.DoesNotContain("EmailVerified", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task DesktopOrExtensionBearerCannotReadCustomerMetadata()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/customers/00000000-0000-0000-0000-000000000001");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-client");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
