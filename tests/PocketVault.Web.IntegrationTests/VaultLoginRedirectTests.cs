// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class VaultLoginRedirectTests
{
    [Fact]
    public async Task AnonymousVaultRequestRedirectsToEntrarBeforeRenderingTheVaultShell()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/vault");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/entrar", response.Headers.Location?.OriginalString);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task AnonymousApplicationAliasRedirectsToEntrarWithoutChangingTheLegacyVaultRoute()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/app");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/entrar", response.Headers.Location?.OriginalString);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/entrar")]
    [InlineData("/criar-conta")]
    [InlineData("/login")]
    public async Task EntryRoutesRenderLoginFormWithoutSessionCheckingPlaceholder(string route)
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(route);
        var page = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-vault-signin", page);
        Assert.DoesNotContain("data-vault-checking", page);
        Assert.DoesNotMatch(page, "<section[^>]*data-vault-signin[^>]*\\shidden(?=[\\s>=])");
        Assert.Matches("<section[^>]*data-vault-locked[^>]*\\shidden(?=[\\s>=])", page);
        Assert.Contains("data-vault-register-steps", page);
        Assert.Contains("Passos para criar a conta", page);
        Assert.Contains("Passo 1 de 6 · Idioma", page);
        Assert.Contains(">Authenticator</li>", page);
        Assert.Contains(">Password principal</li>", page);
    }

    [Theory]
    [InlineData("/entrar", "Entrar | PocketVault")]
    [InlineData("/login", "Entrar | PocketVault")]
    [InlineData("/criar-conta", "Criar conta | PocketVault")]
    public async Task EntryRoutesHaveTheirOwnTitle(string route, string title)
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var page = await client.GetStringAsync(route);

        Assert.Contains("<title>" + title + "</title>", page);
    }
}
