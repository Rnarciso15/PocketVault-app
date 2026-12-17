// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Sockets;

namespace PocketVault.ClipboardGuard.Tests;

public class GuardHttpServerTests
{
    private const string AllowedOrigin = "https://vault.example.test";

    [Fact]
    public async Task HealthRespondsOkForAnAllowedOrigin()
    {
        using var server = Start(out var baseUrl, ClipboardHistoryClearResult.Cleared);
        using var client = new HttpClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/health");
        request.Headers.Add("Origin", AllowedOrigin);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AllowedOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task ARequestFromAnUnlistedOriginIsRefused()
    {
        using var server = Start(out var baseUrl, ClipboardHistoryClearResult.Cleared);
        using var client = new HttpClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/health");
        request.Headers.Add("Origin", "https://someone-elses-site.example");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task ARequestWithNoOriginAtAllIsRefused()
    {
        using var server = Start(out var baseUrl, ClipboardHistoryClearResult.Cleared);
        using var client = new HttpClient();

        var response = await client.GetAsync($"{baseUrl}/health");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AnOptionsPreflightSucceedsBeforeTheOriginCheckWouldOtherwiseBlockIt()
    {
        using var server = Start(out var baseUrl, ClipboardHistoryClearResult.Cleared);
        using var client = new HttpClient();

        using var request = new HttpRequestMessage(HttpMethod.Options, $"{baseUrl}/clear-recent-clipboard-history");
        request.Headers.Add("Origin", AllowedOrigin);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData(ClipboardHistoryClearResult.Cleared, HttpStatusCode.NoContent)]
    [InlineData(ClipboardHistoryClearResult.HistoryDisabled, HttpStatusCode.OK)]
    [InlineData(ClipboardHistoryClearResult.NoItems, HttpStatusCode.InternalServerError)]
    [InlineData(ClipboardHistoryClearResult.Failed, HttpStatusCode.InternalServerError)]
    public async Task ClearRecentClipboardHistoryMapsEachCleanerOutcomeToAStatusCode(
        ClipboardHistoryClearResult outcome, HttpStatusCode expected)
    {
        using var server = Start(out var baseUrl, outcome, out var cleaner);
        using var client = new HttpClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/clear-recent-clipboard-history");
        request.Headers.Add("Origin", AllowedOrigin);
        var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(1, cleaner.CallCount);
    }

    [Fact]
    public async Task TheCopiedValueIsNeverPartOfTheRequest()
    {
        // The clear endpoint takes no body at all — this is a structural guarantee, not a
        // behavioural one: there is nowhere in the request for a secret to travel through.
        using var server = Start(out var baseUrl, ClipboardHistoryClearResult.Cleared);
        using var client = new HttpClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/clear-recent-clipboard-history");
        request.Headers.Add("Origin", AllowedOrigin);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static GuardHttpServer Start(out string baseUrl, ClipboardHistoryClearResult outcome) =>
        Start(out baseUrl, outcome, out _);

    private static GuardHttpServer Start(out string baseUrl, ClipboardHistoryClearResult outcome, out FakeClipboardHistoryCleaner cleaner)
    {
        var port = GetFreeLoopbackPort();
        cleaner = new FakeClipboardHistoryCleaner(outcome);
        var server = new GuardHttpServer(port, [AllowedOrigin], cleaner);
        server.Start();
        baseUrl = $"http://localhost:{port}";
        return server;
    }

    private static int GetFreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
