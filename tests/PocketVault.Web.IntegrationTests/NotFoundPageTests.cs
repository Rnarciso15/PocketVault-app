// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Um caminho que nenhum ponto de extremidade serve tem de mostrar a página «Página não encontrada» (com 404), e as
/// rotas de API e de OAuth continuam a responder 404 sem corpo HTML. A página já existia em <c>/not-found</c>, mas o
/// <c>UseStatusCodePagesWithReExecute</c> estava dentro de um <c>UseWhen</c>: o pedido era reexecutado sem voltar a
/// passar pelo routing de pontos de extremidade e o 404 saía com o corpo vazio (Content-Length: 0).
/// </summary>
public sealed class NotFoundPageTests
{
    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));

    [Theory]
    [InlineData("/caminho-que-nao-existe")]
    [InlineData("/vault/subcaminho-que-nao-existe")]
    public async Task An_Unknown_Page_Path_Shows_The_Not_Found_Page_With_404(string path)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path);
        var body = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Página não encontrada", body);
        Assert.Contains("class=\"status-action\"", body);
    }

    [Theory]
    [InlineData("/api/caminho-que-nao-existe")]
    [InlineData("/connect/caminho-que-nao-existe")]
    public async Task An_Unknown_Api_Or_Connect_Path_Stays_A_Bare_404(string path)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path);
        var body = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("Página não encontrada", body);
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_Not_Found_Route_Itself_Answers_200_With_The_Page()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/not-found");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Página não encontrada", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    [Theory]
    [InlineData("/status/404", "pt-PT", "Página não encontrada")]
    [InlineData("/status/404", "en-GB,en;q=0.9", "Page not found")]
    [InlineData("/status/503", "pt-PT", "Serviço temporariamente indisponível")]
    [InlineData("/status/503", "en", "Service temporarily unavailable")]
    [InlineData("/status/500", "en", "Something went wrong")]
    public async Task The_status_page_is_bilingual_and_never_shows_technical_detail(string path, string acceptLanguage, string expected)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Accept-Language", acceptLanguage);

        using var response = await client.SendAsync(request);
        var body = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected, body);
        Assert.DoesNotContain("Exception", body);
        Assert.DoesNotContain("StackTrace", body);
    }

    [Theory]
    [InlineData("404")]
    [InlineData("500")]
    [InlineData("503")]
    public async Task The_static_contingency_pages_are_served_without_inline_script_or_style(string code)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/errors/{code}.html");
        var body = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("<script", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("lang=\"en\"", body);
    }
}
