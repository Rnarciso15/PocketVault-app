// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class HealthEndpointTests
{
    [Fact]
    public async Task Liveness_and_readiness_endpoints_return_no_sensitive_payload()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.NoContent, live.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ready.StatusCode);
        Assert.Empty(await live.Content.ReadAsByteArrayAsync());
        Assert.Empty(await ready.Content.ReadAsByteArrayAsync());
    }
}
