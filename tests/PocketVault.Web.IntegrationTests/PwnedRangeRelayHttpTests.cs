// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Security;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Relé do prefixo de 5 caracteres (ADR-0113) com um serviço falso: nenhum teste chama o serviço verdadeiro.</summary>
public sealed class PwnedRangeRelayHttpTests
{
    private const string Cookie = "__Host-PocketVault-Session=" + AccountEmailProofPolicyTests.Session;
    private const string Path = "/api/account/security/pwned-range";

    private static WebApplicationFactory<Program> CreateFactory(FakeRelay relay, bool enabled)
    {
        var identities = new AccountEmailProofPolicyTests.SyntheticIdentityStore { CurrentEmailProof = true };
        return AccountEmailProofPolicyTests.CreateFactory(identities, new())
            .WithWebHostBuilder(builder => builder.UseSetting("PocketVault:Security:PwnedRelayEnabled", enabled ? "true" : "false"))
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPwnedRangeRelay>();
                services.AddSingleton<IPwnedRangeRelay>(relay);
            }));
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, bool withCookie = true, bool withToken = true)
    {
        var (token, antiforgeryCookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);
        return await SendAsync(client, body, token, antiforgeryCookie, withCookie, withToken);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, object body, string token, string antiforgeryCookie, bool withCookie, bool withToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Cookie", withCookie ? $"{Cookie}; {antiforgeryCookie}" : antiforgeryCookie);
        if (withToken) request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task TheRouteDoesNotExistUnlessTheOwnerEnablesIt()
    {
        var relay = new FakeRelay();
        await using var factory = CreateFactory(relay, enabled: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.True((await PostAsync(client, new { prefix = "5BAA6" })).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        Assert.Empty(relay.Prefixes);
    }

    [Fact]
    public async Task WithoutASessionOrTheAntiforgeryTokenNothingIsForwarded()
    {
        var relay = new FakeRelay();
        await using var factory = CreateFactory(relay, enabled: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, antiforgeryCookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);
        Assert.True((await SendAsync(client, new { prefix = "5BAA6" }, token, antiforgeryCookie, withCookie: false, withToken: true)).StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
        Assert.True((await SendAsync(client, new { prefix = "5BAA6" }, token, antiforgeryCookie, withCookie: true, withToken: false)).StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        Assert.Empty(relay.Prefixes);
    }

    [Theory]
    [InlineData("5BAA")] [InlineData("5BAA6X")] [InlineData("ZZZZZ")] [InlineData("../x1")] [InlineData("")]
    public async Task OnlyAFiveCharacterHexPrefixIsForwarded(string prefix)
    {
        var relay = new FakeRelay();
        await using var factory = CreateFactory(relay, enabled: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, new { prefix })).StatusCode);
        Assert.Empty(relay.Prefixes);
    }

    [Fact]
    public async Task AValidPrefixIsForwardedAndTheAnswerIsNeverCached()
    {
        var relay = new FakeRelay { Body = "ABCDE:3\r\n" };
        await using var factory = CreateFactory(relay, enabled: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await PostAsync(client, new { prefix = "5baa6" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ABCDE:3\r\n", await response.Content.ReadAsStringAsync());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(["5baa6"], relay.Prefixes);
    }

    [Fact]
    public async Task AServiceFailureIsA502WithoutABodyNeverAnEmptySafeAnswer()
    {
        var relay = new FakeRelay { Fail = true };
        await using var factory = CreateFactory(relay, enabled: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await PostAsync(client, new { prefix = "5BAA6" });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }

    private sealed class FakeRelay : IPwnedRangeRelay
    {
        public List<string> Prefixes { get; } = [];
        public string Body { get; init; } = "";
        public bool Fail { get; init; }
        public Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken)
        {
            Prefixes.Add(prefix);
            return Fail ? throw new HttpRequestException("falha") : Task.FromResult(Body);
        }
    }
}
