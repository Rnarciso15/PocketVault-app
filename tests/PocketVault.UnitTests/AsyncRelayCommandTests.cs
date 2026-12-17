// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;

namespace PocketVault.UnitTests;

public sealed class AsyncRelayCommandTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task DuplicateExecutionIsRejectedAndBusyStateIsRestored()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var command = new AsyncRelayCommand(async _ =>
        {
            Interlocked.Increment(ref calls);
            started.SetResult();
            await release.Task;
        }, busyDelay: TimeSpan.Zero);

        var first = command.ExecuteAsync();
        await started.Task.WaitAsync(Timeout);
        await command.ExecuteAsync();
        await WaitUntilAsync(() => command.IsBusyVisible);

        Assert.True(command.IsExecuting);
        Assert.False(command.CanExecute(null));
        Assert.Equal(1, calls);
        release.SetResult();
        await first.WaitAsync(Timeout);
        Assert.False(command.IsExecuting);
        Assert.False(command.IsBusyVisible);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task ExceptionAndCancellationNeverLeaveCommandBusy()
    {
        var failure = new AsyncRelayCommand(_ => Task.FromException(new InvalidOperationException("synthetic")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failure.ExecuteAsync());
        Assert.False(failure.IsExecuting);
        Assert.True(failure.CanExecute(null));

        var cancellation = new AsyncRelayCommand(_ => Task.FromCanceled(new CancellationToken(true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancellation.ExecuteAsync());
        Assert.False(cancellation.IsExecuting);
        Assert.False(cancellation.IsBusyVisible);
        Assert.True(cancellation.CanExecute(null));
    }

    [Fact]
    public async Task CancellableExecutionPassesCallerTokenAndRestoresCommandState()
    {
        var observedToken = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new AsyncRelayCommand((_, token) =>
        {
            observedToken.SetResult(token);
            return Task.Delay(System.Threading.Timeout.Infinite, token);
        });
        using var cancellation = new CancellationTokenSource();

        var execution = command.ExecuteAsync(cancellationToken: cancellation.Token);
        var token = await observedToken.Task.WaitAsync(Timeout);
        Assert.True(command.IsExecuting);
        Assert.True(token.CanBeCanceled);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(Timeout));

        Assert.False(command.IsExecuting);
        Assert.False(command.IsBusyVisible);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task CommandCanCancelItsCurrentExecution()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new AsyncRelayCommand((_, token) =>
        {
            started.SetResult();
            return Task.Delay(System.Threading.Timeout.Infinite, token);
        });

        var execution = command.ExecuteAsync();
        await started.Task.WaitAsync(Timeout);
        command.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(Timeout));
        Assert.False(command.IsExecuting);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task CancelStopsTheActiveCancellableExecution()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new AsyncRelayCommand((_, token) =>
        {
            started.SetResult();
            return Task.Delay(System.Threading.Timeout.Infinite, token);
        });

        var execution = command.ExecuteAsync();
        await started.Task.WaitAsync(Timeout);
        command.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(Timeout));
        Assert.False(command.IsExecuting);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public void CanExecuteReflectsExternalStateAndRaisesNotification()
    {
        var allowed = false;
        var changes = 0;
        var command = new AsyncRelayCommand(_ => Task.CompletedTask, _ => allowed);
        command.CanExecuteChanged += (_, _) => changes++;
        Assert.False(command.CanExecute(null));
        allowed = true;
        command.NotifyCanExecuteChanged();
        Assert.True(command.CanExecute(null));
        Assert.Equal(1, changes);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition());
    }
}
