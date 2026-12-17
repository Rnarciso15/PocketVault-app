// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Lifecycle;

namespace PocketVault.UnitTests;

public sealed class ApplicationOperationCoordinatorTests
{
    [Fact]
    public async Task ShutdownRejectsNewOperationsAndIsIdempotent()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        Assert.True(coordinator.BeginShutdown());
        Assert.False(coordinator.BeginShutdown());
        await coordinator.WaitForDrainAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<ApplicationShuttingDownException>(() => coordinator.ExecuteAsync(
            ApplicationOperationOptions.Critical("late"), _ => Task.CompletedTask));
    }

    [Fact]
    public async Task ShutdownCancelsNonEssentialOperation()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = coordinator.ExecuteAsync(ApplicationOperationOptions.NonEssential("read"), async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        coordinator.BeginShutdown();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        await coordinator.WaitForDrainAsync().WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task ShutdownWaitsForCriticalOperationEvenWhenItFails()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = coordinator.ExecuteAsync(ApplicationOperationOptions.Critical("write"), async _ =>
        {
            started.SetResult();
            await release.Task;
            throw new IOException("Synthetic failure without sensitive content.");
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        coordinator.BeginShutdown();
        var drain = coordinator.WaitForDrainAsync();
        Assert.False(drain.IsCompleted);
        release.SetResult();
        await Assert.ThrowsAsync<IOException>(() => operation);
        await drain.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task ExclusiveCriticalOperationsAreSerializedWithoutDeadlock()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var concurrent = 0;
        var maximum = 0;
        var options = ApplicationOperationOptions.Critical("backup", "vault-backup-mutation");
        var first = coordinator.ExecuteAsync(options, async _ =>
        {
            maximum = Math.Max(maximum, Interlocked.Increment(ref concurrent));
            firstStarted.SetResult();
            await releaseFirst.Task;
            Interlocked.Decrement(ref concurrent);
        });
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = coordinator.ExecuteAsync(options with { Name = "restore" }, _ =>
        {
            maximum = Math.Max(maximum, Interlocked.Increment(ref concurrent));
            Interlocked.Decrement(ref concurrent);
            return Task.CompletedTask;
        });
        await Task.Delay(50);
        Assert.False(second.IsCompleted);
        coordinator.BeginShutdown();
        var drain = coordinator.WaitForDrainAsync();
        releaseFirst.SetResult();
        await Task.WhenAll(first, second, drain).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, maximum);
    }

    [Fact]
    public async Task ShutdownPipelineDrainsThenReleasesSessionAndServicesOnce()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        var operation = coordinator.ExecuteAsync(ApplicationOperationOptions.Critical("write"), async _ =>
        {
            started.SetResult();
            await release.Task;
            order.Add("operation");
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var first = coordinator.ShutdownAsync(
            () => { order.Add("session"); return Task.CompletedTask; },
            () => { order.Add("services"); return Task.CompletedTask; });
        var second = coordinator.ShutdownAsync(
            () => throw new InvalidOperationException("The second shutdown callback must not run."),
            () => throw new InvalidOperationException("The second shutdown callback must not run."));
        Assert.Same(first, second);
        Assert.Empty(order);
        release.SetResult();

        await Task.WhenAll(operation, first, second).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(["operation", "session", "services"], order);
    }
}
