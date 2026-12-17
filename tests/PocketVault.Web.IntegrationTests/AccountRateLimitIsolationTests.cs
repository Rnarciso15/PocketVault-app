// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Os limites globais deixavam uma só origem esgotar o balde de todos. Estes testes fixam o contrato novo: limites por
/// origem e por identificador, global só como último recurso muito acima, Retry-After e proxies só por configuração explícita.
/// Dados sintéticos; o endereço remoto é injetado por cabeçalho de teste (o TestServer não tem ligação real).
/// </summary>
public sealed class AccountRateLimitIsolationTests
{
    private const string RemoteHeader = "X-Test-Remote-Ip";

    [Fact]
    public async Task One_origin_exhausting_its_authentication_limit_does_not_block_other_origins()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        for (var index = 0; index < 20; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "198.51.100.10")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "198.51.100.10")).StatusCode);

        // Outras origens continuam a ser servidas enquanto a primeira está limitada.
        for (var index = 0; index < 5; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, $"203.0.113.{index + 1}")).StatusCode);
    }

    [Fact]
    public async Task Rejected_requests_declare_a_positive_Retry_After()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        HttpResponseMessage? limited = null;
        for (var index = 0; index < 21; index++) limited = await RegisterAsync(client, "198.51.100.20");

        Assert.NotNull(limited);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var retryAfter = Assert.Single(limited.Headers.GetValues("Retry-After"));
        Assert.True(int.TryParse(retryAfter, out var seconds) && seconds is >= 1 and <= 3600, retryAfter);
    }

    [Fact]
    public async Task The_global_cap_is_a_last_resort_that_applies_across_origins()
    {
        await using var factory = CreateFactory(new() { ["PocketVault:RateLimits:AuthGlobalPerMinute"] = "40" });
        using var client = factory.CreateClient();

        var accepted = 0;
        for (var origin = 1; origin <= 3; origin++)
            for (var index = 0; index < 20; index++)
                if ((await RegisterAsync(client, $"192.0.2.{origin}")).StatusCode != HttpStatusCode.TooManyRequests) accepted++;

        // Cada origem ficou abaixo do seu limite (20), mas o agregado ultrapassou o último recurso configurado.
        Assert.Equal(40, accepted);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "192.0.2.99")).StatusCode);
    }

    [Fact]
    public async Task The_default_global_cap_is_far_above_the_per_origin_limit()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 100 origens distintas com 1 pedido cada: nenhuma é limitada (antes o balde global de 20/min cortava à 21.ª).
        for (var origin = 1; origin <= 100; origin++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, $"198.18.0.{origin}")).StatusCode);
    }

    [Fact]
    public async Task Addresses_of_the_same_IPv6_prefix_share_a_bucket_and_other_prefixes_do_not()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        for (var index = 0; index < 20; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, $"2001:db8:aaaa:1::{index + 1:x}")).StatusCode);
        // Mesmo /64, endereço novo: rodar o sufixo não escapa ao limite.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "2001:db8:aaaa:1:ffff::1")).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "2001:db8:aaaa:2::1")).StatusCode);
    }

    [Fact]
    public async Task Forwarded_headers_are_ignored_unless_proxies_are_configured_explicitly()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        for (var index = 0; index < 20; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "10.9.8.7", $"203.0.113.{index + 1}")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "10.9.8.7", "203.0.113.200")).StatusCode);
    }

    [Fact]
    public async Task Configured_proxies_make_the_forwarded_client_address_the_rate_limit_origin()
    {
        await using var factory = CreateFactory(new() { ["PocketVault:ForwardedHeaders:KnownProxies:0"] = "10.9.8.7" });
        using var client = factory.CreateClient();

        for (var index = 0; index < 20; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "10.9.8.7", "203.0.113.1")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "10.9.8.7", "203.0.113.1")).StatusCode);
        // Outro cliente por detrás do mesmo proxy tem balde próprio.
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "10.9.8.7", "203.0.113.2")).StatusCode);
    }

    [Fact]
    public async Task Forwarded_headers_from_an_unlisted_peer_are_still_ignored_when_proxies_are_configured()
    {
        await using var factory = CreateFactory(new() { ["PocketVault:ForwardedHeaders:KnownProxies:0"] = "10.9.8.7" });
        using var client = factory.CreateClient();

        for (var index = 0; index < 20; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "198.51.100.77", $"203.0.113.{index + 1}")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "198.51.100.77", "203.0.113.200")).StatusCode);
    }

    [Theory]
    [InlineData("PocketVault:ForwardedHeaders:KnownProxies:0", "not-an-address")]
    [InlineData("PocketVault:ForwardedHeaders:KnownNetworks:0", "10.0.0.0/99")]
    [InlineData("PocketVault:RateLimits:AuthGlobalPerMinute", "5")]
    [InlineData("PocketVault:RateLimits:AuthGlobalPerMinute", "abc")]
    public void Invalid_forwarded_header_or_rate_limit_settings_fail_startup(string key, string value)
    {
        using var factory = CreateFactory(new() { [key] = value });
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Password_reset_requests_are_limited_per_address_and_silently_dropped_with_the_same_neutral_response()
    {
        var queue = new AccountEmailProofPolicyTests.SyntheticPasswordResetRequestQueue();
        await using var factory = CreateFactory(queue: queue);
        using var client = factory.CreateClient();
        var (token, cookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);

        var responses = new List<(HttpStatusCode Status, string Body, bool RetryAfter)>();
        // Cinco origens diferentes pedem a reposição do mesmo endereço (com variações de caixa/espaços).
        string[] emails = ["victim@example.test", " VICTIM@example.test", "Victim@Example.test", "victim@example.test ", "victim@EXAMPLE.test"];
        for (var index = 0; index < emails.Length; index++)
        {
            using var response = await ResetAsync(client, token, cookie, $"198.51.100.{index + 1}", emails[index]);
            responses.Add((response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Contains("Retry-After")));
        }

        Assert.All(responses, item => Assert.Equal((HttpStatusCode.Accepted, string.Empty, false), item));
        Assert.Equal(3, queue.Requests.Count);
        Assert.All(queue.Requests, item => Assert.Equal("VICTIM@EXAMPLE.TEST", item.EmailNormalized));

        // Outro endereço não é afetado pelo limite do primeiro.
        using var other = await ResetAsync(client, token, cookie, "198.51.100.50", "someone-else@example.test");
        Assert.Equal(HttpStatusCode.Accepted, other.StatusCode);
        Assert.Equal(4, queue.Requests.Count);
    }

    [Fact]
    public async Task Password_reset_complete_has_independent_origin_buckets()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var (token, cookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);

        for (var index = 0; index < 10; index++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await CompleteAsync(client, token, cookie, "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await CompleteAsync(client, token, cookie, "198.51.100.1")).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await CompleteAsync(client, token, cookie, "198.51.100.2")).StatusCode);
    }

    [Fact]
    public async Task Verification_resend_is_limited_per_account_without_changing_the_neutral_response()
    {
        var emailStore = new AccountEmailProofPolicyTests.SyntheticEmailStore();
        await using var factory = CreateFactory(store: emailStore);
        using var client = factory.CreateClient();
        var (token, cookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);

        for (var index = 0; index < 5; index++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/verification/resend");
            request.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}; {cookie}");
            request.Headers.Add("RequestVerificationToken", token);
            request.Headers.Add(RemoteHeader, $"198.51.100.{index + 1}");
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        Assert.Equal(3, emailStore.Messages.Count);
    }

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string remote, string? forwardedFor = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register/begin")
        {
            Content = JsonContent.Create(new { email = "synthetic@example.invalid", password = "Synthetic test-only password 2026!", bootstrapCode = "not-a-valid-code" })
        };
        request.Headers.Add(RemoteHeader, remote);
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string token, string cookie, string remote, string email)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/request")
        {
            Content = JsonContent.Create(new { email, language = "pt-PT" })
        };
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("RequestVerificationToken", token);
        request.Headers.Add(RemoteHeader, remote);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> CompleteAsync(HttpClient client, string token, string cookie, string remote)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/complete")
        {
            Content = JsonContent.Create(new { token = new string('A', 43), newPassword = "Synthetic new account password 456!" })
        };
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("RequestVerificationToken", token);
        request.Headers.Add(RemoteHeader, remote);
        return client.SendAsync(request);
    }

    private static WebApplicationFactory<Program> CreateFactory(Dictionary<string, string?>? configuration = null,
        AccountEmailProofPolicyTests.SyntheticPasswordResetRequestQueue? queue = null,
        AccountEmailProofPolicyTests.SyntheticEmailStore? store = null) =>
        AccountEmailProofPolicyTests.CreateFactory(new AccountEmailProofPolicyTests.SyntheticIdentityStore(),
                store ?? new AccountEmailProofPolicyTests.SyntheticEmailStore(), resetQueue: queue)
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration ?? []));
                builder.ConfigureTestServices(services => services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, RemoteAddressFromHeaderStartupFilter>());
            });

    /// <summary>Coloca o endereço de teste em <c>Connection.RemoteIpAddress</c> antes de qualquer middleware da aplicação.</summary>
    private sealed class RemoteAddressFromHeaderStartupFilter : IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            app.Use((context, continuation) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteHeader, out var value) && IPAddress.TryParse(value.ToString(), out var address))
                    context.Connection.RemoteIpAddress = address;
                return continuation();
            });
            next(app);
        };
    }
}
