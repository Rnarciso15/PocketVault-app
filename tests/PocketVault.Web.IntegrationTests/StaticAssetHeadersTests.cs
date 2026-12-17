// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Os ficheiros do cliente têm o hash no nome, por isso o browser pode guardá-los para sempre e o servidor pode
/// entregá-los já comprimidos. Se isto deixasse de ser assim, cada abertura do site voltava a fazer um pedido
/// condicional por ficheiro, e ninguém repararia até ao telemóvel. O que não tem hash, como o service worker, nunca
/// pode ser imutável: ficaria preso no telemóvel.
/// </summary>
public sealed class StaticAssetHeadersTests
{
    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseStaticWebAssets();
            IsolatedWebTestHost.Configure(builder);
        });

    [Fact]
    public async Task A_Hashed_Client_Script_Is_Immutable_And_Served_Precompressed()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var page = await client.GetStringAsync("/login");
        var source = Regex.Match(page, @"src=""(/dist/assets/vault-[A-Za-z0-9_-]{8}\.js)""").Groups[1].Value;
        Assert.NotEmpty(source);

        using var request = new HttpRequestMessage(HttpMethod.Get, source);
        request.Headers.AcceptEncoding.ParseAdd("br, gzip");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cacheControl = response.Headers.CacheControl?.ToString() ?? string.Empty;
        var encoding = string.Join(",", response.Content.Headers.ContentEncoding);
        Assert.True(cacheControl.Contains("immutable") && cacheControl.Contains("max-age=31536000") && encoding.Length > 0,
            $"Cache-Control='{cacheControl}' Content-Encoding='{encoding}' Url='{source}'");
    }

    [Theory]
    [InlineData("/sw.js")]
    [InlineData("/tokens.css")]
    [InlineData("/manifest.webmanifest")]
    public async Task What_Is_Not_Hashed_Is_Never_Marked_Immutable(string path)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("immutable", response.Headers.CacheControl?.ToString() ?? string.Empty);
    }
}
