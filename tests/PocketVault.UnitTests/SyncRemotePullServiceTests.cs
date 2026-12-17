// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

public sealed class SyncRemotePullServiceTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");

    [Fact]
    public async Task PullUntilCurrentAppliesEveryPageBeforeItReturns()
    {
        var repository = new SyncRepository();
        var source = new BatchSource(
        [
            new SyncRemoteApplyBatch(2, [Mutation("11111111-1111-1111-1111-111111111111")]),
            new SyncRemoteApplyBatch(4, [Mutation("22222222-2222-2222-2222-222222222222")]),
            new SyncRemoteApplyBatch(4, [])
        ]);
        var service = new SyncRemotePullService(repository, source);

        var result = await service.PullUntilCurrentAsync(new OpenSession(), Vault);

        Assert.Equal(4, result.Cursor);
        Assert.Equal([0, 2, 4], source.Cursors);
        Assert.Equal([2, 4], repository.Applied.Select(batch => batch.Cursor));
        Assert.Equal(4, repository.Cursor.StoreVersion);
    }

    [Fact]
    public async Task PullUntilCurrentRefusesAChangingPageThatDoesNotAdvanceTheCursor()
    {
        var repository = new SyncRepository();
        var source = new BatchSource([new SyncRemoteApplyBatch(0, [Mutation("11111111-1111-1111-1111-111111111111")])]);
        var service = new SyncRemotePullService(repository, source);

        await Assert.ThrowsAsync<SyncRecoveryDataException>(() => service.PullUntilCurrentAsync(new OpenSession(), Vault));

        Assert.Empty(repository.Applied);
    }

    private static SyncOutboxItem Intent(VaultRecordType type) =>
        new(Guid.NewGuid(), type, SyncOperationKind.Create, Guid.NewGuid(), null, 1, [1], Guid.NewGuid(), DateTimeOffset.UtcNow);

    private sealed class QueueDispatcher(SyncRepository repository) : ISyncOutboxDispatcher
    {
        public int Calls;
        public Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            Calls++;
            var applied = repository.Pending.Count;
            repository.Pending.Clear();
            return Task.FromResult(new SyncOutboxDispatchResult(applied, 0));
        }
    }

    private static SyncRemoteMutation Mutation(string id) =>
        new(VaultRecordType.Note, Guid.Parse(id), 9, [1], false);

    private sealed class BatchSource(IReadOnlyList<SyncRemoteApplyBatch> batches) : ISyncRemoteBatchSource
    {
        public List<long> Cursors { get; } = [];

        public Task<SyncRemoteApplyBatch> ReadAsync(Guid vaultId, long cursor,
            CancellationToken cancellationToken = default)
        {
            Cursors.Add(cursor);
            return Task.FromResult(batches[Cursors.Count - 1]);
        }
    }

    private sealed class SyncRepository : IVaultRepository
    {
        public List<SyncOutboxItem> Pending { get; init; } = [];
        public Task<IReadOnlyList<SyncOutboxItem>> ReadSyncOutboxAsync(SyncOutboxState state = SyncOutboxState.Pending,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SyncOutboxItem>>(
                Pending.Where(item => item.State == state).Select(item => item with { Envelope = item.Envelope?.ToArray() }).ToArray());
        public SyncCursor Cursor { get; private set; } = new(0);
        public List<SyncRemoteApplyBatch> Applied { get; } = [];

        public Task<SyncCursor> ReadSyncCursorAsync(CancellationToken cancellationToken = default) => Task.FromResult(Cursor);

        public Task ApplyRemoteSyncBatchAsync(SyncRemoteApplyBatch batch, CancellationToken cancellationToken = default)
        {
            Applied.Add(batch);
            Cursor = new SyncCursor(batch.Cursor);
            return Task.CompletedTask;
        }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class OpenSession : IVaultSession
    {
        public Guid SessionId => Guid.Empty;
        public bool IsUnlocked => true;
        public CancellationToken CancellationToken => default;
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
        public async Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => await operation(cancellationToken);
        public Task LockAsync() => Task.CompletedTask;
        public void Revoke() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
