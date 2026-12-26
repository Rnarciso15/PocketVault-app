// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class ExtensionOAuthHardeningHttpTests
{
    private const string TokenBody = "{\"grant_type\":\"authorization_code\",\"code\":\"synthetic-code\",\"redirect_uri\":\"https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/\",\"client_id\":\"pocketvault-extension\",\"code_verifier\":\"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_~\"}";
    private const string RevokeBody = "{\"token\":\"synthetic-token\"}";

    [Fact]
    public async Task Oversized_token_body_is_rejected_before_code_exchange()
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = Client(factory);
        var body = TokenBody.Replace("synthetic-code", new string('x', 20_000), StringComparison.Ordinal);

        using var response = await client.PostAsync("/connect/token", Json(body));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, store.ExchangeCalls);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("/connect/authorize?response_type=code&client_id=pocketvault-extension&redirect_uri=https%3A%2F%2Fabcdefghijklmnopabcdefghijklmnop.chromiumapp.org%2F&scope=vault.read&state=synthetic-state-123&code_challenge=abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ&code_challenge_method=S256")]
    [InlineData("/connect/authorized-apps")]
    public async Task Extension_authorization_pages_need_a_web_session_before_asking_for_the_second_factor(string path)
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/login?returnUrl=", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    // O Chrome aplica form-action também ao redirecionamento que segue o POST: sem a origem do redirect_uri, o código nunca
    // chega à extensão. A exceção fica só nas páginas de autorização.
    [Theory]
    [InlineData("/connect/authorize", "form-action 'self' https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org")]
    [InlineData("/connect/authorize/authenticate", "form-action 'self' https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org")]
    [InlineData("/connect/authorize/consent", "form-action 'self' https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org")]
    [InlineData("/connect/authorized-apps", "form-action 'self'")]
    [InlineData("/login", "form-action 'self'")]
    public async Task Only_the_authorization_pages_may_submit_a_form_that_ends_at_the_extension(string path, string expected)
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        var directives = response.Headers.GetValues("Content-Security-Policy").Single().Split(';', StringSplitOptions.TrimEntries);
        Assert.Contains(expected, directives);
    }

    // O Desktop recebe o código num porto local: só esse porto, e só nas páginas que o autorizam.
    [Theory]
    [InlineData("/connect/desktop/authorize?redirect_uri=http%3A%2F%2F127.0.0.1%3A60471%2Foauth%2Fcallback", "form-action 'self' http://127.0.0.1:60471")]
    [InlineData("/connect/desktop/authorize?redirect_uri=https%3A%2F%2Fevil.example%2Foauth%2Fcallback", "form-action 'self'")]
    [InlineData("/connect/desktop/authorize", "form-action 'self'")]
    [InlineData("/login?redirect_uri=http%3A%2F%2F127.0.0.1%3A60471%2Foauth%2Fcallback", "form-action 'self'")]
    public async Task The_desktop_authorization_page_may_submit_a_form_that_ends_at_its_loopback_port(string path, string expected)
    {
        await using var factory = Factory(new OAuthStore());
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        var directives = response.Headers.GetValues("Content-Security-Policy").Single().Split(';', StringSplitOptions.TrimEntries);
        Assert.Contains(expected, directives);
    }

    // Toda a sessão Web nasce de um segundo fator; logo a seguir ao login não se volta a pedir o código.
    [Theory]
    [InlineData(1, "Autorizar aplicação")]
    [InlineData(6, "Código do autenticador")]
    [InlineData(null, "Código do autenticador")]
    public async Task A_recent_sign_in_is_not_asked_for_the_second_factor_again(int? minutesSinceSignIn, string expected)
    {
        var store = new OAuthStore(consentRequired: true);
        await using var factory = Factory(store, signedInMinutesAgo: minutesSinceSignIn);

        using var response = await AuthorizeWithSession(factory);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(minutesSinceSignIn == 1 ? SessionAccount : null, store.AuthenticatedAccount);
    }

    [Fact]
    public async Task A_recent_sign_in_with_previous_consent_goes_straight_back_to_the_extension()
    {
        var store = new OAuthStore(consentRequired: false);
        await using var factory = Factory(store, signedInMinutesAgo: 1);

        using var response = await AuthorizeWithSession(factory);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/?code=synthetic-code&state=synthetic-state-123",
            response.Headers.Location?.OriginalString);
    }

    private static async Task<HttpResponseMessage> AuthorizeWithSession(WebApplicationFactory<Program> factory)
    {
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, AuthorizePath);
        request.Headers.Add("Cookie", WebAuthKeys.SessionCookie + "=synthetic-session");
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Oversized_revoke_body_is_rejected_before_token_revocation()
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = Client(factory);
        var body = "{\"token\":\"" + new string('x', 20_000) + "\"}";

        using var response = await client.PostAsync("/connect/revoke", Json(body));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, store.RevokeCalls);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Oversized_chunked_token_body_is_rejected_before_code_exchange()
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = Client(factory);
        var body = TokenBody.Replace("synthetic-code", new string('x', 20_000), StringComparison.Ordinal);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token")
        {
            Content = new UnknownLengthContent(Encoding.UTF8.GetBytes(body))
        };
        request.Headers.TransferEncodingChunked = true;

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, store.ExchangeCalls);
    }

    [Fact]
    public async Task OAuth_standard_form_token_request_is_accepted()
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = Client(factory);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = "synthetic-code",
            ["redirect_uri"] = "https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/",
            ["client_id"] = "pocketvault-extension",
            ["code_verifier"] = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_~"
        });

        using var response = await client.PostAsync("/connect/token", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, store.ExchangeCalls);
    }

    [Fact]
    public async Task OAuth_rate_limits_are_separate_per_endpoint_and_ignore_forwarded_ip_headers()
    {
        var store = new OAuthStore();
        await using var factory = Factory(store);
        using var client = Client(factory);

        var tokenStatuses = new List<HttpStatusCode>();
        for (var index = 0; index < 21; index++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = Json(TokenBody) };
            request.Headers.Add("X-Forwarded-For", $"198.51.100.{index + 1}");
            using var response = await client.SendAsync(request);
            tokenStatuses.Add(response.StatusCode);
        }
        using var revoke = await client.PostAsync("/connect/revoke", Json(RevokeBody));

        Assert.Equal(20, tokenStatuses.Count(status => status != HttpStatusCode.TooManyRequests));
        Assert.Equal(HttpStatusCode.TooManyRequests, tokenStatuses[^1]);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(20, store.ExchangeCalls);
        Assert.Equal(1, store.RevokeCalls);
    }

    [Fact]
    public async Task Concurrent_HTTP_exchange_of_one_synthetic_code_returns_at_most_one_token()
    {
        var store = new OAuthStore(barrierForFirstTwoExchanges: true);
        await using var factory = Factory(store);
        using var client = Client(factory);
        using var first = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = Json(TokenBody) };
        using var second = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = Json(TokenBody) };

        var responses = await Task.WhenAll(client.SendAsync(first), client.SendAsync(second));
        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest));
            Assert.Equal(2, store.ExchangeCalls);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task Request_timeout_cancels_the_code_exchange_store()
    {
        var store = new OAuthStore(blockUntilCancelled: true);
        await using var factory = Factory(store, shortenOAuthTimeout: true);
        using var client = Client(factory);

        using var response = await client.PostAsync("/connect/token", Json(TokenBody));

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        await store.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
    }

    private const string AuthorizePath = "/connect/authorize?response_type=code&client_id=pocketvault-extension&redirect_uri=https%3A%2F%2Fabcdefghijklmnopabcdefghijklmnop.chromiumapp.org%2F&scope=vault.read&state=synthetic-state-123&code_challenge=abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ&code_challenge_method=S256";
    private static readonly Guid SessionAccount = Guid.Parse("7b0f1c1e-3d0a-4c63-9b0d-5f1d2a9c4e11");

    private static HttpClient Client(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static WebApplicationFactory<Program> Factory(OAuthStore store, bool shortenOAuthTimeout = false, int? signedInMinutesAgo = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PocketVault:ExtensionAuth:ClientId"] = "pocketvault-extension",
                ["PocketVault:ExtensionAuth:ExtensionId"] = "abcdefghijklmnopabcdefghijklmnop",
                ["PocketVault:ExtensionAuth:RedirectUris:0"] = "https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/",
                ["PocketVault:ExtensionAuth:Scopes:0"] = "vault.read",
                ["PocketVault:ExtensionAuth:CorsOrigins:0"] = "chrome-extension://abcdefghijklmnopabcdefghijklmnop"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(new SessionStore(signedInMinutesAgo));
                services.RemoveAll<IExtensionAuthStore>();
                services.AddSingleton<IExtensionAuthStore>(store);
                services.AddTransient<IStartupFilter>(_ => new FixedRemoteIpStartupFilter(IPAddress.Parse("192.0.2.10")));
                if (shortenOAuthTimeout)
                    services.PostConfigure<RequestTimeoutOptions>(options =>
                        options.Policies["extension-oauth"] = new RequestTimeoutPolicy { Timeout = TimeSpan.FromMilliseconds(100) });
            });
        });

    private sealed class FixedRemoteIpStartupFilter(IPAddress remoteIpAddress) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                context.Connection.RemoteIpAddress = remoteIpAddress;
                await continuation();
            });
            next(app);
        };
    }

    private sealed class SessionStore(int? signedInMinutesAgo) : IAuthStore
    {
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken ct) => Task.FromResult<AuthSession?>(
            token != "synthetic-session" ? null : new AuthSession(SessionAccount, DateTimeOffset.UtcNow.AddHours(1),
                signedInMinutesAgo is { } minutes ? DateTimeOffset.UtcNow.AddMinutes(-minutes) : null));
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task RevokeSessionAsync(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class OAuthStore(bool barrierForFirstTwoExchanges = false, bool blockUntilCancelled = false, bool consentRequired = true) : IExtensionAuthStore
    {
        private static readonly Guid TransactionId = Guid.Parse("2a6d9c0b-8f1e-4b7a-a3c5-6e9f0d1b2c34");
        public Guid? AuthenticatedAccount { get; private set; }
        private readonly TaskCompletionSource _twoExchanges = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _exchangeCalls;
        private int _revokeCalls;
        private int _consumed;

        public int ExchangeCalls => Volatile.Read(ref _exchangeCalls);
        public int RevokeCalls => Volatile.Read(ref _revokeCalls);
        public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ExtensionAccessToken?> ExchangeCodeAsync(string code, string clientId, string redirectUri, string verifierHash, TimeSpan lifetime, CancellationToken ct)
        {
            var calls = Interlocked.Increment(ref _exchangeCalls);
            if (blockUntilCancelled)
            {
                using var registration = ct.Register(() => CancellationObserved.TrySetResult());
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            if (barrierForFirstTwoExchanges && calls <= 2)
            {
                if (calls == 2) _twoExchanges.TrySetResult();
                await _twoExchanges.Task.WaitAsync(ct);
            }
            if (Interlocked.Exchange(ref _consumed, 1) != 0) return null;
            return new ExtensionAccessToken("synthetic-access-token", DateTimeOffset.UtcNow.Add(lifetime));
        }

        public Task RevokeTokenAsync(string token, CancellationToken ct)
        {
            Interlocked.Increment(ref _revokeCalls);
            return Task.CompletedTask;
        }

        public Task<Guid> StartTransactionAsync(ExtensionAuthorizationRequest request, TimeSpan lifetime, CancellationToken ct) => Task.FromResult(TransactionId);
        public Task<ExtensionAuthTransaction?> GetTransactionAsync(Guid id, CancellationToken ct) => Task.FromResult<ExtensionAuthTransaction?>(
            new(id, DateTimeOffset.UtcNow.AddMinutes(5), AuthenticatedAccount, consentRequired,
                "https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/", "synthetic-state-123", ExtensionAuthOptions.ReadScope, "pocketvault-extension"));
        public Task<bool> AuthenticateTransactionAsync(Guid id, Guid accountId, CancellationToken ct)
        {
            AuthenticatedAccount = accountId;
            return Task.FromResult(true);
        }
        public Task<(bool Success, bool ConsentRequired, ExtensionCode? Code)> CompleteConsentAsync(Guid id, bool consent, string scope, TimeSpan codeLifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task<ExtensionCode?> IssueCodeAsync(Guid id, TimeSpan codeLifetime, CancellationToken ct) =>
            Task.FromResult<ExtensionCode?>(new("synthetic-code", DateTimeOffset.UtcNow.Add(codeLifetime)));
        public Task<ExtensionTokenSession?> ResolveTokenAsync(string token, CancellationToken ct) => Task.FromResult<ExtensionTokenSession?>(
            token == "synthetic-access-token" ? new(Guid.NewGuid(), Guid.NewGuid(), "pocketvault-extension", ExtensionAuthOptions.ReadScope, DateTimeOffset.UtcNow.AddMinutes(5)) : null);
        public Task<IReadOnlyList<Guid>> ListVaultsAsync(Guid accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ExtensionGrant>> ListGrantsAsync(Guid accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RevokeGrantAsync(Guid grantId, Guid accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid> StartManagementTransactionAsync(Guid accountId, Guid grantId, TimeSpan lifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> ConsumeManagementTransactionAsync(Guid id, Guid accountId, Guid grantId, CancellationToken ct) => throw new NotSupportedException();
    }
}
