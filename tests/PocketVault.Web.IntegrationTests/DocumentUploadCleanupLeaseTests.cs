// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Todo o passo irreversível da limpeza confirma a lease no servidor antes de apagar. Com a lease perdida
/// nenhum bloco em disco é removido e o candidato conta como falha para a ronda seguinte.
/// </summary>
public sealed class DocumentUploadCleanupLeaseTests
{
    private static readonly Guid Vault = Guid.NewGuid();
    private static readonly Guid Content = Guid.NewGuid();
    private static readonly DateTimeOffset Old = DateTimeOffset.UtcNow.AddDays(-3);

    [Theory]
    [InlineData(Scenario.AbortedTombstone)]
    [InlineData(Scenario.CommittedOrphan)]
    [InlineData(Scenario.ExpiredReservationWithoutRow)]
    public async Task A_lost_lease_stops_every_irreversible_cleanup_step(Scenario scenario)
    {
        var blocks = new Blocks();
        var quota = new Quota(scenario == Scenario.ExpiredReservationWithoutRow);
        var contents = new Contents(scenario);
        var service = new DocumentUploadCleanupService(contents, blocks, quota, new Coordinator());

        var result = await service.CleanAsync(DateTimeOffset.UtcNow.AddHours(-1));

        Assert.Equal(1, result.Candidates);
        Assert.Equal(1, result.FileSystemFailures);
        Assert.Equal(0, blocks.Deletions);
        Assert.Equal(0, quota.ExpiredCleanups);
    }

    public enum Scenario { AbortedTombstone, CommittedOrphan, ExpiredReservationWithoutRow }

    private sealed class Coordinator : IDocumentUploadCoordinator
    {
        public Task<IDocumentUploadLease> AcquireAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            Task.FromResult<IDocumentUploadLease>(new LostLease());
    }

    private sealed class LostLease : IDocumentUploadLease
    {
        public CancellationToken LeaseLost => new(true);
        public Task EnsureHeldAsync(CancellationToken cancellationToken) => throw new DocumentUploadLeaseLostException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Blocks : IVaultDocumentContentStore
    {
        public int Deletions { get; private set; }
        public Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null) => throw new NotSupportedException();
        public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) { Deletions++; return Task.CompletedTask; }
        public Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken)
        {
            Deletions++;
            return Task.FromResult(true);
        }
    }

    private sealed class Quota(bool listExpired) : ICloudQuotaReservationStore
    {
        public int ExpiredCleanups { get; private set; }
        public Task<bool> TryReserveAsync(Guid accountId, Guid vaultId, Guid reservationId, long bytes, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RenewAsync(Guid accountId, Guid vaultId, Guid reservationId, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ReleaseAsync(Guid accountId, Guid vaultId, Guid reservationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ReleaseUploadAsync(Guid vaultId, Guid reservationId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> CleanupExpiredUploadAsync(Guid accountId, Guid vaultId, Guid reservationId, Func<CancellationToken, Task<bool>> cleanupIfMissing, CancellationToken cancellationToken)
        {
            ExpiredCleanups++;
            return Task.FromResult(true);
        }
        public Task<(bool HasActiveReservation, T? Result)> ExecuteWithActiveUploadReservationAsync<T>(Guid accountId, Guid vaultId, Guid reservationId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) where T : struct => throw new NotSupportedException();
        public Task<IReadOnlyList<ExpiredCloudUploadReservation>> ListExpiredUploadsAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExpiredCloudUploadReservation>>(listExpired ? [new(Guid.NewGuid(), Vault, Content)] : []);
    }

    private sealed class Contents(Scenario scenario) : IDocumentContentsStore
    {
        public Task<IReadOnlyList<DocumentContentRow>> ListStaleUploadsAsync(DateTimeOffset olderThan, DateTimeOffset retryBefore, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentContentRow>>(scenario == Scenario.ExpiredReservationWithoutRow ? [] : [Row()]);
        public Task<DocumentContentRow?> GetAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            Task.FromResult<DocumentContentRow?>(scenario == Scenario.ExpiredReservationWithoutRow ? null : Row());
        public Task<DocumentContentBeginOutcome> BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DocumentContentCommitOutcome> CommitAsync(Guid vaultId, Guid contentId, byte[] header, long ciphertextBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DocumentContentAbortOutcome> AbortAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task TouchAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task MarkCleanupAttemptedAsync(Guid vaultId, Guid contentId, DateTimeOffset attemptedUtc, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> DeleteIfMissingAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> delete, CancellationToken cancellationToken) => throw new NotSupportedException();

        private DocumentContentRow Row() => scenario == Scenario.AbortedTombstone
            ? new(Vault, Content, DocumentContentState.Aborted, 1, 1, null, null, Old, null, Old)
            : new(Vault, Content, DocumentContentState.Committed, 1, 1, 1, [1], Old, Old, Old, null, true);
    }
}
