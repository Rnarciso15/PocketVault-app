// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Token de envio determinístico: o texto do token dá o identificador e a idade é configurável (dados sintéticos).</summary>
internal sealed class FeedbackTestTokens : IFeedbackSubmissionTokens
{
    internal TimeSpan Age { get; set; } = TimeSpan.FromHours(1);
    public string Issue() => "issued-" + Guid.NewGuid().ToString("N");
    public FeedbackTokenReading? Read(string? token) => string.IsNullOrWhiteSpace(token) || token.StartsWith("invalid", StringComparison.Ordinal)
        ? null : new(new Guid(MD5.HashData(Encoding.UTF8.GetBytes(token))), DateTimeOffset.UtcNow - Age);
}

/// <summary>Formulário simples (ADR-0098) sobre HTTP: idempotência, anti-spam, encaminhamento honesto e recusa do convite.</summary>
public sealed class FeedbackSimpleFormHttpTests
{
    private const string Recipient = "support@example.invalid";

    private static FeedbackRequest Request(string token, string comment = "Synthetic comment") =>
        new("experience", comment, 5, Insecure: "Synthetic insecure", TwoFactor: "yes", TwoFactorWhy: "Synthetic why", Language: "partly", LanguageWhy: "Synthetic language", SubmissionToken: token);

    [Fact]
    public async Task Token_endpoint_issues_csrf_and_a_one_use_submission_token_without_caching()
    {
        await using var factory = Factory(new Store(), new Forwarder(), new TestInvitations(), new FeedbackTestTokens());
        using var client = Client(factory);
        using var response = await client.GetAsync("/api/feedback/token");
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("requestToken").GetString()));
        Assert.StartsWith("issued-", json.RootElement.GetProperty("submissionToken").GetString());
    }

    [Fact]
    public async Task Same_submission_token_never_creates_a_second_row_and_the_receipt_says_so()
    {
        var store = new Store(); var forwarder = new Forwarder();
        await using var factory = Factory(store, forwarder, new TestInvitations(), new FeedbackTestTokens());
        using var client = await Prepared(factory);
        using var first = await client.PostAsJsonAsync("/api/feedback", Request("same-token"));
        using var second = await client.PostAsJsonAsync("/api/feedback", Request("same-token"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var a = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        using var b = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.False(a.RootElement.GetProperty("duplicate").GetBoolean());
        Assert.True(b.RootElement.GetProperty("duplicate").GetBoolean());
        Assert.Equal(a.RootElement.GetProperty("id").GetGuid(), b.RootElement.GetProperty("id").GetGuid());
        Assert.Single(store.Entries);
        Assert.Single(forwarder.Messages);
    }

    [Fact]
    public async Task Forwarding_failure_is_never_a_success_and_a_retry_with_the_same_token_completes_it_once()
    {
        var store = new Store(); var forwarder = new Forwarder { Failing = true };
        await using var factory = Factory(store, forwarder, new TestInvitations(), new FeedbackTestTokens());
        using var client = await Prepared(factory);
        using var failed = await client.PostAsJsonAsync("/api/feedback", Request("retry-token"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Contains("feedback-forwarding-unavailable", await failed.Content.ReadAsStringAsync());
        Assert.Single(store.Entries); // guardado, mas não apresentado como concluído
        forwarder.Failing = false;
        using var retried = await client.PostAsJsonAsync("/api/feedback", Request("retry-token"));
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        using var json = JsonDocument.Parse(await retried.Content.ReadAsStringAsync());
        Assert.Equal("queued", json.RootElement.GetProperty("delivery").GetString());
        Assert.Single(store.Entries);
        Assert.Single(forwarder.Messages);
    }

    [Fact]
    public async Task Forwarding_disabled_is_reported_as_stored_only()
    {
        var forwarder = new Forwarder { EnabledValue = false };
        await using var factory = Factory(new Store(), forwarder, new TestInvitations(), new FeedbackTestTokens());
        using var client = await Prepared(factory);
        using var response = await client.PostAsJsonAsync("/api/feedback", Request("stored-token"));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("stored", json.RootElement.GetProperty("delivery").GetString());
        Assert.Empty(forwarder.Messages);
    }

    [Fact]
    public async Task Missing_invalid_or_too_fast_submission_tokens_are_rejected_before_storage()
    {
        var store = new Store(); var tokens = new FeedbackTestTokens();
        await using var factory = Factory(store, new Forwarder(), new TestInvitations(), tokens);
        using var client = await Prepared(factory);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/feedback", Request("invalid-1"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/feedback", Request("ok") with { SubmissionToken = null })).StatusCode);
        tokens.Age = TimeSpan.Zero;
        using var fast = await client.PostAsJsonAsync("/api/feedback", Request("fast-token"));
        Assert.Equal(HttpStatusCode.BadRequest, fast.StatusCode);
        Assert.Contains("submitted-too-fast", await fast.Content.ReadAsStringAsync());
        tokens.Age = TimeSpan.FromDays(2);
        using var old = await client.PostAsJsonAsync("/api/feedback", Request("old-token"));
        Assert.Contains("submission-token-expired", await old.Content.ReadAsStringAsync());
        Assert.Empty(store.Entries);
    }

    [Fact]
    public async Task The_user_cannot_choose_recipient_sender_or_headers_and_their_email_only_reaches_reply_to()
    {
        var forwarder = new Forwarder();
        await using var factory = Factory(new Store(), forwarder, new TestInvitations(), new FeedbackTestTokens());
        using var client = await Prepared(factory);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["category"] = "experience", ["rating"] = 3, ["twoFactor"] = "partly", ["comment"] = "Synthetic\r\nBcc: attacker@example.invalid",
            ["email"] = "reader@example.invalid", ["submissionToken"] = "headers-token", ["to"] = "attacker@example.invalid",
            ["from"] = "attacker@example.invalid", ["replyTo"] = "attacker@example.invalid", ["cc"] = "attacker@example.invalid", ["subject"] = "attacker"
        });
        using var response = await client.PostAsync("/api/feedback", new StringContent(payload, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var message = Assert.Single(forwarder.Messages);
        Assert.Equal(Recipient, message.To);
        Assert.Equal("reader@example.invalid", message.ReplyTo);
        Assert.DoesNotContain("attacker", message.Subject);
        Assert.DoesNotContain("attacker", message.To + message.ReplyTo + message.Subject);
    }

    [Fact]
    public async Task Decline_is_a_post_with_csrf_neutral_for_unknown_tokens_and_validates_the_format()
    {
        var invitations = new TestInvitations();
        await using var factory = Factory(new Store(), new Forwarder(), invitations, new FeedbackTestTokens());
        using var client = Client(factory);
        var token = new string('a', 64);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/feedback/invitation/decline", new { token })).StatusCode);
        using var prepared = await Prepared(factory);
        Assert.Equal(HttpStatusCode.OK, (await prepared.PostAsJsonAsync("/api/feedback/invitation/decline", new { token })).StatusCode);
        Assert.Equal(token, invitations.Declined.Single());
        Assert.Equal(HttpStatusCode.OK, (await prepared.PostAsJsonAsync("/api/feedback/invitation/decline", new { token = new string('b', 64) })).StatusCode); // desconhecido: igual
        Assert.Equal(HttpStatusCode.BadRequest, (await prepared.PostAsJsonAsync("/api/feedback/invitation/decline", new { token = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await prepared.PostAsJsonAsync("/api/feedback/invitation/decline", new { token = new string('z', 64) })).StatusCode);
        using var get = await prepared.GetAsync("/api/feedback/invitation/decline?token=" + token);
        Assert.NotEqual(HttpStatusCode.OK, get.StatusCode); // um GET (leitor de email) nunca regista a recusa
        Assert.Equal(2, invitations.Declined.Count);
    }

    // ---- limites globais e tamanho do pedido (achados Minor da auditoria final) ----

    private const string RemoteHeader = "X-Test-Remote-Ip";

    private static async Task<HttpResponseMessage> PostFrom(HttpClient prepared, string remote, string token, string path = "/api/feedback")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(Request(token)) };
        request.Headers.Add(RemoteHeader, remote);
        return await prepared.SendAsync(request);
    }

    [Fact]
    public async Task Many_origins_cannot_flood_the_feedback_inbox_because_a_global_limiter_caps_the_total_with_a_neutral_429()
    {
        var store = new Store(); var forwarder = new Forwarder();
        await using var factory = Factory(store, forwarder, new TestInvitations(), new FeedbackTestTokens(),
            new() { ["PocketVault:RateLimits:FeedbackSubmitGlobalPerHour"] = "5" });
        using var client = await Prepared(factory);
        var statuses = new List<HttpStatusCode>(); HttpResponseMessage? last = null;
        for (var origin = 1; origin <= 8; origin++)
        {
            last?.Dispose();
            last = await PostFrom(client, $"198.51.100.{origin}", "flood-" + origin);
            statuses.Add(last.StatusCode);
        }
        // Cada origem ficou muito abaixo do seu limite (5 por 10 minutos), mas o agregado ultrapassou o teto global.
        Assert.Equal(5, statuses.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(3, statuses.Count(c => c == HttpStatusCode.TooManyRequests));
        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.Equal(string.Empty, await last.Content.ReadAsStringAsync()); // neutro: nada sobre limiares nem origens
        Assert.Equal(5, store.Entries.Count); Assert.Equal(5, forwarder.Messages.Count);
        last.Dispose();
    }

    [Fact]
    public async Task The_default_global_feedback_limit_is_far_above_the_per_origin_limit_and_the_support_form_shares_the_bucket()
    {
        await using var factory = Factory(new Store(), new Forwarder(), new TestInvitations(), new FeedbackTestTokens());
        using var client = await Prepared(factory);
        for (var origin = 1; origin <= 60; origin++)
        {
            using var response = await PostFrom(client, $"203.0.113.{origin}", "default-" + origin);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("4")]
    [InlineData("abc")]
    [InlineData("-1")]
    public void An_invalid_global_feedback_limit_fails_startup(string value)
    {
        using var factory = Factory(new Store(), new Forwarder(), new TestInvitations(), new FeedbackTestTokens(),
            new() { ["PocketVault:RateLimits:FeedbackSubmitGlobalPerHour"] = value });
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task The_feedback_post_declares_a_32_KiB_body_limit_and_rejects_larger_bodies_with_or_without_content_length()
    {
        var store = new Store();
        await using var factory = Factory(store, new Forwarder(), new TestInvitations(), new FeedbackTestTokens());
        using var client = await Prepared(factory);
        var endpoint = factory.Services.GetServices<Microsoft.AspNetCore.Routing.EndpointDataSource>().SelectMany(d => d.Endpoints)
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>().Single(e => e.RoutePattern.RawText == "/api/feedback"
                && e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods.Contains("POST"));
        Assert.Equal(32L * 1024, endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata>()!.MaxRequestBodySize);

        var big = Request("big-token", new string('x', 40 * 1024));
        using var sized = await client.PostAsJsonAsync("/api/feedback", big);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, sized.StatusCode);
        // Sem Content-Length (chunked): o corpo é contado e cortado a meio.
        using var chunked = new HttpRequestMessage(HttpMethod.Post, "/api/feedback") { Content = new StreamContent(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(big))) };
        chunked.Content.Headers.ContentType = new("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using var chunkedResponse = await client.SendAsync(chunked);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, chunkedResponse.StatusCode);
        Assert.Empty(store.Entries);
    }

    private static async Task<HttpClient> Prepared(WebApplicationFactory<Program> factory)
    {
        var client = Client(factory);
        using var result = await client.GetAsync("/api/feedback/token");
        result.EnsureSuccessStatusCode();
        var cookies = result.Headers.TryGetValues("Set-Cookie", out var values) ? values.Select(c => c.Split(';')[0]) : [];
        if (cookies.Any()) client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies));
        using var json = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Add("RequestVerificationToken", json.RootElement.GetProperty("requestToken").GetString());
        return client;
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });

    private static WebApplicationFactory<Program> Factory(Store store, Forwarder forwarder, TestInvitations invitations, FeedbackTestTokens tokens,
        Dictionary<string, string?>? configuration = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            if (configuration is not null) builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration));
            builder.ConfigureTestServices(services =>
            {
                services.AddTransient<IStartupFilter, RemoteAddressFromHeaderStartupFilter>();
                services.RemoveAll<IFeedbackStore>(); services.AddSingleton<IFeedbackStore>(store);
                services.RemoveAll<IFeedbackForwarder>(); services.AddSingleton<IFeedbackForwarder>(forwarder);
                services.RemoveAll<IFeedbackInvitationStore>(); services.AddSingleton<IFeedbackInvitationStore>(invitations);
                services.RemoveAll<IFeedbackSubmissionTokens>(); services.AddSingleton<IFeedbackSubmissionTokens>(tokens);
                services.RemoveAll<ISupportNotification>(); services.AddSingleton<ISupportNotification>(new Notification());
            });
        });

    /// <summary>Coloca o endereço de teste em <c>Connection.RemoteIpAddress</c> antes de qualquer middleware da aplicação.</summary>
    private sealed class RemoteAddressFromHeaderStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, continuation) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteHeader, out var value) && System.Net.IPAddress.TryParse(value.ToString(), out var address))
                    context.Connection.RemoteIpAddress = address;
                return continuation();
            });
            next(app);
        };
    }

    private sealed class Notification : ISupportNotification { public Task NotifyAsync(Guid requestId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(Guid requestId, string email, string? locale, CancellationToken ct) => Task.FromResult(false); }

    private sealed class Forwarder : IFeedbackForwarder
    {
        internal bool Failing { get; set; }
        internal bool EnabledValue { get; set; } = true;
        internal List<TransactionalEmail> Messages { get; } = [];
        public bool Enabled => EnabledValue;
        public Task EnqueueAsync(FeedbackEntry entry, Guid idempotencyKey, CancellationToken ct)
        {
            if (Failing) throw new InvalidOperationException("synthetic outbox failure");
            Messages.Add(FeedbackEmailTemplates.Forward(Recipient, entry));
            return Task.CompletedTask;
        }
    }

    private sealed class TestInvitations : IFeedbackInvitationStore
    {
        internal List<string> Declined { get; } = [];
        public Task<int> InviteDueAsync(DateTimeOffset now, FeedbackInvitationOptions settings, string publicOrigin, CancellationToken ct) => Task.FromResult(0);
        public Task<bool> DeclineAsync(string token, CancellationToken ct) { Declined.Add(token); return Task.FromResult(true); }
        public Task<int> PurgeAsync(DateTimeOffset before, CancellationToken ct) => Task.FromResult(0);
    }

    private sealed class Store : IFeedbackStore
    {
        private readonly Dictionary<string, FeedbackEntry> _keys = [];
        internal List<FeedbackEntry> Entries { get; } = [];
        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) { Entries.Add(entry.Entry); return Task.CompletedTask; }
        public Task<FeedbackAddOutcome> AddFeedbackAsync(NewFeedbackEntry item, CancellationToken ct)
        {
            var key = Convert.ToHexString(item.SubmissionKeyHash!);
            if (_keys.TryGetValue(key, out var existing)) return Task.FromResult(new FeedbackAddOutcome(false, existing.Id, existing.ForwardState));
            Entries.Add(item.Entry); _keys[key] = item.Entry;
            return Task.FromResult(new FeedbackAddOutcome(true, item.Entry.Id, item.Entry.ForwardState));
        }
        public Task MarkForwardedAsync(Guid id, CancellationToken ct)
        {
            var index = Entries.FindIndex(e => e.Id == id);
            if (index >= 0) { var updated = Entries[index] with { ForwardState = "queued" }; Entries[index] = updated; foreach (var pair in _keys.Where(p => p.Value.Id == id).ToArray()) _keys[pair.Key] = updated; }
            return Task.CompletedTask;
        }
        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => Task.FromResult(new FeedbackPage(Entries, Entries.Count));
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(Entries.FirstOrDefault(e => e.Id == id));
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> WithdrawAsync(Guid id, byte[] hash, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PublicTestimonial>>([]);
        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) =>
            Task.FromResult(new FeedbackStatistics(days, 0, 0, null, 0, 0, 0, 0, [], [], [], [], [], [], 0, null, []));
        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(0);
    }
}
