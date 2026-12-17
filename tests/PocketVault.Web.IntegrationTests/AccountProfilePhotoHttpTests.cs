// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountProfilePhotoHttpTests
{
    [Fact]
    public async Task Desktop_write_requires_the_optional_photo_scope_and_photo_reads_are_account_scoped()
    {
        const string baseToken = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        const string writeToken = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        const string otherToken = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
        var accountA = Guid.NewGuid();
        var accountB = Guid.NewGuid();
        var store = new SyntheticPhotoStore();
        using var factory = CreateFactory(services =>
        {
            services.RemoveAll<IDesktopAccountAuthStore>();
            services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopStore(new Dictionary<string, DesktopAccountDeviceSession>
            {
                [baseToken] = Session(accountA, PocketVault.Core.Accounts.DesktopAccountProtocol.Scope),
                [writeToken] = Session(accountA, PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope),
                [otherToken] = Session(accountB, PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope)
            }));
            services.RemoveAll<IAuthStore>();
            services.AddSingleton<IAuthStore>(_ => new SyntheticSessionStore(accountA));
            services.RemoveAll<IAccountProfilePhotoStore>();
            services.AddSingleton<IAccountProfilePhotoStore>(store);
            services.RemoveAll<IAccountProfilePhotoProcessor>();
            services.AddSingleton<IAccountProfilePhotoProcessor, SyntheticProcessor>();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var denied = Bearer(HttpMethod.Put, "/api/account/desktop/profile/photo", baseToken);
        using var deniedResponse = await client.SendAsync(denied);
        Assert.Equal(HttpStatusCode.Forbidden, deniedResponse.StatusCode);
        Assert.Empty(store.Photos);

        using var write = Bearer(HttpMethod.Put, "/api/account/desktop/profile/photo", writeToken);
        write.Content = new ByteArrayContent([1, 2, 3]);
        using var writeResponse = await client.SendAsync(write);
        Assert.Equal(HttpStatusCode.NoContent, writeResponse.StatusCode);

        using var own = Bearer(HttpMethod.Get, "/api/account/desktop/profile/photo", writeToken);
        using var ownResponse = await client.SendAsync(own);
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        Assert.True(ownResponse.Headers.CacheControl?.NoStore);
        Assert.True(ownResponse.Headers.CacheControl?.Private);
        Assert.Equal("nosniff", ownResponse.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("image/jpeg", ownResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }, await ownResponse.Content.ReadAsByteArrayAsync());

        using var webRequest = new HttpRequestMessage(HttpMethod.Get, "/api/account/profile/photo");
        webRequest.Headers.TryAddWithoutValidation("Cookie", "__Host-PocketVault-Session=synthetic-session");
        using var webOwn = await client.SendAsync(webRequest, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, webOwn.StatusCode);
        Assert.Equal(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }, await webOwn.Content.ReadAsByteArrayAsync());

        using var other = Bearer(HttpMethod.Get, "/api/account/desktop/profile/photo", otherToken);
        using var otherResponse = await client.SendAsync(other);
        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);
    }

    [Fact]
    public async Task Web_photo_write_rejects_missing_antiforgery_token()
    {
        var accountId = Guid.NewGuid();
        var store = new SyntheticPhotoStore();
        using var factory = CreateFactory(services =>
        {
            services.RemoveAll<IAuthStore>();
            services.AddSingleton<IAuthStore>(_ => new SyntheticSessionStore(accountId));
            services.RemoveAll<IAccountProfilePhotoStore>();
            services.AddSingleton<IAccountProfilePhotoStore>(store);
            services.RemoveAll<IAccountProfilePhotoProcessor>();
            services.AddSingleton<IAccountProfilePhotoProcessor, SyntheticProcessor>();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var tokenResponse = await client.GetAsync("/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/account/profile/photo")
        {
            Content = new ByteArrayContent([1, 2, 3])
        };
        request.Headers.TryAddWithoutValidation("Cookie", "__Host-PocketVault-Session=synthetic-session");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(store.Photos);
    }

    [Fact]
    public async Task Web_photo_write_accepts_the_existing_antiforgery_flow()
    {
        var accountId = Guid.NewGuid();
        var store = new SyntheticPhotoStore();
        var desktopToken = "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE";
        using var factory = CreateFactory(services =>
        {
            services.RemoveAll<IAuthStore>();
            services.AddSingleton<IAuthStore>(_ => new SyntheticSessionStore(accountId));
            services.RemoveAll<IAccountProfilePhotoStore>();
            services.AddSingleton<IAccountProfilePhotoStore>(store);
            services.RemoveAll<IAccountProfilePhotoProcessor>();
            services.AddSingleton<IAccountProfilePhotoProcessor, SyntheticProcessor>();
            services.RemoveAll<IDesktopAccountAuthStore>();
            services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopStore(new Dictionary<string, DesktopAccountDeviceSession>
            {
                [desktopToken] = Session(accountId, PocketVault.Core.Accounts.DesktopAccountProtocol.Scope)
            }));
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var tokenResponse = await client.GetAsync("/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
        using var tokenDocument = await System.Text.Json.JsonDocument.ParseAsync(await tokenResponse.Content.ReadAsStreamAsync());
        var requestToken = tokenDocument.RootElement.GetProperty("requestToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(requestToken));
        var csrfCookies = tokenResponse.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]).ToArray();

        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/account/profile/photo")
        {
            Content = new ByteArrayContent([1, 2, 3])
        };
        request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", new[] { "__Host-PocketVault-Session=synthetic-session" }.Concat(csrfCookies)));
        request.Headers.TryAddWithoutValidation("RequestVerificationToken", requestToken);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }, store.Photos[accountId]);

        using var desktopRead = Bearer(HttpMethod.Get, "/api/account/desktop/profile/photo", desktopToken);
        using var desktopResponse = await client.SendAsync(desktopRead);
        Assert.Equal(HttpStatusCode.OK, desktopResponse.StatusCode);
        Assert.Equal(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }, await desktopResponse.Content.ReadAsByteArrayAsync());

        using var remove = new HttpRequestMessage(HttpMethod.Delete, "/api/account/profile/photo");
        remove.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", new[] { "__Host-PocketVault-Session=synthetic-session" }.Concat(csrfCookies)));
        remove.Headers.TryAddWithoutValidation("RequestVerificationToken", requestToken);
        using var removed = await client.SendAsync(remove);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty(store.Photos);
        using var afterRemoval = new HttpRequestMessage(HttpMethod.Get, "/api/account/profile/photo");
        afterRemoval.Headers.TryAddWithoutValidation("Cookie", "__Host-PocketVault-Session=synthetic-session");
        using var missing = await client.SendAsync(afterRemoval);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(missing.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Failed_replacement_keeps_the_previous_photo()
    {
        var accountId = Guid.NewGuid();
        var store = new SyntheticPhotoStore();
        store.Photos[accountId] = [0xff, 0xd8, 0xff, 0xd9];
        using var factory = CreateFactory(services =>
        {
            services.RemoveAll<IDesktopAccountAuthStore>();
            services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopStore(new Dictionary<string, DesktopAccountDeviceSession>
            {
                ["DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD"] = Session(accountId, PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope)
            }));
            services.RemoveAll<IAccountProfilePhotoStore>();
            services.AddSingleton<IAccountProfilePhotoStore>(store);
            services.RemoveAll<IAccountProfilePhotoProcessor>();
            services.AddSingleton<IAccountProfilePhotoProcessor>(new SyntheticProcessor(new AccountProfilePhotoRejectedException("synthetic invalid image")));
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = Bearer(HttpMethod.Put, "/api/account/desktop/profile/photo", "DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD");
        request.Content = new ByteArrayContent([1, 2, 3]);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }, store.Photos[accountId]);
    }

    [Fact]
    public async Task Unexpected_photo_failures_log_only_the_exception_type()
    {
        const string token = "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF";
        const string sensitiveMarker = "synthetic-token-and-upload-content";
        using var logs = new CaptureLoggerProvider();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopStore(new Dictionary<string, DesktopAccountDeviceSession>
                {
                    [token] = Session(Guid.NewGuid(), PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope)
                }));
                services.RemoveAll<IAccountProfilePhotoProcessor>();
                services.AddSingleton<IAccountProfilePhotoProcessor>(new SyntheticProcessor(new InvalidOperationException(sensitiveMarker)));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = Bearer(HttpMethod.Put, "/api/account/desktop/profile/photo", token);
        request.Content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(sensitiveMarker));

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(sensitiveMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Entries, entry => entry.Message.Contains(sensitiveMarker, StringComparison.Ordinal)
            || entry.Exception?.ToString().Contains(sensitiveMarker, StringComparison.Ordinal) == true);
        Assert.DoesNotContain(logs.Entries, entry => entry.Exception is not null);
        var failure = Assert.Single(logs.Entries, entry => entry.Message.Contains("Falha inesperada no serviço de fotografia", StringComparison.Ordinal));
        Assert.Contains("InvalidOperationException", failure.Message, StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateFactory(Action<IServiceCollection> configure) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureTestServices(services => configure(services));
        });

    private static DesktopAccountDeviceSession Session(Guid accountId, string scope) =>
        new(accountId, Guid.NewGuid(), "Synthetic device", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1), scope);

    private static HttpRequestMessage Bearer(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private sealed class SyntheticProcessor(Exception? failure = null) : IAccountProfilePhotoProcessor
    {
        public Task<byte[]> ProcessAsync(Stream source, CancellationToken cancellationToken) => failure is null
            ? Task.FromResult(new byte[] { 0xff, 0xd8, 0xff, 0xd9 })
            : Task.FromException<byte[]>(failure);
    }

    private sealed class SyntheticPhotoStore : IAccountProfilePhotoStore
    {
        public Dictionary<Guid, byte[]> Photos { get; } = [];
        public Task<byte[]?> ReadAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult(Photos.TryGetValue(accountId, out var photo) ? photo : null);
        public Task<bool> ReplaceAsync(Guid accountId, byte[] photo, CancellationToken cancellationToken)
        {
            Photos[accountId] = photo.ToArray();
            return Task.FromResult(true);
        }
        public Task RemoveAsync(Guid accountId, CancellationToken cancellationToken)
        {
            Photos.Remove(accountId);
            return Task.CompletedTask;
        }
    }

    private sealed class SyntheticDesktopStore(Dictionary<string, DesktopAccountDeviceSession> sessions) : IDesktopAccountAuthStore
    {
        public Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request, byte[] codeHash, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId, string redirectUri, string state, string challenge, Guid deviceId, byte[] tokenHash, TimeSpan lifetime, CancellationToken cancellationToken, string scope) => Task.FromResult<DesktopAccountDeviceSession?>(null);
        public Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken) => Task.FromResult(sessions.GetValueOrDefault(token));
        public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class SyntheticSessionStore(Guid accountId) : IAuthStore
    {
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid id, CancellationToken ct) => Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken ct) => Task.FromResult<AuthSession?>(token == "synthetic-session" ? new AuthSession(accountId, DateTimeOffset.UtcNow.AddHours(1)) : null);
        public Task RevokeSessionAsync(string token, CancellationToken ct) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid id, string token, CancellationToken ct) => Task.FromResult(0);
        public Task<bool> HasOwnerAccessAsync(Guid id, Guid vaultId, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> HasAnyOwnerAccessAsync(Guid id, CancellationToken ct) => Task.FromResult(false);
        public Task<Guid?> FindOwnedVaultIdAsync(Guid id, Guid preferred, CancellationToken ct) => Task.FromResult<Guid?>(null);
    }

    private sealed class CaptureLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        public IReadOnlyCollection<LogEntry> Entries => _entries.ToArray();
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName, _entries);
        public void Dispose() { }

        private sealed class CaptureLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue(new LogEntry(category, eventId, formatter(state, exception), exception));
            }
        }

        public sealed record LogEntry(string Category, EventId EventId, string Message, Exception? Exception);
    }
}
