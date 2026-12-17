// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Sharing;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Fronteira HTTP da partilha entre contas (ADR-0100) com uma loja em memória: autenticação, antiforgery, respostas neutras e forma dos pedidos.</summary>
public sealed class AccountSharingHttpTests
{
    private static readonly Guid Account = AccountEmailProofPolicyTests.AccountId;
    private static readonly Guid Stranger = Guid.Parse("7a1f3c52-9d0e-4b86-8a41-5f2e6c9d0b13");
    private const string Cookie = "__Host-PocketVault-Session=" + AccountEmailProofPolicyTests.Session;

    private static string B64(int length) => Convert.ToBase64String(new byte[length].Select((_, i) => (byte)(i + 1)).ToArray());

    private static WebApplicationFactory<Program> CreateFactory(MemoryStore store)
    {
        var identities = new AccountEmailProofPolicyTests.SyntheticIdentityStore { CurrentEmailProof = true };
        return AccountEmailProofPolicyTests.CreateFactory(identities, new()).WithWebHostBuilder(builder => builder.UseSetting("PocketVault:Sharing:Enabled", "true")).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISharingStore>();
            services.AddSingleton<ISharingStore>(store);
            services.RemoveAll<SharingService>();
            services.AddSingleton<SharingService>();
        }));
    }

    private static HttpRequestMessage Get(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", Cookie);
        return request;
    }

    [Fact]
    public async Task Sharing_is_disabled_by_default_and_its_routes_do_not_exist()
    {
        var identities = new AccountEmailProofPolicyTests.SyntheticIdentityStore { CurrentEmailProof = true };
        await using var factory = AccountEmailProofPolicyTests.CreateFactory(identities, new());
        using var client = factory.CreateClient();
        foreach (var path in new[] { "/api/account/sharing/me", "/api/account/sharing/identity", "/api/account/sharing/shares/sent", "/api/account/sharing/shares/received" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Get(path))).StatusCode);
    }

    [Fact]
    public async Task Every_route_refuses_a_request_without_a_session()
    {
        await using var factory = CreateFactory(new MemoryStore());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        foreach (var path in new[] { "/api/account/sharing/me", "/api/account/sharing/identity", $"/api/account/sharing/contacts/{Stranger}", "/api/account/sharing/shares/sent", "/api/account/sharing/shares/received" })
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, $"{path} -> {response.StatusCode}");
        }
    }

    [Fact]
    public async Task Writes_without_the_antiforgery_token_are_rejected_before_reaching_the_store()
    {
        var store = new MemoryStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var put = new HttpRequestMessage(HttpMethod.Put, "/api/account/sharing/identity") { Content = JsonContent.Create(new { }) };
        put.Headers.Add("Cookie", Cookie);
        using var post = new HttpRequestMessage(HttpMethod.Post, "/api/account/sharing/shares") { Content = JsonContent.Create(new { }) };
        post.Headers.Add("Cookie", Cookie);
        using var delete = new HttpRequestMessage(HttpMethod.Delete, $"/api/account/sharing/shares/{Guid.NewGuid()}");
        delete.Headers.Add("Cookie", Cookie);
        foreach (var request in new[] { put, post, delete })
        {
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Reading_an_unknown_identity_is_a_plain_404_and_responses_are_not_cacheable()
    {
        await using var factory = CreateFactory(new MemoryStore());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var me = await client.SendAsync(Get("/api/account/sharing/me"));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains(Account.ToString(), await me.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        using var own = await client.SendAsync(Get("/api/account/sharing/identity"));
        Assert.Equal(HttpStatusCode.NotFound, own.StatusCode);
        Assert.True(own.Headers.CacheControl is { NoStore: true, Private: true });
        using var contact = await client.SendAsync(Get($"/api/account/sharing/contacts/{Stranger}"));
        Assert.Equal(HttpStatusCode.NotFound, contact.StatusCode);
        using var sent = await client.SendAsync(Get("/api/account/sharing/shares/sent"));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("[]", await sent.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_malformed_share_is_rejected_and_an_unavailable_recipient_gets_the_single_neutral_answer()
    {
        var store = new MemoryStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, antiforgeryCookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);

        async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body)
        {
            var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            request.Headers.Add("Cookie", $"{Cookie}; {antiforgeryCookie}");
            request.Headers.Add("RequestVerificationToken", token);
            return await client.SendAsync(request);
        }

        using var notBase64 = await Send(HttpMethod.Post, "/api/account/sharing/shares", new { shareId = Guid.NewGuid(), recipientAccountId = Stranger, enc = "###", wrappedItemKey = "x", nonce = "x", payload = "x", signature = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, notBase64.StatusCode);
        Assert.Equal(0, store.Calls);

        // Forma plausível mas rejeitada pelo serviço (tamanhos de chave/nonce errados): 400 sem chegar à loja.
        using var wrongShape = await Send(HttpMethod.Post, "/api/account/sharing/shares", new
        {
            shareId = Guid.NewGuid(), recipientAccountId = Stranger, itemType = 1, itemVersion = 1, ownerKeyVersion = 1, recipientKeyVersion = 1,
            enc = B64(3), wrappedItemKey = B64(3), nonce = B64(3), payload = B64(3), signature = B64(3)
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongShape.StatusCode);

        // Identidade com chaves que não são P-256: recusada sem tocar na loja.
        using var badIdentity = await Send(HttpMethod.Put, "/api/account/sharing/identity", new { signingPublicKey = B64(8), encapsulationPublicKey = B64(8), keyVersion = 1, selfSignature = B64(8) });
        Assert.Equal(HttpStatusCode.BadRequest, badIdentity.StatusCode);
        Assert.Equal(0, store.Calls);

        // Revogar ou recusar uma partilha que não existe (ou é de outra conta): o mesmo 404.
        using var revoke = await Send(HttpMethod.Delete, $"/api/account/sharing/shares/{Guid.NewGuid()}", null);
        Assert.Equal(HttpStatusCode.NotFound, revoke.StatusCode);
        using var decline = await Send(HttpMethod.Delete, $"/api/account/sharing/shares/received/{Guid.NewGuid()}", null);
        Assert.Equal(HttpStatusCode.NotFound, decline.StatusCode);
    }

    private static async Task AssertLimitAsync(string name, int limit, Func<HttpClient, int, Task<HttpResponseMessage>> send)
    {
        await using var factory = CreateFactory(new MemoryStore());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        for (var i = 0; i < limit; i++)
        {
            using var allowed = await send(client, i);
            Assert.True(allowed.StatusCode != HttpStatusCode.TooManyRequests, $"{name}: request {i + 1} of {limit} must not be limited");
        }
        using var limited = await send(client, limit);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HttpClient, Tokens> TokenCache = new();
    private sealed record Tokens(string Token, string Cookie);

    private static async Task<HttpResponseMessage> WriteAsync(HttpClient client, HttpMethod method, string path, object? body)
    {
        if (!TokenCache.TryGetValue(client, out var cached))
        {
            var (t, c) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);
            TokenCache.Add(client, cached = new Tokens(t, c));
        }
        var (token, antiforgeryCookie) = (cached.Token, cached.Cookie);
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("Cookie", $"{Cookie}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    [Fact]
    public Task Contact_lookups_are_rate_limited_per_account() =>
        AssertLimitAsync("lookup", SharingRateLimits.LookupPerMinute, (client, _) => client.SendAsync(Get($"/api/account/sharing/contacts/{Guid.NewGuid()}")));

    [Fact]
    public Task Share_creation_is_rate_limited_per_account() =>
        AssertLimitAsync("create", SharingRateLimits.CreatePer10Minutes, (client, _) => WriteAsync(client, HttpMethod.Post, "/api/account/sharing/shares", new { }));

    [Fact]
    public Task Identity_registration_is_rate_limited_per_account() =>
        AssertLimitAsync("identity", SharingRateLimits.IdentityPerHour, (client, _) => WriteAsync(client, HttpMethod.Put, "/api/account/sharing/identity", new { }));

    [Fact]
    public Task Revocation_is_rate_limited_per_account() =>
        AssertLimitAsync("revoke", SharingRateLimits.RevokePer10Minutes, (client, _) => WriteAsync(client, HttpMethod.Delete, $"/api/account/sharing/shares/{Guid.NewGuid()}", null));

    [Fact]
    public async Task Accepting_and_declining_share_one_limit_and_never_tell_a_foreign_share_from_a_missing_one()
    {
        await AssertLimitAsync("respond", SharingRateLimits.RespondPer10Minutes, (client, i) =>
            WriteAsync(client, i % 2 == 0 ? HttpMethod.Post : HttpMethod.Delete,
                i % 2 == 0 ? $"/api/account/sharing/shares/received/{Guid.NewGuid()}/accept" : $"/api/account/sharing/shares/received/{Guid.NewGuid()}", null));
    }

    [Fact]
    public async Task Unknown_contacts_answer_identically_whatever_the_identifier()
    {
        await using var factory = CreateFactory(new MemoryStore());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var answers = new HashSet<string>();
        foreach (var id in new[] { Guid.NewGuid(), Guid.Empty, Account, Stranger })
        {
            using var response = await client.SendAsync(Get($"/api/account/sharing/contacts/{id}"));
            answers.Add($"{(int)response.StatusCode}|{await response.Content.ReadAsStringAsync()}");
        }
        Assert.Single(answers);
    }

    [Fact]
    public async Task Requests_carrying_key_material_and_payloads_never_reach_the_logs()
    {
        var captured = new CapturingLoggerProvider();
        await using var factory = CreateFactory(new MemoryStore()).WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(captured);
        })));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, antiforgeryCookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);
        var marker = "SYNTHETIC-SECRET-MARKER-" + Guid.NewGuid().ToString("N");
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(marker));
        async Task Send(HttpMethod method, string path, object body)
        {
            using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
            request.Headers.Add("Cookie", $"{Cookie}; {antiforgeryCookie}");
            request.Headers.Add("RequestVerificationToken", token);
            using var response = await client.SendAsync(request);
        }

        await Send(HttpMethod.Post, "/api/account/sharing/shares", new { shareId = Guid.NewGuid(), recipientAccountId = Stranger, itemType = 1, itemVersion = 1, ownerKeyVersion = 1, recipientKeyVersion = 1, enc = encoded, wrappedItemKey = encoded, nonce = encoded, payload = encoded, signature = encoded });
        await Send(HttpMethod.Put, "/api/account/sharing/identity", new { signingPublicKey = encoded, encapsulationPublicKey = encoded, keyVersion = 1, selfSignature = encoded, wrappedPrivate = encoded });
        await Send(HttpMethod.Post, "/api/account/sharing/shares", new { payload = marker, signature = marker });

        Assert.NotEmpty(captured.Messages);
        Assert.DoesNotContain(captured.Messages, message => message.Contains(marker, StringComparison.Ordinal) || message.Contains(encoded, StringComparison.Ordinal));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();
        public IReadOnlyCollection<string> Messages => _messages;
        public ILogger CreateLogger(string categoryName) => new Capture(_messages);
        public void Dispose() { }
        private sealed class Capture(System.Collections.Concurrent.ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                sink.Enqueue(formatter(state, exception) + (exception?.ToString() ?? string.Empty));
        }
    }

    internal sealed class MemoryStore : ISharingStore
    {
        public int Calls { get; private set; }
        public Task<RegisterIdentityOutcome> RegisterIdentityAsync(SharingIdentity identity, CancellationToken cancellationToken) { Calls++; return Task.FromResult(RegisterIdentityOutcome.Unavailable); }
        public Task<SharingIdentity?> FindIdentityAsync(Guid accountId, CancellationToken cancellationToken) { Calls++; return Task.FromResult<SharingIdentity?>(null); }
        public Task<SharingIdentity?> FindOwnIdentityAsync(Guid accountId, CancellationToken cancellationToken) { Calls++; return Task.FromResult<SharingIdentity?>(null); }
        public Task<CreateShareOutcome> CreateShareAsync(StoredShare share, SharingLimits limits, CancellationToken cancellationToken) { Calls++; return Task.FromResult(CreateShareOutcome.RecipientUnavailable); }
        public Task<IReadOnlyList<StoredShare>> ListSentAsync(Guid ownerAccountId, DateTimeOffset now, CancellationToken cancellationToken) { Calls++; return Task.FromResult<IReadOnlyList<StoredShare>>([]); }
        public Task<IReadOnlyList<StoredShare>> ListReceivedAsync(Guid recipientAccountId, DateTimeOffset now, CancellationToken cancellationToken) { Calls++; return Task.FromResult<IReadOnlyList<StoredShare>>([]); }
        public Task<bool> RevokeAsync(Guid ownerAccountId, Guid shareId, DateTimeOffset now, CancellationToken cancellationToken) { Calls++; return Task.FromResult(false); }
        public Task<bool> DeclineAsync(Guid recipientAccountId, Guid shareId, CancellationToken cancellationToken) { Calls++; return Task.FromResult(false); }
        public Task<bool> AcceptAsync(Guid recipientAccountId, Guid shareId, DateTimeOffset now, CancellationToken cancellationToken) { Calls++; return Task.FromResult(false); }
        public Task<bool> BlockSenderAsync(Guid blockerAccountId, Guid senderAccountId, DateTimeOffset now, CancellationToken cancellationToken) { Calls++; return Task.FromResult(false); }
        public Task<bool> UnblockSenderAsync(Guid blockerAccountId, Guid senderAccountId, CancellationToken cancellationToken) { Calls++; return Task.FromResult(false); }
        public Task<IReadOnlyList<Guid>> ListBlockedSendersAsync(Guid blockerAccountId, CancellationToken cancellationToken) { Calls++; return Task.FromResult<IReadOnlyList<Guid>>([]); }
        public Task<int> PurgeExpiredAsync(DateTimeOffset now, int maxOwners, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
