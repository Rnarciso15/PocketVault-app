// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncReadRetryHandlerTests
{
    [Fact]
    public async Task ItRetriesTransientGetsAtMostThreeTimes()
    {
        var handler = new Statuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.TooManyRequests, HttpStatusCode.OK);
        using var client = new HttpClient(new SyncReadRetryHandler { InnerHandler = handler });

        using var response = await client.GetAsync("https://pocketvault.invalid/changes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task ItDoesNotRetryPermanentClientErrors()
    {
        var handler = new Statuses(HttpStatusCode.NotFound, HttpStatusCode.OK);
        using var client = new HttpClient(new SyncReadRetryHandler { InnerHandler = handler });

        using var response = await client.GetAsync("https://pocketvault.invalid/changes");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ItStopsAfterThreeTransientResponses()
    {
        var handler = new Statuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var client = new HttpClient(new SyncReadRetryHandler { InnerHandler = handler });

        using var response = await client.GetAsync("https://pocketvault.invalid/changes");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(SyncReadRetryHandler.MaximumAttempts, handler.Calls);
    }

    [Fact]
    public async Task ItNeverRetriesWrites()
    {
        var handler = new Statuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var client = new HttpClient(new SyncReadRetryHandler { InnerHandler = handler });

        using var response = await client.PostAsync("https://pocketvault.invalid/records", new ByteArrayContent([1]));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ItStopsAReadRetryWhenTheCallerCancels()
    {
        var firstAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Statuses(firstAttempt, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var client = new HttpClient(new SyncReadRetryHandler { InnerHandler = handler });
        using var cancellation = new CancellationTokenSource();

        var request = client.GetAsync("https://pocketvault.invalid/changes", cancellation.Token);
        await firstAttempt.Task;
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.Calls);
    }

    private sealed class Statuses : HttpMessageHandler
    {
        private readonly TaskCompletionSource? _firstAttempt;
        private readonly HttpStatusCode[] _statuses;
        private int _index;

        public Statuses(params HttpStatusCode[] statuses) => _statuses = statuses;

        public Statuses(TaskCompletionSource firstAttempt, params HttpStatusCode[] statuses)
        {
            _firstAttempt = firstAttempt;
            _statuses = statuses;
        }

        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            _firstAttempt?.TrySetResult();
            return Task.FromResult(new HttpResponseMessage(_statuses[Math.Min(_index++, _statuses.Length - 1)]));
        }
    }
}
