// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Beta;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Revisão M-6: a rota de reconciliação não pode multiplicar varrimentos da base nem encher o registo.</summary>
public sealed class CachedCloudStorageReconciliationTests
{
    private static readonly CloudStorageReconciliation InSync = new(CloudStorageReconciliationStatus.InSync, 10, 10);
    private static readonly CloudStorageReconciliation Drift = new(CloudStorageReconciliationStatus.Drift, 5, 10);

    [Fact]
    public async Task Concurrent_requests_share_one_scan_and_the_result_is_reused_for_its_lifetime()
    {
        var time = new Clock();
        var inner = new Inner(InSync) { Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var cache = new CachedCloudStorageReconciliation(inner, time, TimeSpan.FromSeconds(45));

        var calls = Enumerable.Range(0, 20).Select(_ => cache.CheckAsync(CancellationToken.None)).ToList();
        await inner.Started.Task;
        Assert.Equal(1, inner.Scans);
        inner.Hold.SetResult();
        await Task.WhenAll(calls);
        Assert.Equal(1, inner.Scans);
        Assert.All(calls, call => Assert.Same(InSync, call.Result));

        time.Advance(TimeSpan.FromSeconds(44));
        await cache.CheckAsync(CancellationToken.None);
        Assert.Equal(1, inner.Scans);
        time.Advance(TimeSpan.FromSeconds(2));
        await cache.CheckAsync(CancellationToken.None);
        Assert.Equal(2, inner.Scans);
    }

    [Fact]
    public async Task A_zero_lifetime_disables_the_cache()
    {
        var inner = new Inner(InSync);
        var cache = new CachedCloudStorageReconciliation(inner, new Clock(), TimeSpan.Zero);

        await cache.CheckAsync(CancellationToken.None);
        await cache.CheckAsync(CancellationToken.None);

        Assert.Equal(2, inner.Scans);
    }

    [Fact]
    public async Task A_failure_pauses_new_scans_briefly_and_is_not_cached_as_a_result()
    {
        var time = new Clock();
        var inner = new Inner(InSync) { Fail = true };
        var cache = new CachedCloudStorageReconciliation(inner, time, TimeSpan.FromSeconds(45));

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.CheckAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.CheckAsync(CancellationToken.None));
        Assert.Equal(1, inner.Scans);

        time.Advance(TimeSpan.FromSeconds(11));
        inner.Fail = false;
        Assert.Same(InSync, await cache.CheckAsync(CancellationToken.None));
        Assert.Equal(2, inner.Scans);
    }

    [Fact]
    public async Task The_drift_warning_has_a_fixed_event_id_and_is_limited_to_one_per_minute()
    {
        var time = new Clock();
        var logs = new List<(EventId Id, LogLevel Level, string Text)>();
        var cache = new CachedCloudStorageReconciliation(new Inner(Drift), time, TimeSpan.FromSeconds(5), new ListLogger(logs));

        for (var step = 0; step < 6; step++)
        {
            await cache.CheckAsync(CancellationToken.None);
            time.Advance(TimeSpan.FromSeconds(10));
        }
        Assert.Single(logs);
        Assert.Equal(4550, logs[0].Id.Id);
        Assert.Equal(LogLevel.Warning, logs[0].Level);

        time.Advance(TimeSpan.FromSeconds(10));
        await cache.CheckAsync(CancellationToken.None);
        Assert.Equal(2, logs.Count);
    }

    private sealed class Inner(CloudStorageReconciliation result) : ICloudStorageReconciliation
    {
        private int _scans;
        public int Scans => Volatile.Read(ref _scans);
        public bool Fail { get; set; }
        public TaskCompletionSource? Hold { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<CloudStorageReconciliation> CheckAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _scans);
            Started.TrySetResult();
            if (Hold is not null) await Hold.Task.WaitAsync(cancellationToken);
            return Fail ? throw new InvalidOperationException("synthetic") : result;
        }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-11-17T10:00:00Z");
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class ListLogger(List<(EventId Id, LogLevel Level, string Text)> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            sink.Add((eventId, logLevel, formatter(state, exception)));
    }
}
