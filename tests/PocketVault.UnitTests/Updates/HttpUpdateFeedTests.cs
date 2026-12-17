// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using PocketVault.Application.Updates;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class HttpUpdateFeedTests
{
    [Fact]
    public async Task CheckAsync_RequestsOnlyFixedMetadataAndReturnsVerifiedRelease()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signed = UpdateTestFixture.CreateSignedManifest(key);
        var requests = new List<Uri?>();
        using var client = Client(async request =>
        {
            requests.Add(request.RequestUri);
            return request.RequestUri!.AbsoluteUri == UpdateTestFixture.ManifestUrl
                ? Bytes(signed.Manifest)
                : Bytes(signed.Signature);
        });
        var feed = Feed(client, key);

        var result = await feed.CheckAsync(CancellationToken.None);

        Assert.Equal("1.2.3", result?.Version);
        Assert.Equal(2, requests.Count);
        Assert.Equal(UpdateTestFixture.ManifestUrl, requests[0]?.AbsoluteUri);
        Assert.Equal(UpdateTestFixture.SignatureUrl, requests[1]?.AbsoluteUri);
        Assert.All(requests, request => Assert.Empty(request!.Query));
    }

    [Fact]
    public async Task CheckAsync_RejectsOfflineAndHidesTransportDetails()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = new HttpClient(new DelegateHandler(_ => throw new HttpRequestException("synthetic sensitive transport details")));
        var feed = Feed(client, key);

        var error = await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() => feed.CheckAsync(CancellationToken.None));

        Assert.DoesNotContain("synthetic", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckAsync_RejectsOversizedResponseAndUnapprovedRedirect()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var oversizedClient = Client(_ => Task.FromResult(Bytes(new byte[SignedUpdateManifestReader.MaximumManifestBytes + 1])));
        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() => Feed(oversizedClient, key).CheckAsync(CancellationToken.None));

        using var redirectClient = Client(_ => Task.FromResult(Redirect("https://evil.example/manifest")));
        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() => Feed(redirectClient, key).CheckAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CheckAsync_AllowsOneHttpsRedirectToReleaseAssetHost()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signed = UpdateTestFixture.CreateSignedManifest(key);
        using var client = Client(request => Task.FromResult(request.RequestUri!.AbsoluteUri switch
        {
            UpdateTestFixture.ManifestUrl => Redirect("https://release-assets.githubusercontent.com/manifest"),
            "https://release-assets.githubusercontent.com/manifest" => Bytes(signed.Manifest),
            _ when request.RequestUri.AbsoluteUri == UpdateTestFixture.SignatureUrl => Bytes(signed.Signature),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        }));

        var result = await Feed(client, key).CheckAsync(CancellationToken.None);

        Assert.Equal("1.2.3", result?.Version);
    }

    [Fact]
    public async Task CheckAsync_RejectsHttpFailureStatus()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() => Feed(client, key).CheckAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CheckAsync_StopsAfterThreeRedirects()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = Client(request => Task.FromResult(Redirect("https://github.com/redirect/" + Guid.NewGuid().ToString("N"))));
        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() => Feed(client, key).CheckAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CheckAsync_MapsTimeoutToUnavailableButPreservesCallerCancellation()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = new HttpClient(new DelegateHandler(async _ =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        await Assert.ThrowsAsync<UpdateFeedUnavailableException>(() => Feed(client, key, TimeSpan.FromMilliseconds(20)).CheckAsync(CancellationToken.None));

        using var cancellation = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Feed(client, key, TimeSpan.FromSeconds(5)).CheckAsync(cancellation.Token));
    }

    private static HttpUpdateFeed Feed(HttpClient client, ECDsa key, TimeSpan? timeout = null) => new(client,
        new SignedUpdateManifestReader(new UpdateSigningKeyRing(
            [new UpdateSigningPublicKey(UpdateTestFixture.KeyId, key.ExportSubjectPublicKeyInfo())])), timeout);

    private static HttpClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) =>
        new(new DelegateHandler(send));

    private static HttpResponseMessage Bytes(byte[] content) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(content)
    };

    private static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Found)
    {
        Headers = { Location = new Uri(url) }
    };

    private sealed class DelegateHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request).WaitAsync(cancellationToken);
    }
}
