// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Core.Backups;

namespace PocketVault.UnitTests;

public sealed class AutomaticBackupSchedulerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PocketVaultAutoBackup", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ChangesWithinFiveMinutes_CreateOneExternalGenerationAtTheLatestDeadline()
    {
        Directory.CreateDirectory(_root);
        var now = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
        var time = new TestTimeProvider(now);
        var store = new MemoryStateStore();
        var writer = new FakeBackupCreation();
        await using var scheduler = new AutomaticBackupScheduler(store, new DestinationStore(_root), writer, time);
        var states = new List<AutomaticBackupState>();
        scheduler.StateChanged += states.Add;

        await scheduler.ScheduleAsync();
        time.UtcNow = now.AddMinutes(2);
        await scheduler.ScheduleAsync();
        var pending = await scheduler.GetStateAsync();

        Assert.Equal(new AutomaticBackupState(true, now.AddMinutes(7), now), pending);
        Assert.Equal(0, writer.ExternalCalls);
        time.UtcNow = pending.RunAfterUtc!.Value;
        await scheduler.RetryPendingAsync();

        Assert.Equal(1, writer.ExternalCalls);
        Assert.Equal(AutomaticBackupState.Empty, await scheduler.GetStateAsync());
        Assert.Contains(AutomaticBackupState.Empty, states);
    }

    [Fact]
    public async Task MissingDestinationRetriesWhenItReturnsAndFailureStaysPendingUntilPromotion()
    {
        Directory.CreateDirectory(_root);
        var time = new TestTimeProvider(DateTimeOffset.Parse("2026-11-15T10:00:00Z"));
        var store = new MemoryStateStore();
        var destination = new DestinationStore(null);
        var writer = new FakeBackupCreation();
        await using var scheduler = new AutomaticBackupScheduler(store, destination, writer, time);
        await scheduler.ScheduleAsync();
        time.UtcNow = (await scheduler.GetStateAsync()).RunAfterUtc!.Value;

        await scheduler.RetryPendingAsync();
        Assert.True((await scheduler.GetStateAsync()).HasPendingBackup);
        Assert.Equal(0, writer.ExternalCalls);
        Assert.Equal(0, writer.InternalCalls);

        var unavailableRetry = await scheduler.GetStateAsync();
        Assert.True(unavailableRetry.RunAfterUtc > time.UtcNow);
        destination.Directory = _root;
        writer.FailExternal = true;
        time.UtcNow = unavailableRetry.RunAfterUtc!.Value;
        await scheduler.RetryPendingAsync();
        Assert.True((await scheduler.GetStateAsync()).HasPendingBackup);
        Assert.Equal(1, writer.ExternalCalls);

        var failedRetry = await scheduler.GetStateAsync();
        Assert.True(failedRetry.RunAfterUtc > time.UtcNow);
        writer.FailExternal = false;
        time.UtcNow = failedRetry.RunAfterUtc!.Value;
        await scheduler.RetryPendingAsync();
        Assert.Equal(2, writer.ExternalCalls);
        Assert.Equal(AutomaticBackupState.Empty, await scheduler.GetStateAsync());
    }

    [Fact]
    public async Task ManualExternalBackupSatisfiesOnlyTheObservedPendingGeneration()
    {
        Directory.CreateDirectory(_root);
        var time = new TestTimeProvider(DateTimeOffset.Parse("2026-11-15T10:00:00Z"));
        var store = new MemoryStateStore();
        var writer = new FakeBackupCreation();
        await using var scheduler = new AutomaticBackupScheduler(store, new DestinationStore(_root), writer, time);
        await scheduler.ScheduleAsync();
        var observed = await scheduler.GetStateAsync();

        await scheduler.ScheduleAsync();
        await scheduler.MarkExternalBackupCompletedAsync(observed);
        Assert.True((await scheduler.GetStateAsync()).HasPendingBackup);

        var latest = await scheduler.GetStateAsync();
        await scheduler.MarkExternalBackupCompletedAsync(latest);
        Assert.Equal(AutomaticBackupState.Empty, await scheduler.GetStateAsync());
    }

    [Fact]
    public async Task DuePendingBackupIsRetriedAfterSchedulerRecreation()
    {
        Directory.CreateDirectory(_root);
        var now = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
        var time = new TestTimeProvider(now);
        var persisted = new MemoryStateStore(new AutomaticBackupState(true, now.AddMinutes(-1)));
        var writer = new FakeBackupCreation();
        await using (var scheduler = new AutomaticBackupScheduler(persisted, new DestinationStore(_root), writer, time))
            await scheduler.RetryPendingAsync();

        Assert.Equal(1, writer.ExternalCalls);
        Assert.Equal(AutomaticBackupState.Empty, persisted.State);
    }

    [Fact]
    public async Task ScheduleDuringExternalBackup_DoesNotCancelTheRunningBackupAndRearmsForTheNewChange()
    {
        Directory.CreateDirectory(_root);
        var now = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
        var time = new ManualTimeProvider(now);
        var store = new MemoryStateStore();
        var writer = new FakeBackupCreation { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var scheduler = new AutomaticBackupScheduler(store, new DestinationStore(_root), writer, time);

        await scheduler.ScheduleAsync();
        time.Advance(TimeSpan.FromMinutes(5));
        await writer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Uma nova alteração chega enquanto o backup corre: arma o temporizador de novo.
        await scheduler.ScheduleAsync();
        await Task.Delay(50);
        Assert.False(writer.LastToken.IsCancellationRequested, "o backup em curso não pode ser cancelado por ScheduleAsync");
        Assert.Equal(0, writer.CancelledCalls);

        writer.Gate.SetResult();
        await writer.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // A alteração posterior continua pendente (não foi coberta por este backup) e o temporizador foi rearmado.
        await WaitUntilAsync(async () => (await scheduler.GetStateAsync()).HasPendingBackup);
        var pending = await scheduler.GetStateAsync();
        Assert.True(pending.HasPendingBackup);
        Assert.Equal(1, writer.ExternalCalls);
        Assert.Equal(0, writer.CancelledCalls);
    }

    [Fact]
    public async Task DisposeCancelsARunningTimerBackup()
    {
        Directory.CreateDirectory(_root);
        var now = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
        var time = new ManualTimeProvider(now);
        var writer = new FakeBackupCreation { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var scheduler = new AutomaticBackupScheduler(new MemoryStateStore(), new DestinationStore(_root), writer, time);

        await scheduler.ScheduleAsync();
        time.Advance(TimeSpan.FromMinutes(5));
        await writer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await scheduler.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, writer.CancelledCalls);
    }

    [Fact]
    public async Task ContinuousChanges_NeverPushTheDeadlineBeyondThirtyMinutesFromTheFirstPendingChange()
    {
        Directory.CreateDirectory(_root);
        var first = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
        var time = new TestTimeProvider(first);
        var store = new MemoryStateStore();
        await using var scheduler = new AutomaticBackupScheduler(store, new DestinationStore(_root), new FakeBackupCreation(), time);

        await scheduler.ScheduleAsync();
        for (var minute = 4; minute <= 28; minute += 4)
        {
            time.UtcNow = first.AddMinutes(minute);
            await scheduler.ScheduleAsync();
        }
        // Aos 28 min o prazo «agora + 5» seria 33 min; o tecto mantém-no em 30.
        Assert.Equal(first.AddMinutes(30), (await scheduler.GetStateAsync()).RunAfterUtc);

        time.UtcNow = first.AddMinutes(29);
        await scheduler.ScheduleAsync();
        var capped = await scheduler.GetStateAsync();
        Assert.True(capped.RunAfterUtc <= first.AddMinutes(30).AddMilliseconds(1));
        Assert.Equal(first, capped.FirstPendingUtc);
    }

    [Fact]
    public async Task SuccessfulBackupClearsTheFirstPendingMarkerSoTheNextChangeStartsANewWindow()
    {
        Directory.CreateDirectory(_root);
        var first = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
        var time = new TestTimeProvider(first);
        var store = new MemoryStateStore();
        await using var scheduler = new AutomaticBackupScheduler(store, new DestinationStore(_root), new FakeBackupCreation(), time);
        await scheduler.ScheduleAsync();
        time.UtcNow = first.AddMinutes(5);
        await scheduler.RetryPendingAsync();
        Assert.Equal(AutomaticBackupState.Empty, await scheduler.GetStateAsync());

        time.UtcNow = first.AddHours(2);
        await scheduler.ScheduleAsync();

        var next = await scheduler.GetStateAsync();
        Assert.Equal(first.AddHours(2), next.FirstPendingUtc);
        Assert.Equal(first.AddHours(2).AddMinutes(5), next.RunAfterUtc);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("A condição não se verificou a tempo.");
            await Task.Delay(10);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }

    private sealed class MemoryStateStore : IAutomaticBackupStateStore
    {
        public MemoryStateStore(AutomaticBackupState? state = null) => State = state ?? AutomaticBackupState.Empty;
        public AutomaticBackupState State { get; private set; }
        public Task<AutomaticBackupState> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(State);
        public Task SaveAsync(AutomaticBackupState state, CancellationToken cancellationToken = default)
        { State = state; return Task.CompletedTask; }
    }

    private sealed class DestinationStore(string? directory) : IExternalBackupDestinationStore
    {
        public string? Directory { get; set; } = directory;
        public Task<string?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Directory);
        public Task SaveAsync(string destinationDirectory, CancellationToken cancellationToken = default)
        { Directory = destinationDirectory; return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken = default)
        { Directory = null; return Task.CompletedTask; }
    }

    private sealed class FakeBackupCreation : IFullBackupCreation
    {
        public int ExternalCalls { get; private set; }
        public int InternalCalls { get; private set; }
        public bool FailExternal { get; set; }
        public int CancelledCalls { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public TaskCompletionSource? Gate { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new FullBackupEstimate(1, 0, 0));
        public Task<FullBackupSummary> CreateAsync(IProgress<long>? progress, CancellationToken cancellationToken = default)
        { InternalCalls++; return Task.FromResult(Summary()); }
        public async Task<FullBackupSummary> CreateExternalAsync(string destinationDirectory, IProgress<long>? progress,
            CancellationToken cancellationToken = default)
        {
            ExternalCalls++;
            LastToken = cancellationToken;
            if (Gate is not null)
            {
                Started.TrySetResult();
                try { await Gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { CancelledCalls++; throw; }
                finally { Completed.TrySetResult(); }
            }
            if (FailExternal) throw new IOException("synthetic writer failure");
            return Summary();
        }
        private static FullBackupSummary Summary() => new(new BackupDescriptor("synthetic.pvbak-full", DateTimeOffset.UtcNow, 1), 0, 0);
    }

    /// <summary>Relógio com temporizadores manuais: Task.Delay só termina quando o teste avança o tempo.</summary>
    private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, _utcNow + dueTime);
            lock (_timers) _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            _utcNow += by;
            ManualTimer[] due;
            lock (_timers) due = _timers.Where(timer => !timer.Disposed && timer.DueUtc <= _utcNow).ToArray();
            foreach (var timer in due) timer.Fire();
        }

        private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset dueUtc) : ITimer
        {
            public DateTimeOffset DueUtc { get; } = dueUtc;
            public bool Disposed { get; private set; }
            public void Fire() { if (!Disposed) { Disposed = true; callback(state); } }
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
        }
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
