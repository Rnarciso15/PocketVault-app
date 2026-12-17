// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncBearerHandlerTests
{
    [Fact]
    public async Task ItAddsOnlyTheSessionBearerAndClearsTheLeaseAfterTheRequest()
    {
        var provider = new Credentials("synthetic-bearer-token");
        var inner = new CapturingHandler();
        using var client = new HttpClient(new SyncBearerHandler(provider) { InnerHandler = inner });

        using var response = await client.GetAsync("https://pocketvault.invalid/api/vaults");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Bearer", inner.Authorization!.Scheme);
        Assert.Equal("synthetic-bearer-token", inner.Authorization.Parameter);
        Assert.NotNull(provider.Token);
        Assert.All(provider.Token!, value => Assert.Equal((byte)0, value));
    }

    [Fact]
    public async Task MissingCredentialStopsBeforeTheNetwork()
    {
        var inner = new CapturingHandler();
        using var client = new HttpClient(new SyncBearerHandler(new Credentials(null)) { InnerHandler = inner });

        await Assert.ThrowsAsync<SyncTransportException>(() => client.GetAsync("https://pocketvault.invalid/api/vaults"));

        Assert.False(inner.WasCalled);
    }

    [Fact]
    public async Task CallerCannotSmuggleAnAuthorizationOrCookie()
    {
        foreach (var header in new[] { "Authorization", "Cookie" })
        {
            var inner = new CapturingHandler();
            using var client = new HttpClient(new SyncBearerHandler(new Credentials("synthetic-bearer-token")) { InnerHandler = inner });
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://pocketvault.invalid/api/vaults");
            if (header == "Authorization") request.Headers.Authorization = new AuthenticationHeaderValue("Basic", "synthetic");
            else request.Headers.Add(header, "session=synthetic");

            await Assert.ThrowsAsync<SyncTransportException>(() => client.SendAsync(request));
            Assert.False(inner.WasCalled);
        }
    }

    private sealed class Credentials(string? token) : ISyncCredentialProvider
    {
        public byte[]? Token { get; private set; }

        public ValueTask<SyncCredentialLease?> AcquireAsync(CancellationToken cancellationToken = default)
        {
            Token = token is null ? null : Encoding.ASCII.GetBytes(token);
            return ValueTask.FromResult(Token is null ? null : new SyncCredentialLease(Token));
        }
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public bool WasCalled { get; private set; }
        public AuthenticationHeaderValue? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            WasCalled = true;
            Authorization = request.Headers.Authorization;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
