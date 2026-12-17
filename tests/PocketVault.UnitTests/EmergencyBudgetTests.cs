// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using PocketVault.Infrastructure.Lifecycle;
using PocketVault.Application.Lifecycle;

namespace PocketVault.UnitTests;

/// <summary>
/// O prazo da saída de emergência cobre os três passos, e não só o primeiro.
/// </summary>
/// <remarks>
/// A libertação da sessão chega a <c>VaultSession.LockAsync</c>, que espera pelo portão sem limite: com uma
/// operação presa em I/O para um volume que saiu, a saída ficaria ao watchdog.
/// </remarks>
public sealed class EmergencyBudgetTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(200);

    /// <summary>Folgado de propósito: o que se afirma é «não espera pelo passo preso», não um relógio.</summary>
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task AStuckSessionReleaseDoesNotHoldTheShutdownOpen()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        using var stuck = new SemaphoreSlim(0, 1);
        var servicesReleased = false;

        var clock = Stopwatch.StartNew();
        await coordinator.ShutdownAsync(
            releaseSessionAsync: () => stuck.WaitAsync(Generous),
            releaseServicesAsync: () => { servicesReleased = true; return Task.CompletedTask; },
            drainTimeout: Budget).WaitAsync(Generous);
        clock.Stop();

        Assert.True(clock.Elapsed < Generous, $"A saída esperou {clock.Elapsed} pelo passo preso.");
        Assert.True(servicesReleased, "O passo seguinte tem de correr na mesma: é ele que liberta o resto.");
        stuck.Release();
    }

    [Fact]
    public async Task TheBudgetIsSharedAndNotOnePerStep()
    {
        var clock = new AdvancingTimeProvider();
        using var coordinator = new ApplicationOperationCoordinator(clock);
        using var stuck = new SemaphoreSlim(0, 2);
        Task? session = null;
        Task? services = null;
        var shutdown = coordinator.ShutdownAsync(
            releaseSessionAsync: () => session = stuck.WaitAsync(),
            releaseServicesAsync: () => services = stuck.WaitAsync(),
            drainTimeout: Budget);

        try
        {
            Assert.Equal(1, clock.TimerCount);
            clock.Advance(Budget);
            var completed = await Task.WhenAny(shutdown, clock.SecondTimerCreated.Task).WaitAsync(Generous);
            Assert.Same(shutdown, completed);
            await shutdown;
            Assert.NotNull(session);
            Assert.NotNull(services);
            Assert.Equal(1, clock.TimerCount);
        }
        finally
        {
            clock.Advance(Generous);
            stuck.Release(2);
            if (session is not null && services is not null)
                await Task.WhenAll(session, services).WaitAsync(Generous);
            await shutdown.WaitAsync(Generous);
        }
    }

    [Fact]
    public async Task EveryStepIsStartedEvenWhenTheBudgetIsAlreadySpent()
    {
        // O orçamento decide se se espera, não se se corre: saltar a libertação deixaria a aplicação no estado que isto evita.
        using var coordinator = new ApplicationOperationCoordinator();
        var sessionStarted = false;
        var servicesStarted = false;

        await coordinator.ShutdownAsync(
            releaseSessionAsync: () => { sessionStarted = true; return Task.Delay(150); },
            releaseServicesAsync: () => { servicesStarted = true; return Task.Delay(150); },
            drainTimeout: TimeSpan.FromTicks(1)).WaitAsync(Generous);

        Assert.True(sessionStarted);
        Assert.True(servicesStarted);
    }

    [Fact]
    public async Task WithoutADeadlineTheShutdownStillWaitsForEverything()
    {
        // A saída pedida pelo utilizador não tem prazo: uma escrita admitida acaba em vez de ser abandonada.
        using var coordinator = new ApplicationOperationCoordinator();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;

        var shutdown = coordinator.ShutdownAsync(
            releaseSessionAsync: async () => { await release.Task; finished = true; },
            releaseServicesAsync: () => Task.CompletedTask);

        await Task.Delay(50);
        Assert.False(shutdown.IsCompleted, "Sem prazo, a saída não pode desistir de esperar.");

        release.SetResult();
        await shutdown.WaitAsync(Generous);
        Assert.True(finished);
    }

    [Fact]
    public async Task AFailureInAStepThatWasAbandonedDoesNotSurfaceLater()
    {
        // Arrumação, não tratamento de erro: evita uma exceção sem dono no finalizador.
        using var coordinator = new ApplicationOperationCoordinator();
        var unobserved = 0;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args) => Interlocked.Increment(ref unobserved);
        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await coordinator.ShutdownAsync(
                releaseSessionAsync: async () => { await Task.Delay(30); throw new InvalidOperationException("abandonado"); },
                releaseServicesAsync: () => Task.CompletedTask,
                drainTimeout: TimeSpan.FromTicks(1)).WaitAsync(Generous);

            await Task.Delay(100);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally { TaskScheduler.UnobservedTaskException -= OnUnobserved; }
    }

    private sealed class AdvancingTimeProvider : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<ManualTimer> _timers = [];
        private long _timestamp;

        public TaskCompletionSource SecondTimerCreated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int TimerCount { get { lock (_sync) return _timers.Count; } }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _timestamp);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            int count;
            lock (_sync)
            {
                _timers.Add(timer);
                count = _timers.Count;
            }
            timer.Change(dueTime, period);
            if (count == 2) SecondTimerCreated.TrySetResult();
            return timer;
        }

        public void Advance(TimeSpan amount)
        {
            var now = Interlocked.Add(ref _timestamp, amount.Ticks);
            ManualTimer[] timers;
            lock (_sync) timers = [.. _timers];
            foreach (var timer in timers) timer.FireIfDue(now);
        }

        private sealed class ManualTimer(AdvancingTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            private readonly object _sync = new();
            private long _dueTimestamp = long.MaxValue;
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            private bool _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_sync)
                {
                    if (_disposed) return false;
                    _period = period;
                    _dueTimestamp = dueTime == Timeout.InfiniteTimeSpan
                        ? long.MaxValue
                        : owner.GetTimestamp() + dueTime.Ticks;
                    return true;
                }
            }

            public void Dispose()
            {
                lock (_sync) _disposed = true;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            public void FireIfDue(long now)
            {
                lock (_sync)
                {
                    if (_disposed || now < _dueTimestamp) return;
                    _dueTimestamp = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero
                        ? long.MaxValue
                        : now + _period.Ticks;
                }
                callback(state);
            }
        }
    }
}

/// <summary>
/// Bloquear e descartar uma sessão ao mesmo tempo não pode tocar num semáforo já libertado.
/// </summary>
/// <remarks>
/// O <c>VaultSessionManager</c> serializa os dois, pelo que o caso não é alcançável hoje; o perigo é latente.
/// </remarks>
public sealed class VaultSessionLockIdempotenceTests
{
    [Fact]
    public async Task LockingTwiceIsHarmless()
    {
        await using var sessions = new PocketVault.Application.Vaults.VaultSessionManager(new CoordinatedLifecycleTests.ControlledVaultService());
        var session = await sessions.UnlockAsync("synthetic"u8.ToArray());

        await session.LockAsync();
        await session.LockAsync();
        await session.LockAsync();

        Assert.False(session.IsUnlocked);
    }

    [Fact]
    public async Task LockingWhileDisposingDoesNotThrow()
    {
        var sessions = new PocketVault.Application.Vaults.VaultSessionManager(new CoordinatedLifecycleTests.ControlledVaultService());
        var session = await sessions.UnlockAsync("synthetic"u8.ToArray());

        // Muitas voltas, porque a corrida é estreita: o que se procura é o instante entre o
        // `Release` do dispose e o `Dispose` do próprio semáforo.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var locking = Task.Run(() => session.LockAsync());
            var disposing = Task.Run(async () => await session.DisposeAsync());
            await Task.WhenAll(locking, disposing);
        }

        await sessions.DisposeAsync();
    }

    [Fact]
    public async Task DisposingTwiceIsHarmless()
    {
        await using var sessions = new PocketVault.Application.Vaults.VaultSessionManager(new CoordinatedLifecycleTests.ControlledVaultService());
        var session = await sessions.UnlockAsync("synthetic"u8.ToArray());

        await session.DisposeAsync();
        await session.DisposeAsync();
    }
}
