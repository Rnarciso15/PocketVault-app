// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncDesktopRegistrationClientTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Client = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private const string AccountToken = "synthetic-account-device-token-0123456789";

    [Fact]
    public async Task ItPostsOneRegistrationAuthorizedByTheAccountLinkAndReturnsAnOwnedToken()
    {
        using var handler = new RecordingHandler(HttpStatusCode.Created,
            $$"""{"clientId":"{{Client:D}}","token":"synthetic-bearer-token","expiresUtc":"2030-01-02T03:04:05.0000000+00:00"}""");
        using var client = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"), handler);

        using var registration = await client.RegisterAsync(Request());

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/api/auth/desktop/register", handler.Path);
        Assert.Equal("Bearer " + AccountToken, handler.Authorization);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal(Vault.ToString("D"), body.RootElement.GetProperty("vaultId").GetString());
        Assert.Equal(Client.ToString("D"), body.RootElement.GetProperty("clientId").GetString());
        Assert.Equal("Pen sintética", body.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("123456", body.RootElement.GetProperty("code").GetString());
        Assert.Equal("synthetic-bearer-token", Encoding.ASCII.GetString(registration.Token.Span));
    }

    [Fact]
    public async Task TheBodyNeverCarriesTheAccountIdentityOrTheAccountToken()
    {
        using var handler = new RecordingHandler(HttpStatusCode.Created,
            $$"""{"clientId":"{{Client:D}}","token":"synthetic-bearer-token","expiresUtc":"2030-01-02T03:04:05.0000000+00:00"}""");
        using var client = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"), handler);

        using var _ = await client.RegisterAsync(Request());

        using var body = JsonDocument.Parse(handler.Body!);
        var names = body.RootElement.EnumerateObject().Select(property => property.Name).Order().ToArray();
        Assert.Equal(["clientId", "code", "displayName", "vaultId"], names);
        Assert.DoesNotContain(AccountToken, handler.Body!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARejectedAccountLinkAndARejectedCodeAreDifferentErrorsAndNeitherExposesTheResponseBody()
    {
        using var link = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.Unauthorized, "sensitive remote body"));
        var linkError = await Assert.ThrowsAsync<SyncAccountLinkRejectedException>(() => link.RegisterAsync(Request()));
        Assert.DoesNotContain("sensitive", linkError.Message);

        using var rejected = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.Forbidden, "sensitive remote body"));
        var rejectedError = await Assert.ThrowsAsync<SyncRegistrationRejectedException>(() => rejected.RegisterAsync(Request()));
        Assert.DoesNotContain("sensitive", rejectedError.Message);

        using var locked = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.TooManyRequests, "sensitive remote body"));
        await Assert.ThrowsAsync<SyncRegistrationLockedException>(() => locked.RegisterAsync(Request()));
    }

    [Fact]
    public async Task ADeviceLimitConflictIsReportedWithoutExposingTheResponseBody()
    {
        using var limited = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.Conflict, "sensitive remote body"));
        var error = await Assert.ThrowsAsync<SyncRegistrationDeviceLimitException>(() => limited.RegisterAsync(Request()));
        Assert.DoesNotContain("sensitive", error.Message);
    }

    [Fact]
    public async Task ItRefusesAnInvalidOrMismatchedRegistrationResponse()
    {
        using var malformed = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.Created, "{\"token\":\"synthetic-bearer-token\"}"));
        await Assert.ThrowsAsync<SyncRegistrationProtocolException>(() => malformed.RegisterAsync(Request()));

        using var mismatch = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.Created,
                "{\"clientId\":\"11111111-1111-1111-1111-111111111111\",\"token\":\"synthetic-bearer-token\",\"expiresUtc\":\"2030-01-02T03:04:05.0000000+00:00\"}"));
        await Assert.ThrowsAsync<SyncRegistrationProtocolException>(() => mismatch.RegisterAsync(Request()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("tab\tchar")]
    [InlineData("não-ascii")]
    public async Task ARequestWithoutAUsableAccountTokenNeverLeavesTheComputer(string token)
    {
        using var handler = new RecordingHandler(HttpStatusCode.Created, "{}");
        using var client = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"), handler);

        await Assert.ThrowsAsync<ArgumentException>(() => client.RegisterAsync(Request() with { AccountAccessToken = token }));

        Assert.Null(handler.Method);
    }

    [Fact]
    public async Task CleaningAnOrphanClientSendsOneDeleteWithTheDeviceTokenAndNoBody()
    {
        using var handler = new RecordingHandler(HttpStatusCode.NoContent, "");
        using var client = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"), handler);

        await ((IDesktopSyncClientCleanupGateway)client).RevokeClientAsync(Client, AccountToken);

        Assert.Equal(HttpMethod.Delete, handler.Method);
        Assert.Equal("/api/auth/desktop/clients/" + Client.ToString("D"), handler.Path);
        Assert.Equal("Bearer " + AccountToken, handler.Authorization);
        Assert.Equal("", handler.Body ?? "");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task CleaningAnOrphanClientNeverExposesTheResponseBodyAndNotFoundCountsAsDone(HttpStatusCode status)
    {
        using var refused = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(status, "sensitive remote body"));
        var error = await Assert.ThrowsAsync<SyncTransportException>(() => refused.RevokeClientAsync(Client, AccountToken));
        Assert.DoesNotContain("sensitive", error.Message);

        using var gone = new SyncDesktopRegistrationClient(new Uri("https://pocketvault.invalid/"),
            new RecordingHandler(HttpStatusCode.NotFound, ""));
        await gone.RevokeClientAsync(Client, AccountToken);
    }

    [Fact]
    public void TheRequestNeverPrintsTheCodeOrTheAccountToken()
    {
        var text = Request().ToString();

        Assert.DoesNotContain(AccountToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain("123456", text, StringComparison.Ordinal);
    }

    private static DesktopSyncRegistrationRequest Request() => new(Vault, Client, "Pen sintética", "123456", AccountToken);

    private sealed class RecordingHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }
        public string? Authorization { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
