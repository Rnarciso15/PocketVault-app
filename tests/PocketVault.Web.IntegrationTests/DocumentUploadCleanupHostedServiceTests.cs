// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Hosting;

namespace PocketVault.Web.IntegrationTests;

public sealed class DocumentUploadCleanupHostedServiceTests
{
    [Fact]
    public async Task A_discovery_failure_is_logged_without_terminating_the_hosted_service()
    {
        var contents = new FailingContentRows();
        var cleanup = new DocumentUploadCleanupService(contents, new UnusedBlocks(), new EmptyQuota(), new ImmediateCoordinator());
        var logger = new SignallingLogger();
        var service = new DocumentUploadCleanupHostedService(cleanup, new ConfigurationBuilder().Build(), logger);

        await service.StartAsync(CancellationToken.None);
        await logger.WarningLogged.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, contents.DiscoveryCalls);
        Assert.NotNull(service.ExecuteTask);
        Assert.False(service.ExecuteTask!.IsFaulted);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StopAsync(timeout.Token);
    }

    private sealed class FailingContentRows : IDocumentContentsStore
    {
        private int _calls;
        public int DiscoveryCalls => Volatile.Read(ref _calls);
        public Task<IReadOnlyList<DocumentContentRow>> ListStaleUploadsAsync(DateTimeOffset olderThan, DateTimeOffset retryBefore, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            throw new InvalidOperationException("synthetic discovery failure");
        }
        public Task<DocumentContentRow?> GetAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DocumentContentBeginOutcome> BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DocumentContentCommitOutcome> CommitAsync(Guid vaultId, Guid contentId, byte[] header, long ciphertextBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DocumentContentAbortOutcome> AbortAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task TouchAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task MarkCleanupAttemptedAsync(Guid vaultId, Guid contentId, DateTimeOffset attemptedUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteIfMissingAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> delete, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class EmptyQuota : ICloudQuotaReservationStore
    {
        public Task<bool> TryReserveAsync(Guid accountId, Guid vaultId, Guid reservationId, long bytes, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RenewAsync(Guid accountId, Guid vaultId, Guid reservationId, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ReleaseAsync(Guid accountId, Guid vaultId, Guid reservationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ReleaseUploadAsync(Guid vaultId, Guid reservationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> CleanupExpiredUploadAsync(Guid accountId, Guid vaultId, Guid reservationId, Func<CancellationToken, Task<bool>> cleanupIfMissing, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<(bool HasActiveReservation, T? Result)> ExecuteWithActiveUploadReservationAsync<T>(Guid accountId, Guid vaultId, Guid reservationId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) where T : struct => throw new NotSupportedException();
        public Task<IReadOnlyList<ExpiredCloudUploadReservation>> ListExpiredUploadsAsync(DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ExpiredCloudUploadReservation>>([]);
    }

    private sealed class UnusedBlocks : IVaultDocumentContentStore
    {
        public Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null) => throw new NotSupportedException();
        public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ImmediateCoordinator : IDocumentUploadCoordinator
    {
        public Task<IDocumentUploadLease> AcquireAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class SignallingLogger : ILogger<DocumentUploadCleanupHostedService>
    {
        private readonly TaskCompletionSource _warningLogged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task WarningLogged => _warningLogged.Task;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) _warningLogged.TrySetResult();
        }
    }
}
