// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Administration;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminDenialPipelineHttpTests
{
    [Fact]
    public async Task Mixed_customer_credentials_are_audited_once_without_persisting_the_credential()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/beta/summary");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-customer-token");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.CustomerCredentialsRejected], factory.Audit.Events);
    }

    [Fact]
    public async Task Mixed_customer_session_cookie_is_audited_without_persisting_the_cookie()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/beta/summary");
        request.Headers.Add("Cookie", "__Host-PocketVault-Session=synthetic-customer-cookie");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.CustomerCredentialsRejected], factory.Audit.Events);
    }

    [Fact]
    public async Task Invalid_admin_session_token_is_audited_as_authentication_required()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/beta/summary");
        request.Headers.Add("Cookie", "__Host-PocketVault-Admin=invalid-synthetic-token");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.AuthenticationRequired], factory.Audit.Events);
    }

    [Fact]
    public async Task Anonymous_admin_request_is_audited_as_authentication_required()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

        using var response = await client.GetAsync("/api/admin/beta/summary");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.AuthenticationRequired], factory.Audit.Events);
        Assert.Null(Assert.Single(factory.Audit.Records).AdministratorId);
    }

    [Fact]
    public async Task Permission_denial_records_the_authenticated_administrator()
    {
        await using var factory = Factory();
        var administratorId = Guid.NewGuid();
        factory.Audit.Session = Session(administratorId, AdminPermission.AdminRead, DateTimeOffset.UtcNow);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = AuthenticatedRequest(HttpMethod.Get, "/api/admin/beta/summary");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var row = Assert.Single(factory.Audit.Records);
        Assert.Equal(AdminHttpDenialEvent.PermissionDenied, row.Event);
        Assert.Equal(administratorId, row.AdministratorId);
        Assert.NotEqual(Guid.Empty, row.CorrelationId);
    }

    [Fact]
    public async Task Recent_mfa_denial_records_the_authenticated_administrator()
    {
        await using var factory = Factory();
        var administratorId = Guid.NewGuid();
        factory.Audit.Session = Session(administratorId, AdminPermission.CustomerSupportOperate, DateTimeOffset.UtcNow.AddMinutes(-6));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = AuthenticatedRequest(HttpMethod.Post, "/api/admin/beta/emergency-stop");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var row = Assert.Single(factory.Audit.Records);
        Assert.Equal(AdminHttpDenialEvent.RecentMfaRequired, row.Event);
        Assert.Equal(administratorId, row.AdministratorId);
    }

    [Fact]
    public async Task Login_antiforgery_rejection_is_audited_once()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/login")
        {
            Content = new StringContent("{\"login\":\"synthetic\",\"password\":\"SyntheticPassword!123456\",\"code\":\"000000\"}",
                System.Text.Encoding.UTF8, "application/json")
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.CsrfRejected], factory.Audit.Events);
    }

    [Fact]
    public async Task Non_https_admin_request_is_audited_and_refused_before_redirect()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("http://localhost"), HandleCookies = false });

        using var response = await client.GetAsync("/api/admin/beta/summary");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.HttpsRejected], factory.Audit.Events);
    }

    [Fact]
    public async Task Oversized_admin_body_is_audited_once()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/login")
        {
            Content = new ByteArrayContent(new byte[4097])
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.PayloadTooLarge], factory.Audit.Events);
    }

    [Fact]
    public async Task Chunked_oversized_admin_body_is_audited_once()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/login")
        {
            Content = new ChunkedContent(new byte[4097])
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.PayloadTooLarge], factory.Audit.Events);
    }

    [Fact]
    public async Task Malformed_admin_json_is_audited_without_storing_request_content()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var csrf = await client.GetAsync("/api/admin/auth/antiforgery");
        var token = (await csrf.Content.ReadFromJsonAsync<AntiforgeryResponse>())!.RequestToken;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/login")
        {
            Content = new StringContent("{\"password\":\"synthetic-secret\"", System.Text.Encoding.UTF8, "application/json")
        };
        request.Headers.Add("RequestVerificationToken", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.MalformedRequest], factory.Audit.Events);
    }

    [Fact]
    public async Task Semantic_admin_bad_request_is_not_classified_as_malformed_transport()
    {
        await using var factory = Factory();
        factory.Audit.Session = Session(Guid.NewGuid(), AdminPermission.CustomerSupportRead, DateTimeOffset.UtcNow);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = AuthenticatedRequest(HttpMethod.Get, "/api/admin/beta/invites?offset=-1");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(factory.Audit.Events);
    }

    [Fact]
    public async Task Admin_rate_limit_is_audited_but_unknown_admin_route_is_not()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

        for (var i = 0; i < 10; i++) Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/auth/antiforgery")).StatusCode);
        using var limited = await client.GetAsync("/api/admin/auth/antiforgery");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.RateLimited], factory.Audit.Events);

        using var unknown = await client.GetAsync("/api/admin/not-mapped");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using var wrongMethod = await client.PostAsync("/api/admin/auth/antiforgery", null);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
        Assert.Equal([AdminHttpDenialEvent.RateLimited], factory.Audit.Events);
        Assert.Equal(0, factory.Audit.ResolveCount);

        for (var i = 0; i < 120; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/beta/summary")).StatusCode);
        using var apiLimited = await client.GetAsync("/api/admin/beta/summary");
        Assert.Equal(HttpStatusCode.TooManyRequests, apiLimited.StatusCode);
        Assert.Equal(122, factory.Audit.Events.Length);
        Assert.Equal(AdminHttpDenialEvent.RateLimited, factory.Audit.Events[^1]);

        using var oversizedLimited = await client.PostAsync(
            "/api/admin/beta/emergency-stop",
            new ByteArrayContent(new byte[1024 * 1024 + 1]));
        Assert.Equal(HttpStatusCode.TooManyRequests, oversizedLimited.StatusCode);
        Assert.Equal(123, factory.Audit.Events.Length);
        Assert.Equal(AdminHttpDenialEvent.RateLimited, factory.Audit.Events[^1]);
    }

    [Fact]
    public async Task Non_admin_rate_limit_does_not_write_admin_audit_rows()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

        for (var i = 0; i < 20; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/desktop/register")
            { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
            await client.SendAsync(request);
        }
        using var limitedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/desktop/register")
        { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
        using var limited = await client.SendAsync(limitedRequest);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Empty(factory.Audit.Events);
    }

    private static TestFactory Factory() => new();

    private static AdminSession Session(Guid id, AdminPermission permissions, DateTimeOffset mfaUtc)
    {
        var now = DateTimeOffset.UtcNow;
        return new(id, permissions, now, now, now.AddHours(1), mfaUtc);
    }

    private static HttpRequestMessage AuthenticatedRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", "__Host-PocketVault-Admin=" + new string('A', 43));
        return request;
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        internal RecordingStore Audit { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:PocketVaultAuth"] = null, ["VaultReplica:Path"] = null }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAdminIdentityStore>();
                services.AddSingleton<IAdminIdentityStore>(Audit);
            });
        }
    }

    private sealed class RecordingStore : IAdminIdentityStore
    {
        private readonly object gate = new();
        private readonly List<(Guid? AdministratorId, AdminHttpDenialEvent Event, Guid CorrelationId)> records = [];
        private int resolveCount;
        internal AdminSession? Session { get; set; }
        internal int ResolveCount => Volatile.Read(ref resolveCount);
        internal (Guid? AdministratorId, AdminHttpDenialEvent Event, Guid CorrelationId)[] Records { get { lock (gate) return records.ToArray(); } }
        internal AdminHttpDenialEvent[] Events => Records.Select(record => record.Event).ToArray();

        public Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct)
        {
            Assert.NotEqual(Guid.Empty, correlationId);
            lock (gate) records.Add((administratorId, eventType, correlationId));
            return Task.CompletedTask;
        }

        public Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct) => Task.CompletedTask;

        public Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<AdminSession?> ResolveAsync(string token, CancellationToken ct)
        {
            Interlocked.Increment(ref resolveCount);
            return Task.FromResult(Session);
        }
        public Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct) => Task.FromResult(false);
        public Task RevokeAsync(string token, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class ChunkedContent(byte[] body) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(body).AsTask();
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    private sealed record AntiforgeryResponse(string RequestToken);
}
