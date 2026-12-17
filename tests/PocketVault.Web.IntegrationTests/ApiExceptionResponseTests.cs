// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Falhas inesperadas em rotas <c>/api</c> saem como JSON (ProblemDetails) com o código certo, qualquer que seja o método.
/// Antes, o pedido era reexecutado na página <c>/Error</c> (só GET): um PUT/POST que falhava saía como 405 com HTML.
/// </summary>
public sealed class ApiExceptionResponseTests
{
    private const string Marker = "synthetic-secret-marker";

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Unhandled_api_exception_is_a_json_500_for_every_method(string method)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/test/unhandled-exception"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("<", body, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(500, json.RootElement.GetProperty("status").GetInt32());
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Transient_database_failure_in_api_is_a_retryable_json_503(string method)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/test/transient-database-failure"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.DoesNotContain("<", body, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, body, StringComparison.Ordinal);
    }
}
