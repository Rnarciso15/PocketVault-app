// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

public sealed class CoordinatedLifecycleTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task ExitDuringCrudWaitsForWriteBeforeSessionLock()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var vault = new ControlledVaultService();
        var scheduler = new RecordingBackupScheduler();
        await using var sessions = new VaultSessionManager(vault);
        var session = await sessions.UnlockAsync("synthetic"u8.ToArray());
        var service = new SessionVaultService(vault, coordinator, scheduler);
        var write = service.CreateEntryAsync(session, Entry());
        await vault.WriteStarted.Task.WaitAsync(Timeout);

        coordinator.BeginShutdown();
        var drain = coordinator.WaitForDrainAsync();
        Assert.False(drain.IsCompleted);
        vault.WriteRelease.SetResult();
        await write.WaitAsync(Timeout);
        Assert.Equal(1, scheduler.Schedules);
        await drain.WaitAsync(Timeout);
        await sessions.LockAsync().WaitAsync(Timeout);
        Assert.False(session.IsUnlocked);
    }

    [Fact]
    public async Task LockDuringCrudCancelsWriteAndDoesNotDeadlock()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var vault = new ControlledVaultService();
        var scheduler = new RecordingBackupScheduler();
        await using var sessions = new VaultSessionManager(vault);
        var session = await sessions.UnlockAsync("synthetic"u8.ToArray());
        var service = new SessionVaultService(vault, coordinator, scheduler);
        var write = service.CreateEntryAsync(session, Entry());
        await vault.WriteStarted.Task.WaitAsync(Timeout);

        var locking = sessions.LockAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write).WaitAsync(Timeout);
        await locking.WaitAsync(Timeout);
        Assert.Equal(0, scheduler.Schedules);
        Assert.False(session.IsUnlocked);
    }

    [Fact]
    public async Task ExitDuringBackupCreationWaitsForCompletion()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var inner = new ControlledBackupService();
        var service = new CoordinatedBackupService(inner, coordinator);
        var operation = service.CreateAsync();
        await inner.CreateStarted.Task.WaitAsync(Timeout);

        coordinator.BeginShutdown();
        var drain = coordinator.WaitForDrainAsync();
        Assert.False(drain.IsCompleted);
        inner.CreateRelease.SetResult();
        await operation.WaitAsync(Timeout);
        await drain.WaitAsync(Timeout);
    }

    [Fact]
    public async Task ExitDuringRestoreWaitsForCompletion()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var inner = new ControlledBackupService();
        var service = new CoordinatedBackupService(inner, coordinator);
        var operation = service.RestoreAsync("synthetic.pvbak", true);
        await inner.RestoreStarted.Task.WaitAsync(Timeout);

        coordinator.BeginShutdown();
        var drain = coordinator.WaitForDrainAsync();
        Assert.False(drain.IsCompleted);
        inner.RestoreRelease.SetResult();
        await operation.WaitAsync(Timeout);
        await drain.WaitAsync(Timeout);
    }

    [Fact]
    public async Task ExitDuringSettingsSaveWaitsForReplacement()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var inner = new ControlledSettingsStore();
        var scheduler = new RecordingBackupScheduler();
        var store = new CoordinatedSecuritySettingsStore(inner, coordinator, scheduler);
        var operation = store.SaveAsync(new AutoLockSettings(15, true));
        await inner.SaveStarted.Task.WaitAsync(Timeout);

        coordinator.BeginShutdown();
        var drain = coordinator.WaitForDrainAsync();
        Assert.False(drain.IsCompleted);
        inner.SaveRelease.SetResult();
        await operation.WaitAsync(Timeout);
        Assert.Equal(1, scheduler.Schedules);
        await drain.WaitAsync(Timeout);
    }

    [Fact]
    public async Task BackupCreationAndRestoreAreMutuallyExclusive()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var inner = new ControlledBackupService();
        var service = new CoordinatedBackupService(inner, coordinator);
        var create = service.CreateAsync();
        await inner.CreateStarted.Task.WaitAsync(Timeout);
        var restore = service.RestoreAsync("synthetic.pvbak", true);

        await Task.Delay(50);
        Assert.False(inner.RestoreStarted.Task.IsCompleted);
        inner.CreateRelease.SetResult();
        await inner.RestoreStarted.Task.WaitAsync(Timeout);
        inner.RestoreRelease.SetResult();
        await Task.WhenAll(create, restore).WaitAsync(Timeout);
        Assert.Equal(1, inner.MaximumConcurrentMutations);
    }

    [Fact]
    public async Task TwoBackupCreationsAreSerialized()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var inner = new ControlledBackupService();
        var service = new CoordinatedBackupService(inner, coordinator);
        var first = service.CreateAsync();
        await inner.CreateStarted.Task.WaitAsync(Timeout);
        var second = service.CreateAsync();

        await Task.Delay(50);
        Assert.Equal(1, inner.MaximumConcurrentMutations);
        inner.CreateRelease.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Timeout);
        Assert.Equal(1, inner.MaximumConcurrentMutations);
    }

    [Fact]
    public async Task TwoRestoresAreMutuallyExclusive()
    {
        using var coordinator = new ApplicationOperationCoordinator();
        var inner = new SequencedRestoreBackupService();
        var service = new CoordinatedBackupService(inner, coordinator);
        var first = service.RestoreAsync("first.pvbak", true);
        await inner.FirstStarted.Task.WaitAsync(Timeout);
        var second = service.RestoreAsync("second.pvbak", true);

        await Task.Delay(50);
        Assert.False(inner.SecondStarted.Task.IsCompleted);
        inner.ReleaseFirst.SetResult();
        await inner.SecondStarted.Task.WaitAsync(Timeout);
        inner.ReleaseSecond.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Timeout);
        Assert.Equal(1, inner.MaximumConcurrent);
    }

    private static LoginEntry Entry() => new(Guid.Empty, "Synthetic", "synthetic-user", "synthetic-palavra-passe", "", "", null, [], false, 0);

    private static VaultAccess CreateAccess()
    {
        var header = new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            new byte[16], Guid.NewGuid(), [1]);
        return new VaultAccess(header, new SensitiveBuffer(RandomNumberGenerator.GetBytes(32)));
    }

    private sealed class RecordingBackupScheduler : IPostCommitBackupScheduler
    {
        public event Action<AutomaticBackupState>? StateChanged;
        public int Schedules { get; private set; }
        public Task ScheduleAsync(CancellationToken cancellationToken = default)
        { Schedules++; StateChanged?.Invoke(new AutomaticBackupState(true, DateTimeOffset.UtcNow.AddMinutes(5))); return Task.CompletedTask; }
        public Task RetryPendingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RetryNowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AutomaticBackupState> GetStateAsync(CancellationToken cancellationToken = default) => Task.FromResult(AutomaticBackupState.Empty);
        public Task MarkExternalBackupCompletedAsync(AutomaticBackupState observedState, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    internal sealed class ControlledVaultService : IVaultService
    {
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WriteRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.FromResult(CreateAccess());
        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<LoginEntry>>([]);
        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) => Task.FromResult<LoginEntry?>(null);
        public async Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default)
        {
            WriteStarted.TrySetResult();
            await WriteRelease.Task.WaitAsync(cancellationToken);
            return entry with { Id = Guid.NewGuid(), Revision = 1 };
        }
        public async Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default)
        {
            WriteStarted.TrySetResult();
            await WriteRelease.Task.WaitAsync(cancellationToken);
            var count = 0;
            await foreach (var _ in entries.WithCancellation(cancellationToken)) written?.Report(++count);
            return count;
        }
        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => Task.FromResult(entry);
        public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ControlledBackupService : IBackupService
    {
        private int _concurrent;
        private int _maximum;
        public TaskCompletionSource CreateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CreateRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource RestoreStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource RestoreRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int MaximumConcurrentMutations => _maximum;
        public Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BackupDescriptor>>([]);
        public async Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default)
        {
            Enter(); CreateStarted.TrySetResult();
            try { await CreateRelease.Task.WaitAsync(cancellationToken); return new("synthetic.pvbak", DateTimeOffset.UtcNow, 1); }
            finally { Interlocked.Decrement(ref _concurrent); }
        }
        public async Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default)
        {
            Enter(); RestoreStarted.TrySetResult();
            try { await RestoreRelease.Task.WaitAsync(cancellationToken); }
            finally { Interlocked.Decrement(ref _concurrent); }
        }
        private void Enter()
        {
            var current = Interlocked.Increment(ref _concurrent);
            int observed;
            while (current > (observed = Volatile.Read(ref _maximum)) && Interlocked.CompareExchange(ref _maximum, current, observed) != observed) { }
        }
    }

    private sealed class SequencedRestoreBackupService : IBackupService
    {
        private int _calls;
        private int _concurrent;
        private int _maximum;
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int MaximumConcurrent => _maximum;
        public Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BackupDescriptor>>([]);
        public Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref _calls);
            var current = Interlocked.Increment(ref _concurrent);
            _maximum = Math.Max(_maximum, current);
            try
            {
                if (call == 1) { FirstStarted.SetResult(); await ReleaseFirst.Task.WaitAsync(cancellationToken); }
                else { SecondStarted.SetResult(); await ReleaseSecond.Task.WaitAsync(cancellationToken); }
            }
            finally { Interlocked.Decrement(ref _concurrent); }
        }
    }

    private sealed class ControlledSettingsStore : ISecuritySettingsStore
    {
        public TaskCompletionSource SaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SaveRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AutoLockSettings());
        public async Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default)
        {
            SaveStarted.SetResult();
            await SaveRelease.Task.WaitAsync(cancellationToken);
        }
    }
}
