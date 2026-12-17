// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Acquisition;

namespace PocketVault.WebBackup.Tests.Acquisition;

public sealed class BoundedRetryTests
{
    [Fact]
    public async Task Retries_transient_failures_only_up_to_the_configured_limit()
    {
        var attempts = 0;

        var result = await BoundedRetry.ExecuteAsync<int>((_, _) =>
        {
            attempts++;
            if (attempts < 3) throw new IOException("synthetic transfer interruption");
            return Task.FromResult(42);
        }, maxRetries: 2, TimeSpan.Zero, exception => exception is IOException, CancellationToken.None);

        Assert.Equal(42, result);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Does_not_retry_permanent_failures()
    {
        var attempts = 0;

        await Assert.ThrowsAsync<InvalidDataException>(() => BoundedRetry.ExecuteAsync<int>((_, _) =>
        {
            attempts++;
            throw new InvalidDataException("synthetic invalid source");
        }, maxRetries: 5, TimeSpan.Zero, exception => exception is IOException, CancellationToken.None));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Cancellation_during_backoff_stops_further_attempts()
    {
        var attempts = 0;
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BoundedRetry.ExecuteAsync<int>((_, _) =>
        {
            attempts++;
            cancellation.Cancel();
            throw new IOException("synthetic interruption");
        }, maxRetries: 3, TimeSpan.FromSeconds(1), exception => exception is IOException, cancellation.Token));

        Assert.Equal(1, attempts);
    }
}
