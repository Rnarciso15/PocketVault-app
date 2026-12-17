// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

public sealed class AutoLockControllerTests
{
    [Fact]
    public async Task LocksAfterTheConfiguredInactivityPeriod()
    {
        var sessions = new RecordingSessionManager { HasCurrent = true };
        var clock = new ManualClock();
        var controller = new AutoLockController(sessions, clock, new AutoLockSettings(1));
        clock.Advance(TimeSpan.FromSeconds(59));
        await controller.EvaluateAsync();
        Assert.Equal(0, sessions.LockCalls);
        clock.Advance(TimeSpan.FromSeconds(1));
        await controller.EvaluateAsync();
        Assert.Equal(1, sessions.LockCalls);
    }

    [Fact]
    public async Task MinimizeOnlyLocksWhenConfigured()
    {
        var sessions = new RecordingSessionManager { HasCurrent = true };
        var controller = new AutoLockController(sessions, new ManualClock(), new AutoLockSettings(5, LockOnMinimize: false));
        await controller.NotifyMinimizedAsync();
        Assert.Equal(0, sessions.LockCalls);
        controller.Configure(new AutoLockSettings(5, LockOnMinimize: true));
        await controller.NotifyMinimizedAsync();
        Assert.Equal(1, sessions.LockCalls);
    }

    [Fact]
    public async Task StaleIdleEvaluationCannotLockAReplacementSession()
    {
        await using var sessions = new VaultSessionManager(new ReplacementVaultService());
        var clock = new BarrierClock();
        var controller = new AutoLockController(sessions, clock, new AutoLockSettings(1));
        _ = await sessions.UnlockAsync("synthetic"u8.ToArray());
        clock.BlockNextRead();

        var evaluation = Task.Run(() => controller.EvaluateAsync());
        await clock.ReadEntered.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMinutes(2));
        await sessions.LockAsync();
        var replacement = await sessions.UnlockAsync("synthetic"u8.ToArray());
        clock.ReleaseRead();

        await evaluation;

        Assert.Same(replacement, sessions.Current);
        Assert.True(replacement.IsUnlocked);
    }

    private sealed class ManualClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = DateTimeOffset.UnixEpoch;
        public void Advance(TimeSpan elapsed) => UtcNow += elapsed;
    }

    private sealed class BarrierClock : IClock
    {
        private TaskCompletionSource? _entered;
        private ManualResetEventSlim? _release;
        private int _blockNext;
        public DateTimeOffset UtcNow { get; private set; } = DateTimeOffset.UnixEpoch;
        public Task ReadEntered => _entered?.Task ?? throw new InvalidOperationException("No clock barrier is configured.");
        public void Advance(TimeSpan elapsed) => UtcNow += elapsed;
        public void BlockNextRead()
        {
            _entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = new ManualResetEventSlim();
            Volatile.Write(ref _blockNext, 1);
        }
        public void ReleaseRead() => _release?.Set();
        DateTimeOffset IClock.UtcNow
        {
            get
            {
                if (Interlocked.Exchange(ref _blockNext, 0) == 1)
                {
                    _entered!.TrySetResult();
                    var release = _release!;
                    if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Synthetic clock barrier was not released.");
                    release.Dispose();
                    _release = null;
                }
                return UtcNow;
            }
        }
    }

    private sealed class ReplacementVaultService : IVaultService
    {
        public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default)
        {
            var header = new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
                new byte[16], Guid.NewGuid(), [1]);
            return Task.FromResult(new VaultAccess(header, new SensitiveBuffer(new byte[32])));
        }
        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingSessionManager : IVaultSessionManager
    {
        public bool HasCurrent { get; set; }
        public int LockCalls { get; private set; }
        public IVaultSession? Current => HasCurrent ? StubSession.Instance : null;
        public Task<IVaultSession> UnlockAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockAsync() { LockCalls++; HasCurrent = false; return Task.CompletedTask; }
        public Task LockAsync(IVaultSession expectedSession) => ReferenceEquals(Current, expectedSession) ? LockAsync() : Task.CompletedTask;
        public void RevokeCurrent() { HasCurrent = false; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubSession : IVaultSession
    {
        public static StubSession Instance { get; } = new();
        public Guid SessionId => Guid.Empty;
        public bool IsUnlocked => true;
        public CancellationToken CancellationToken => CancellationToken.None;
        public Task LockAsync() => Task.CompletedTask;
        public void Revoke() { }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
