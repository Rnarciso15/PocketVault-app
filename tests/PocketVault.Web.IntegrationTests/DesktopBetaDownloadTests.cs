// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PocketVault.Web.IntegrationTests;

public sealed class DesktopBetaDownloadTests
{
    private const string ExpectedAsset = "https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v0.5.3-beta.1/PocketVaultSetup.exe";

    [Fact]
    public async Task Beta_download_is_disabled_by_default()
    {
        await using var factory = CreateFactory(enabled: null);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/downloads/PocketVaultSetup.exe");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Enabled_beta_download_redirects_only_to_the_pinned_asset()
    {
        await using var factory = CreateFactory(enabled: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/downloads/PocketVaultSetup.exe");
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ExpectedAsset, response.Headers.Location?.AbsoluteUri);
    }

    [Fact]
    public async Task Vault_demo_route_is_closed_by_default_and_never_served_to_real_users()
    {
        await using var factory = CreateFactory(enabled: null);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/vault-demo");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Vault_demo_route_renders_the_volatile_data_warning_only_when_explicitly_enabled()
    {
        await using var factory = CreateFactory(enabled: null, demoRoute: true);
        using var client = factory.CreateClient();
        var page = await client.GetStringAsync("/vault-demo");
        Assert.Contains("Demonstração: o conteúdo desaparece", page, StringComparison.Ordinal);
        Assert.Contains("data-vault-demo=\"true\"", page, StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateFactory(bool? enabled, bool demoRoute = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            if (demoRoute)
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["PocketVault:Web:DemoRouteEnabled"] = "true" }));
            if (enabled is not null)
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["PocketVault:Distribution:DesktopBetaDownloadEnabled"] = enabled.Value.ToString() }));
        });
}
