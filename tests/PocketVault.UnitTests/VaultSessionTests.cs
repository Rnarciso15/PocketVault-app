// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

public sealed class VaultSessionTests
{
    [Fact]
    public async Task RevocationRejectsAnActiveOperationAndConcurrentWaiters()
    {
        await using var manager = new VaultSessionManager(new FakeVaultService());
        var session = await manager.UnlockAsync("synthetic"u8.ToArray());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = session.RunAsync(async _ =>
        {
            started.SetResult();
            await release.Task;
            return 1;
        });
        await started.Task;
        var waiterExecutions = 0;
        var waiters = Enumerable.Range(0, 4)
            .Select(_ => session.RunAsync(_ =>
            {
                Interlocked.Increment(ref waiterExecutions);
                return Task.FromResult(2);
            }))
            .ToArray();
        manager.RevokeCurrent();
        release.SetResult();
        await Assert.ThrowsAsync<VaultLockedException>(() => active);
        foreach (var waiter in waiters)
        {
            var exception = await Record.ExceptionAsync(() => waiter);
            Assert.True(exception is OperationCanceledException or VaultLockedException,
                $"A waiter was expected to be cancelled or rejected as locked, but received {exception?.GetType().Name ?? "no exception"}.");
        }
        Assert.Equal(0, Volatile.Read(ref waiterExecutions));
        await Assert.ThrowsAsync<VaultLockedException>(() => session.RunAsync(_ => Task.FromResult(3)));
    }

    [Fact]
    public async Task LockIsIdempotentAndInvalidatesAnInFlightResult()
    {
        await using var manager = new VaultSessionManager(new FakeVaultService());
        var session = await manager.UnlockAsync("synthetic"u8.ToArray());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = session.RunAsync(async _ =>
        {
            started.SetResult();
            await release.Task;
            return "stale result";
        });
        await started.Task;
        var firstLock = session.LockAsync();
        var secondLock = session.LockAsync();
        release.SetResult();
        await Assert.ThrowsAsync<VaultLockedException>(() => operation);
        await Task.WhenAll(firstLock, secondLock);
        Assert.False(session.IsUnlocked);
        await Assert.ThrowsAsync<VaultLockedException>(() => session.RunAsync(_ => Task.FromResult(1)));
    }

    [Fact]
    public async Task NewUnlockInvalidatesThePriorSession()
    {
        var service = new FakeVaultService();
        await using var manager = new VaultSessionManager(service);
        var first = await manager.UnlockAsync("synthetic one"u8.ToArray());
        var second = await manager.UnlockAsync("synthetic two"u8.ToArray());
        Assert.False(first.IsUnlocked);
        Assert.True(second.IsUnlocked);
        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.Same(second, manager.Current);
        await manager.LockAsync();
        Assert.Null(manager.Current);
    }

    private static VaultAccess CreateAccess()
    {
        var header = new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            new byte[16], Guid.NewGuid(), [1]);
        return new VaultAccess(header, new SensitiveBuffer(RandomNumberGenerator.GetBytes(32)));
    }

    private sealed class FakeVaultService : IVaultService
    {
        public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.FromResult(CreateAccess());
        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
