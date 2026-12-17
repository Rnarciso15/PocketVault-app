// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.IntegrationTests;

public sealed class FeedbackHttpSecurityTests
{
    [Fact]
    public async Task Public_submission_requires_antiforgery_and_returns_private_receipt_without_echoing_content()
    {
        var store = new Store();
        await using var factory = Factory(store);
        using var client = Client(factory);
        var body = Req("Synthetic private message") with { Email = "synthetic@example.invalid", ConsentToPublish = true, UsageContext = "desktop",
            Ratings = new(Usability: 5), GuidanceNeeded = "recovery", ImprovementPriority = "instructions" };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/feedback", body)).StatusCode);
        var csrf = await Token(client);
        client.DefaultRequestHeaders.Add("RequestVerificationToken", csrf);
        using var response = await client.PostAsJsonAsync("/api/feedback", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(body.Comment, json); Assert.DoesNotContain(body.Email!, json);
        using var result = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("withdrawalToken").ValueKind);
        var entry = Assert.Single(store.Entries);
        Assert.False(entry.ConsentToPublish);
        Assert.Equal("desktop", entry.UsageContext);
        Assert.Equal(5, entry.Ratings.Usability);
        Assert.Equal("recovery", entry.GuidanceNeeded);
        Assert.Equal("instructions", entry.ImprovementPriority);
    }

    [Fact]
    public async Task Support_receipt_reports_queueing_and_only_returns_the_request_reference()
    {
        var store = new Store();
        var notification = new Notification(confirmationQueued: true);
        await using var factory = Factory(store).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ISupportNotification>();
                services.AddSingleton<ISupportNotification>(notification);
            }));
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("RequestVerificationToken", await Token(client));
        var request = new SupportRequest("synthetic@example.invalid", "Synthetic subject", "technical", "Synthetic support message", Locale: "en");
        using var response = await client.PostAsJsonAsync("/api/support", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(request.Email, json);
        Assert.DoesNotContain(request.Message, json);
        using var receipt = JsonDocument.Parse(json);
        var entry = Assert.Single(store.Entries);
        Assert.Equal(entry.Id, receipt.RootElement.GetProperty("id").GetGuid());
        Assert.True(receipt.RootElement.GetProperty("confirmationQueued").GetBoolean());
        Assert.Equal((entry.Id, request.Email, request.Locale), notification.Confirmation);
    }

    [Fact]
    public async Task Invalid_fields_honeypot_and_payload_limit_never_write_to_store()
    {
        var store = new Store();
        await using var factory = Factory(store); using var client = Client(factory);
        client.DefaultRequestHeaders.Add("RequestVerificationToken", await Token(client));
        foreach (var body in new[] { Req("Synthetic") with { Rating = null }, Req("Synthetic") with { Rating = 6 }, Req("Synthetic") with { Website = "spam" }, Req("Synthetic") with { TwoFactor = "maybe" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/feedback", body)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsJsonAsync("/api/feedback", Req(new string('x', 40_000)))).StatusCode);
        Assert.Empty(store.Entries);
    }

    [Fact]
    public async Task Anonymous_routes_are_rate_limited()
    {
        await using var factory = Factory(new Store()); using var client = Client(factory);
        client.DefaultRequestHeaders.Add("RequestVerificationToken", await Token(client));
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/feedback", Req("Synthetic"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/feedback", Req("Synthetic"))).StatusCode);
    }

    [Theory]
    [InlineData("/api/admin/feedback")]
    [InlineData("/api/admin/feedback/statistics")]
    [InlineData("/api/admin/feedback/export")]
    public async Task Anonymous_users_cannot_read_private_data(string path)
    {
        await using var factory = Factory(new Store()); using var client = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Administrative_permission_mfa_csrf_and_explicit_confirmation_are_enforced()
    {
        var admin = new Identity(); var store = new Store();
        await using var factory = Factory(store, admin); using var client = Client(factory);
        client.DefaultRequestHeaders.Add("Cookie", "__Host-PocketVault-Admin=" + new string('A', 43));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/feedback")).StatusCode);
        admin.Permissions = AdminPermission.CustomerSupportRead | AdminPermission.CustomerSupportOperate;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/feedback")).StatusCode);
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/admin/feedback/{id}/status", new { status = "resolved" })).StatusCode);
        client.DefaultRequestHeaders.Add("RequestVerificationToken", await Token(client));
        admin.RecentMfa = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/admin/feedback/{id}/testimonial", new { published = true, confirm = true })).StatusCode);
        admin.RecentMfa = true;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/admin/feedback/{id}/testimonial", new { published = true, confirm = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/admin/feedback/{id}/testimonial", new { published = false, confirm = true })).StatusCode);
    }

    [Fact]
    public async Task Withdrawal_and_public_listing_are_never_cached_and_do_not_expose_private_fields()
    {
        var store = new Store(); await using var factory = Factory(store); using var client = Client(factory);
        client.DefaultRequestHeaders.Add("RequestVerificationToken", await Token(client));
        using var submit = await client.PostAsJsonAsync("/api/feedback", Req("Synthetic") with { Email = "synthetic@example.invalid", ConsentToPublish = true });
        using var json = JsonDocument.Parse(await submit.Content.ReadAsStringAsync());
        using var response = await client.GetAsync("/api/testimonials");
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.DoesNotContain("email", await response.Content.ReadAsStringAsync());
        using var withdrawal = await client.PostAsJsonAsync("/api/feedback/withdraw-consent", new { id = json.RootElement.GetProperty("id").GetGuid(), withdrawalToken = new string('a', 64) });
        Assert.Equal(HttpStatusCode.OK, withdrawal.StatusCode); Assert.True(withdrawal.Headers.CacheControl!.NoStore); Assert.True(store.Withdrawn);
    }

    [Fact]
    public async Task Authorized_admin_export_returns_utf8_bom_csv()
    {
        var admin = new Identity { Permissions = AdminPermission.CustomerSupportRead };
        await using var factory = Factory(new Store(), admin);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("Cookie", "__Host-PocketVault-Admin=" + new string('A', 43));

        using var response = await client.GetAsync("/api/admin/feedback/export");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.StartsWith("id,kind,category,status", Encoding.UTF8.GetString(bytes[3..]));
    }

    internal static FeedbackRequest Req(string comment) =>
        new("experience", comment, 4, Insecure: "Synthetic insecure", TwoFactor: "yes", TwoFactorWhy: "Synthetic why", Language: "partly", LanguageWhy: "Synthetic language", SubmissionToken: Guid.NewGuid().ToString("N"));
    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });
    private static async Task<string> Token(HttpClient client)
    {
        using var result = await client.GetAsync("/api/feedback/token");
        result.EnsureSuccessStatusCode();
        if (result.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            var existing = client.DefaultRequestHeaders.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : "";
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", new[] { existing }.Where(v => v.Length > 0).Concat(cookies.Select(c => c.Split(';')[0]))));
        }
        using var json = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("requestToken").GetString()!;
    }
    private static WebApplicationFactory<Program> Factory(Store store, Identity? admin = null) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        IsolatedWebTestHost.Configure(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFeedbackStore>(); services.AddSingleton<IFeedbackStore>(store);
            services.RemoveAll<ISupportNotification>(); services.AddSingleton<ISupportNotification>(new Notification());
            services.RemoveAll<IFeedbackSubmissionTokens>(); services.AddSingleton<IFeedbackSubmissionTokens>(new FeedbackTestTokens());
            services.RemoveAll<IAdminIdentityStore>(); services.AddSingleton<IAdminIdentityStore>(admin ?? new Identity());
        });
    });
    private sealed class Identity : IAdminIdentityStore
    {
        internal AdminPermission Permissions { get; set; } = 0;
        internal bool RecentMfa { get; set; } = true;
        public Task<AdminSession?> ResolveAsync(string token, CancellationToken ct) => Task.FromResult<AdminSession?>(new(Guid.NewGuid(), Permissions, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddMinutes(RecentMfa ? 0 : -10)));
        public Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct) => Task.CompletedTask;
        public Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct) => Task.CompletedTask;
        public Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct) => throw new NotSupportedException();
        public Task RevokeAsync(string token, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class Notification(bool confirmationQueued = false) : ISupportNotification
    {
        public (Guid Id, string Email, string? Locale) Confirmation { get; private set; }

        public Task NotifyAsync(Guid requestId, CancellationToken ct) => Task.CompletedTask;

        public Task<bool> ConfirmAsync(Guid requestId, string email, string? locale, CancellationToken ct)
        {
            Confirmation = (requestId, email, locale);
            return Task.FromResult(confirmationQueued);
        }
    }
    private sealed class Store : IFeedbackStore
    {
        internal List<FeedbackEntry> Entries { get; } = [];
        internal bool Withdrawn { get; private set; }
        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) { Entries.Add(entry.Entry); return Task.CompletedTask; }
        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => Task.FromResult(new FeedbackPage(Entries, Entries.Count));
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(Entries.FirstOrDefault(e => e.Id == id));
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> WithdrawAsync(Guid id, byte[] hash, CancellationToken ct) { Withdrawn = true; return Task.FromResult(true); }
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PublicTestimonial>>([]);
        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) => Task.FromResult(new FeedbackStatistics(days, 0, 0, null, 0, 0, 0, 0, [], [], [], [], [], [], 0, null, []));
        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(0);
    }
}
