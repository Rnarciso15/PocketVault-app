// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using PocketVault.Application.Security;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

/// <summary>Só passwords sintéticas e servidor falso: nenhum teste chama o serviço verdadeiro.</summary>
public sealed class PwnedPasswordsTests
{
    [Fact]
    public void ThePrefixAndSuffixAreTheSha1OfThePassword()
    {
        // SHA-1("password") = 5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8 (vetor público conhecido).
        var (prefix, suffix) = PwnedPasswordChecker.Split("password");
        Assert.Equal("5BAA6", prefix);
        Assert.Equal("1E4C9B93F3F0682250B6CF8331B7EE68FD8", suffix);
    }

    [Fact]
    public void CountingIgnoresPaddingMalformedLinesAndCase()
    {
        var suffix = "1E4C9B93F3F0682250B6CF8331B7EE68FD8";
        Assert.Equal(42, PwnedPasswordChecker.CountInRange($"AAAA:1\r\n{suffix.ToLowerInvariant()}:42\r\n", suffix));
        Assert.Equal(0, PwnedPasswordChecker.CountInRange($"{suffix}:0\r\nlixo\r\n", suffix));     // enchimento
        Assert.Equal(0, PwnedPasswordChecker.CountInRange("1E4C9B93F3F0682250B6CF8331B7EE68FD9:7", suffix));
        Assert.Equal(0, PwnedPasswordChecker.CountInRange($"{suffix}:abc", suffix));
        Assert.Equal(0, PwnedPasswordChecker.CountInRange("", suffix));
    }

    [Theory]
    [InlineData("5BAA6", true)] [InlineData("5baa6", true)] [InlineData("5BAA", false)] [InlineData("5BAA6X", false)] [InlineData("ZZZZZ", false)] [InlineData(null, false)]
    public void OnlyFiveHexCharactersAreAValidPrefix(string? prefix, bool valid) => Assert.Equal(valid, PwnedPasswordChecker.IsValidPrefix(prefix));

    [Fact]
    public async Task OnlyThePrefixLeavesTheDeviceAndTheResultComesFromTheLocalComparison()
    {
        var source = new FakeSource("1E4C9B93F3F0682250B6CF8331B7EE68FD8:9001\r\n");
        var checker = new PwnedPasswordChecker(source);

        var exposed = await checker.CheckAsync("password");
        var clean = await checker.CheckAsync("synthetic-never-seen-value-12345");

        Assert.Equal(9001, exposed.Count);
        Assert.True(exposed.IsExposed);
        Assert.False(clean.IsExposed);
        Assert.All(source.Prefixes, p => Assert.Equal(5, p.Length));
        Assert.DoesNotContain(source.Prefixes, p => p.Contains("password", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ANetworkFailureIsNeverReportedAsSafe()
    {
        var checker = new PwnedPasswordChecker(new FakeSource(null));
        await Assert.ThrowsAsync<HttpRequestException>(() => checker.CheckAsync("password"));
    }

    [Fact]
    public async Task TheHttpClientSendsOnlyThePrefixWithPaddingAndNoCookiesOrCredentials()
    {
        var handler = new RecordingHandler("AAAA:1\r\n");
        var client = new PwnedRangeClient(new HttpClient(handler), new Uri("https://range.example.invalid/range/"));

        var body = await client.GetRangeAsync("5baa6", CancellationToken.None);

        Assert.Equal("AAAA:1\r\n", body);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://range.example.invalid/range/5BAA6", request.Uri);
        Assert.Equal("true", request.Padding);
        Assert.False(request.HasAuthorization);
        Assert.False(request.HasCookie);
        Assert.Equal("PocketVault", request.UserAgent);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetRangeAsync("5baa6/../x", CancellationToken.None));
    }

    [Fact]
    public async Task AnErrorStatusOrAnOversizedBodyFailsClosed()
    {
        var server = new PwnedRangeClient(new HttpClient(new RecordingHandler("x", HttpStatusCode.ServiceUnavailable)), new Uri("https://range.example.invalid/range/"));
        await Assert.ThrowsAsync<HttpRequestException>(() => server.GetRangeAsync("5BAA6", CancellationToken.None));
        var big = new PwnedRangeClient(new HttpClient(new RecordingHandler(new string('A', 3 * 1024 * 1024))), new Uri("https://range.example.invalid/range/"));
        await Assert.ThrowsAsync<InvalidDataException>(() => big.GetRangeAsync("5BAA6", CancellationToken.None));
    }

    private sealed class FakeSource(string? body) : IPwnedRangeSource
    {
        public List<string> Prefixes { get; } = [];
        public Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken)
        {
            Prefixes.Add(prefix);
            return body is null ? throw new HttpRequestException("rede") : Task.FromResult(body);
        }
    }

    private sealed record Seen(string Uri, string? Padding, bool HasAuthorization, bool HasCookie, string UserAgent);

    private sealed class RecordingHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new Seen(request.RequestUri!.ToString(), request.Headers.TryGetValues("Add-Padding", out var v) ? v.Single() : null,
                request.Headers.Authorization is not null, request.Headers.Contains("Cookie"), request.Headers.UserAgent.ToString()));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
