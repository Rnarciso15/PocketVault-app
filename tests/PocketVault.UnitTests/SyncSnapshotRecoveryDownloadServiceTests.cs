// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

public sealed class SyncSnapshotRecoveryDownloadServiceTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Snapshot = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");

    [Fact]
    public async Task ItCollectsEverySnapshotPageBeforeTheSubsequentHistory()
    {
        var snapshots = new SnapshotSource(
            new SyncSnapshot(Snapshot, 4, DateTimeOffset.UtcNow.AddMinutes(1)),
            [new SyncSnapshotPage(4, Snapshot, [Mutation("11111111-1111-1111-1111-111111111111")], true),
             new SyncSnapshotPage(4, Snapshot, [Mutation("22222222-2222-2222-2222-222222222222")], false)]);
        var changes = new BatchSource(
            [new SyncRemoteApplyBatch(5, [Mutation("33333333-3333-3333-3333-333333333333")]),
             new SyncRemoteApplyBatch(5, [])]);
        var service = new SyncSnapshotRecoveryDownloadService(snapshots, changes);

        var result = await service.DownloadAsync(new OpenSession(), Vault);

        Assert.Equal(4, result.SnapshotStoreVersion);
        Assert.Equal(2, result.SnapshotMutations.Count);
        Assert.Single(result.SubsequentBatches);
        Assert.Equal([0, 1], snapshots.Offsets);
        Assert.Equal([4, 5], changes.Cursors);
    }

    [Fact]
    public async Task ARepeatedRecordInTwoSnapshotPagesFailsBeforeAReplacementCanStart()
    {
        var mutation = Mutation("11111111-1111-1111-1111-111111111111");
        var service = new SyncSnapshotRecoveryDownloadService(new SnapshotSource(
            new SyncSnapshot(Snapshot, 4, DateTimeOffset.UtcNow.AddMinutes(1)),
            [new SyncSnapshotPage(4, Snapshot, [mutation], true), new SyncSnapshotPage(4, Snapshot, [mutation], false)]),
            new BatchSource([]));

        await Assert.ThrowsAsync<SyncRecoveryDataException>(() => service.DownloadAsync(new OpenSession(), Vault));
    }

    private static SyncRemoteMutation Mutation(string id) => new(VaultRecordType.Note, Guid.Parse(id), 9, [1], false);

    private sealed class SnapshotSource(SyncSnapshot snapshot, IReadOnlyList<SyncSnapshotPage> pages) : ISyncSnapshotSource
    {
        public List<int> Offsets { get; } = [];
        public Task<SyncSnapshot> CreateAsync(Guid vaultId, CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
        public Task<SyncSnapshotPage> ReadPageAsync(Guid vaultId, SyncSnapshot requested, int offset, CancellationToken cancellationToken = default)
        {
            Offsets.Add(offset);
            return Task.FromResult(pages[Offsets.Count - 1]);
        }
    }

    private sealed class BatchSource(IReadOnlyList<SyncRemoteApplyBatch> batches) : ISyncRemoteBatchSource
    {
        public List<long> Cursors { get; } = [];
        public Task<SyncRemoteApplyBatch> ReadAsync(Guid vaultId, long cursor, CancellationToken cancellationToken = default)
        {
            Cursors.Add(cursor);
            return Task.FromResult(batches[Cursors.Count - 1]);
        }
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
