// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.Vault;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountQuotaTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private SqlServerCloudQuotaReservationStore _store = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _store = new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Reservations_aggregate_active_logical_data_and_isolate_accounts()
    {
        // Synthetic account A uses one 32-byte live record plus one committed document byte.
        // Snapshot copies, change history and the other account's data must not consume this quota.
        Assert.Equal(33, await ReadLogicalUsageAsync(_accounts.AccountA));
        var first = Guid.NewGuid();
        var retry = await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, first, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None);
        var sameRetry = await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, first, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None);
        var changedRetry = await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, first, 18, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None);
        var overLimit = await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(), 1, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None);
        var otherAccount = await _store.TryReserveAsync(_accounts.AccountB, _accounts.VaultB, Guid.NewGuid(), 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None);

        Assert.True(retry);
        Assert.True(sameRetry);
        Assert.False(changedRetry);
        Assert.False(overLimit);
        Assert.True(otherAccount);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 100);

        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, first, CancellationToken.None);
        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, first, CancellationToken.None);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 83);
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, first, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 100);
    }

    [Fact]
    public async Task Concurrent_reservations_cannot_exceed_account_quota()
    {
        const int attempts = 32;
        const long quota = 43; // 33 active logical bytes plus ten available.
        var reservations = Enumerable.Range(0, attempts).Select(_ => Guid.NewGuid()).ToArray();
        var results = await Task.WhenAll(reservations.Select(id =>
            _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, id, 1, quota,
                TimeSpan.FromMinutes(15), CancellationToken.None)));

        Assert.Equal(10, results.Count(result => result));
        Assert.Equal(attempts - 10, results.Count(result => !result));
        foreach (var id in reservations)
            await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, id, CancellationToken.None);
    }

    [Fact]
    public async Task Concurrent_reservations_for_distinct_accounts_cannot_exceed_the_global_storage_limit()
    {
        var baseline = await ReadGlobalUsageAsync();
        await SetGlobalStorageLimitAsync(baseline + 8);

        var reservations = new[]
        {
            (_accounts.AccountA, _accounts.VaultA, Guid.NewGuid()),
            (_accounts.AccountB, _accounts.VaultB, Guid.NewGuid())
        };
        var results = await Task.WhenAll(reservations.Select(item => _store.TryReserveAsync(
            item.Item1, item.Item2, item.Item3, 8, 1_000_000, TimeSpan.FromMinutes(15), CancellationToken.None)));

        Assert.Single(results, accepted => accepted);
        Assert.Equal(baseline + 8, await ReadGlobalUsageAsync());
        foreach (var item in reservations)
            await _store.ReleaseAsync(item.Item1, item.Item2, item.Item3, CancellationToken.None);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, baseline);
    }

    [Fact]
    public async Task Concurrent_record_writes_for_distinct_accounts_cannot_exceed_the_global_storage_limit()
    {
        var baseline = await ReadGlobalUsageAsync();
        await SetGlobalStorageLimitAsync(baseline + 8);
        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);

        var results = await Task.WhenAll(
            records.CreateAsync(_accounts.AccountA, _accounts.VaultA, EncryptedVaultRecordType.VaultEntry,
                Guid.NewGuid(), 1, new byte[8], 1_000_000, CancellationToken.None),
            records.CreateAsync(_accounts.AccountB, _accounts.VaultB, EncryptedVaultRecordType.VaultEntry,
                Guid.NewGuid(), 1, new byte[8], 1_000_000, CancellationToken.None));

        Assert.Single(results, result => result == EncryptedVaultRecordMutationResult.Applied);
        Assert.Single(results, result => result == EncryptedVaultRecordMutationResult.QuotaExceeded);
        Assert.Equal(baseline + 8, await ReadGlobalUsageAsync());
    }

    [Fact]
    public async Task Concurrent_record_growth_for_distinct_accounts_cannot_exceed_global_capacity()
    {
        var baseline = await ReadGlobalUsageAsync();
        await SetGlobalStorageLimitAsync(baseline + 8);
        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new[]
        {
            (_accounts.AccountA, _accounts.VaultA, _accounts.RecordA),
            (_accounts.AccountB, _accounts.VaultB, _accounts.RecordB)
        }.Select(async item =>
        {
            await start.Task;
            return await records.UpdateAsync(item.Item1, item.Item2, EncryptedVaultRecordType.VaultEntry,
                item.Item3, 1, 2, new byte[40], 1_000_000, CancellationToken.None);
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Single(results, result => result == EncryptedVaultRecordMutationResult.Applied);
        Assert.Single(results, result => result == EncryptedVaultRecordMutationResult.QuotaExceeded);
        var a = await records.GetAsync(_accounts.VaultA, EncryptedVaultRecordType.VaultEntry, _accounts.RecordA, CancellationToken.None);
        var b = await records.GetAsync(_accounts.VaultB, EncryptedVaultRecordType.VaultEntry, _accounts.RecordB, CancellationToken.None);
        Assert.Equal(new[] { 32, 40 }, new[] { a!.Envelope!.Length, b!.Envelope!.Length }.Order().ToArray());
        Assert.Equal(new[] { 1L, 2L }, new[] { a.Revision, b.Revision }.Order().ToArray());
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, baseline + 8);
    }

    [Fact]
    public async Task Concurrent_reservations_for_distinct_accounts_do_not_deadlock_on_empty_ledger_ranges()
    {
        const int attemptsPerWave = 5;
        const int waves = 20;
        for (var wave = 0; wave < waves; wave++)
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reservations = Enumerable.Range(0, attemptsPerWave)
                .Select(index => (AccountId: index % 2 == 0 ? _accounts.AccountA : _accounts.AccountB,
                    VaultId: index % 2 == 0 ? _accounts.VaultA : _accounts.VaultB,
                    ReservationId: Guid.NewGuid()))
                .ToArray();
            var attempts = reservations.Select(async reservation =>
            {
                await start.Task;
                var accepted = await _store.TryReserveAsync(reservation.AccountId, reservation.VaultId,
                    reservation.ReservationId, 1, 10_000, TimeSpan.FromMinutes(15), CancellationToken.None);
                return (reservation, accepted);
            }).ToArray();

            start.TrySetResult();
            var results = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.All(results, result => Assert.True(result.accepted));
            foreach (var result in results)
                await _store.ReleaseAsync(result.reservation.AccountId, result.reservation.VaultId,
                    result.reservation.ReservationId, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Concurrent_reservations_for_twenty_distinct_accounts_complete_without_lock_timeouts()
    {
        const int accountCount = 20;
        const int waves = 3;
        const long bytes = 1_024;
        var accounts = await CustomerAccountTestData.SeedQuotaAccountsAsync(_fixture, accountCount);
        var baseline = await ReadGlobalUsageAsync();
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);

        for (var wave = 0; wave < waves; wave++)
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reservations = accounts.Select(account => (account.AccountId, account.VaultId, ReservationId: Guid.NewGuid())).ToArray();
            var attempts = reservations.Select(async reservation =>
            {
                await start.Task;
                var accepted = await _store.TryReserveAsync(reservation.AccountId, reservation.VaultId, reservation.ReservationId,
                    bytes, 1_000_000, TimeSpan.FromMinutes(15), CancellationToken.None);
                if (!accepted) return (reservation, Complete: false);
                var begin = await _store.ExecuteWithActiveUploadReservationAsync(reservation.AccountId, reservation.VaultId,
                    reservation.ReservationId,
                    ct => contents.BeginAsync(reservation.VaultId, reservation.ReservationId, 1, 64, ct), CancellationToken.None);
                return (reservation, Complete: begin.HasActiveReservation && begin.Result == DocumentContentBeginOutcome.Created);
            }).ToArray();

            start.TrySetResult();
            var results = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(45));
            Assert.All(results, result => Assert.True(result.Complete));
            await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, baseline + accountCount * bytes);

            foreach (var result in results)
            {
                Assert.Equal(DocumentContentAbortOutcome.Aborted,
                    await contents.AbortAsync(result.reservation.VaultId, result.reservation.ReservationId, CancellationToken.None));
                await _store.ReleaseAsync(result.reservation.AccountId, result.reservation.VaultId,
                    result.reservation.ReservationId, CancellationToken.None);
            }
            await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, baseline);
        }
    }

    [Fact]
    public async Task Account_cannot_accumulate_more_than_ten_incomplete_upload_reservations()
    {
        var ids = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray();
        var results = await Task.WhenAll(ids.Select(id => _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA,
            id, 1, 10_000, TimeSpan.FromMinutes(15), CancellationToken.None)));

        Assert.Equal(10, results.Count(result => result));
        Assert.Equal(1, results.Count(result => !result));
        foreach (var id in ids) await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, id, CancellationToken.None);
    }

    [Fact]
    public async Task Cleanup_uses_recent_activity_then_removes_a_genuinely_abandoned_upload_and_releases_its_reservation()
    {
        var contentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultTest_Cleanup_" + Guid.NewGuid().ToString("N"));
        var blocks = new DiskDocumentContentStore(root);
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        var coordinator = new SqlServerDocumentUploadCoordinator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        try
        {
            Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, contentId, 95, 1_000,
                CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));
            Assert.Equal(DocumentContentBeginOutcome.Created, await contents.BeginAsync(_accounts.VaultA, contentId, 1, 1, CancellationToken.None));
            await blocks.BeginAsync(_accounts.VaultA, contentId, CancellationToken.None);
            await blocks.WriteChunkAsync(_accounts.VaultA, contentId, 0, new byte[95], CancellationToken.None);
            await SetUploadTimesAsync(contentId, now.AddDays(-2), now);

            var cleanup = new DocumentUploadCleanupService(contents, blocks, _store, coordinator);
            var freshResult = await cleanup.CleanAsync(now.AddHours(-1));
            Assert.Equal(0, freshResult.BlockDirectoriesRemoved);
            Assert.True(Directory.Exists(Path.Combine(root, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));
            Assert.Equal(1, await CountReservationsAsync(_accounts.AccountA));

            await SetUploadTimesAsync(contentId, now.AddDays(-2), now.AddDays(-2));
            var staleResult = await cleanup.CleanAsync(now.AddHours(-1));
            Assert.Equal(1, staleResult.Aborted);
            Assert.Equal(1, staleResult.BlockDirectoriesRemoved);
            Assert.False(Directory.Exists(Path.Combine(root, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));
            Assert.Equal(0, await CountReservationsAsync(_accounts.AccountA));
            Assert.Equal(DocumentContentState.Aborted, (await contents.GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
            await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 66);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Cleanup_retires_only_stale_managed_committed_content_without_a_document_record()
    {
        var contentId = Guid.NewGuid();
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultTest_CommittedOrphan_" + Guid.NewGuid().ToString("N"));
        var blocks = new DiskDocumentContentStore(root);
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        var coordinator = new SqlServerDocumentUploadCoordinator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        try
        {
            Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, contentId, 95, 1_000,
                CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));
            Assert.Equal(DocumentContentBeginOutcome.Created, await contents.BeginAsync(_accounts.VaultA, contentId, 1, 1, CancellationToken.None));
            await blocks.BeginAsync(_accounts.VaultA, contentId, CancellationToken.None);
            await blocks.WriteChunkAsync(_accounts.VaultA, contentId, 0, new byte[95], CancellationToken.None);
            Assert.Equal(DocumentContentCommitOutcome.Committed,
                await contents.CommitAsync(_accounts.VaultA, contentId, [1], 95, CancellationToken.None));

            var cleanup = new DocumentUploadCleanupService(contents, blocks, _store, coordinator);
            var fresh = await cleanup.CleanAsync(DateTimeOffset.UtcNow.AddHours(-1));
            Assert.Equal(0, fresh.BlockDirectoriesRemoved);
            Assert.True(Directory.Exists(Path.Combine(root, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));

            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE document_contents SET created_utc=DATEADD(day,-2,SYSDATETIMEOFFSET()) WHERE vault_id=@vault AND content_id=@content;";
                command.Parameters.AddWithValue("@vault", _accounts.VaultA);
                command.Parameters.AddWithValue("@content", contentId);
                Assert.Equal(1, await command.ExecuteNonQueryAsync());
            }

            var removed = await cleanup.CleanAsync(DateTimeOffset.UtcNow.AddHours(-1));
            Assert.Equal(1, removed.BlockDirectoriesRemoved);
            Assert.False(Directory.Exists(Path.Combine(root, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));
            Assert.Equal(DocumentContentState.Aborted, (await contents.GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
            Assert.Equal(0, await CountReservationsAsync(_accounts.AccountA));
            Assert.Equal(33, await ReadLogicalUsageAsync(_accounts.AccountA));
            await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 66);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Cleanup_keeps_the_expired_reservation_unusable_while_the_orphan_folder_is_being_removed()
    {
        var contentId = Guid.NewGuid();
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultTest_CleanupLeaseLoss_" + Guid.NewGuid().ToString("N"));
        var quotas = new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
        var disk = new DiskDocumentContentStore(root);
        var blocks = new BlockingDeleteDocumentContentStore(disk);
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        try
        {
            Assert.True(await quotas.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, contentId, 95, 1_000,
                CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));
            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE cloud_quota_reservations SET created_utc=DATEADD(day,-2,SYSDATETIMEOFFSET()),expires_utc=DATEADD(day,-1,SYSDATETIMEOFFSET()) WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;";
                command.Parameters.AddWithValue("@account", _accounts.AccountA);
                command.Parameters.AddWithValue("@vault", _accounts.VaultA);
                command.Parameters.AddWithValue("@reservation", contentId);
                Assert.Equal(1, await command.ExecuteNonQueryAsync());
            }

            var cleanup = new DocumentUploadCleanupService(contents, blocks, quotas, new ImmediateUploadCoordinator());
            var runningCleanup = cleanup.CleanAsync(DateTimeOffset.UtcNow.AddDays(-2));
            await blocks.DeletePaused.WaitAsync(TimeSpan.FromSeconds(10));

            // A limpeza de ficheiros corre fora da transação de quota: não bloqueia ninguém, mas a reserva expirada
            // continua a existir e por isso não pode ser reutilizada (nem criada metadata) até a pasta órfã sair.
            Assert.False(await quotas.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, contentId, 95, 1_000,
                CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));

            blocks.ReleaseDelete();
            await runningCleanup.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(await quotas.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, contentId, 95, 1_000,
                CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));
            Assert.Equal(DocumentContentBeginOutcome.Created, await contents.BeginAsync(_accounts.VaultA, contentId, 1, 1, CancellationToken.None));
            await disk.BeginAsync(_accounts.VaultA, contentId, CancellationToken.None);
            await disk.WriteChunkAsync(_accounts.VaultA, contentId, 0, new byte[95], CancellationToken.None);
            Assert.Equal(DocumentContentCommitOutcome.Committed,
                await contents.CommitAsync(_accounts.VaultA, contentId, [1], 95, CancellationToken.None));

            Assert.Equal(DocumentContentState.Committed, (await contents.GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
            Assert.Single(await disk.ListChunksAsync(_accounts.VaultA, contentId, CancellationToken.None));
            Assert.Equal(0, await CountReservationsAsync(_accounts.AccountA));
            await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 161);
        }
        finally
        {
            blocks.ReleaseDelete();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class ImmediateUploadCoordinator : IDocumentUploadCoordinator
    {
        public Task<IDocumentUploadLease> AcquireAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            Task.FromResult<IDocumentUploadLease>(new NoopLease());
        private sealed class NoopLease : IDocumentUploadLease
        {
            public CancellationToken LeaseLost => CancellationToken.None;
            public Task EnsureHeldAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class BlockingDeleteDocumentContentStore(IVaultDocumentContentStore inner) : IVaultDocumentContentStore
    {
        private readonly TaskCompletionSource _deletePaused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseDelete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task DeletePaused => _deletePaused.Task;
        public void ReleaseDelete() => _releaseDelete.TrySetResult();
        private async Task PauseDeleteAsync(CancellationToken cancellationToken)
        {
            _deletePaused.TrySetResult();
            await _releaseDelete.Task.WaitAsync(cancellationToken);
        }
        public Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => inner.BeginAsync(vaultId, contentId, cancellationToken);
        public Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null) => inner.WriteChunkAsync(vaultId, contentId, index, chunk, cancellationToken, isUploadActive);
        public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken) => inner.OpenChunkAsync(vaultId, contentId, index, cancellationToken);
        public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => inner.ListChunksAsync(vaultId, contentId, cancellationToken);
        public Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken) => inner.VerifyCompleteAsync(vaultId, contentId, totalChunks, totalPlaintextBytes, cancellationToken);
        public async Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
        {
            await PauseDeleteAsync(cancellationToken);
            await inner.DeleteAsync(vaultId, contentId, cancellationToken);
        }
        public async Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken)
        {
            await PauseDeleteAsync(cancellationToken);
            return await inner.DeleteIfAsync(vaultId, contentId, transition, cancellationToken);
        }
    }

    private async Task SetUploadTimesAsync(Guid contentId, DateTimeOffset created, DateTimeOffset activity)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE document_contents SET created_utc=@created,last_activity_utc=@activity WHERE vault_id=@vault AND content_id=@content;";
        command.Parameters.AddWithValue("@created", created);
        command.Parameters.AddWithValue("@activity", activity);
        command.Parameters.AddWithValue("@vault", _accounts.VaultA);
        command.Parameters.AddWithValue("@content", contentId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Expired_reservation_cannot_be_reused_or_renewed_until_cleanup_releases_it()
    {
        var reservation = Guid.NewGuid();
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE cloud_quota_reservations SET created_utc=DATEADD(day,-2,SYSDATETIMEOFFSET()),expires_utc=DATEADD(day,-1,SYSDATETIMEOFFSET()) WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;";
            command.Parameters.AddWithValue("@account", _accounts.AccountA);
            command.Parameters.AddWithValue("@vault", _accounts.VaultA);
            command.Parameters.AddWithValue("@reservation", reservation);
            await command.ExecuteNonQueryAsync();
        }

        Assert.False(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        Assert.False(await _store.RenewAsync(_accounts.AccountA, _accounts.VaultA, reservation, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        Assert.Equal(1, await CountReservationsAsync(_accounts.AccountA));
        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, reservation, CancellationToken.None);
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, reservation, CancellationToken.None);
        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, reservation, CancellationToken.None);
        Assert.Equal(0, await CountReservationsAsync(_accounts.AccountA));
    }

    [Fact]
    public async Task Expired_upload_cleanup_runs_its_file_work_outside_the_quota_transaction_and_is_repeatable()
    {
        var reservation = Guid.NewGuid();
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        await ExpireReservationAsync(reservation);

        // 1.ª tentativa: o trabalho de ficheiros falha ou não conclui; a reserva fica para a próxima ronda.
        Assert.False(await _store.CleanupExpiredUploadAsync(_accounts.AccountA, _accounts.VaultA, reservation,
            _ => Task.FromResult(false), CancellationToken.None));
        await Assert.ThrowsAsync<IOException>(() => _store.CleanupExpiredUploadAsync(_accounts.AccountA, _accounts.VaultA, reservation,
            _ => throw new IOException("Synthetic file failure"), CancellationToken.None));
        Assert.Equal(1, await CountReservationsAsync(_accounts.AccountA));

        // 2.ª tentativa: durante o trabalho de ficheiros nenhum lock da conta nem da reserva pode estar retido.
        var heldDuringFileWork = false;
        var calls = 0;
        Assert.True(await _store.CleanupExpiredUploadAsync(_accounts.AccountA, _accounts.VaultA, reservation, async _ =>
        {
            calls++;
            heldDuringFileWork = await LocksAreHeldAsync(reservation);
            return true;
        }, CancellationToken.None));
        Assert.False(heldDuringFileWork, "File work must not run while holding the account lock or the reservation row.");
        Assert.Equal(1, calls);
        Assert.Equal(0, await CountReservationsAsync(_accounts.AccountA));

        // Idempotente: sem reserva expirada não há trabalho de ficheiros nem erro.
        Assert.False(await _store.CleanupExpiredUploadAsync(_accounts.AccountA, _accounts.VaultA, reservation,
            _ => throw new InvalidOperationException("No expired reservation: file work must not run."), CancellationToken.None));
    }

    private async Task ExpireReservationAsync(Guid reservation)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE cloud_quota_reservations SET created_utc=DATEADD(day,-2,SYSDATETIMEOFFSET()),expires_utc=DATEADD(day,-1,SYSDATETIMEOFFSET()) WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;";
        command.Parameters.AddWithValue("@account", _accounts.AccountA);
        command.Parameters.AddWithValue("@vault", _accounts.VaultA);
        command.Parameters.AddWithValue("@reservation", reservation);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    // Tenta escrever na linha de lock da conta e na reserva noutra ligação, com timeout curto: 1222 = alguém as retém.
    private async Task<bool> LocksAreHeldAsync(Guid reservation)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SET LOCK_TIMEOUT 750; UPDATE account_quota_locks SET touched_utc=SYSDATETIMEOFFSET() WHERE account_id=@account; "
            + "UPDATE cloud_quota_reservations SET reserved_bytes=reserved_bytes WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;";
        command.Parameters.AddWithValue("@account", _accounts.AccountA);
        command.Parameters.AddWithValue("@vault", _accounts.VaultA);
        command.Parameters.AddWithValue("@reservation", reservation);
        try
        {
            // Controlo positivo: «false» só vale se os dois UPDATE tocaram mesmo numa linha cada (conta e reserva); com 0 linhas
            // a sonda nunca poderia detetar um lock retido e o teste passaria em vão.
            var rows = await command.ExecuteNonQueryAsync();
            Assert.True(rows == 2, $"The lock probe must hit the account lock row and the reservation row (rows affected: {rows}).");
            return false;
        }
        catch (SqlException error) when (error.Number == 1222) { return true; }
    }

    [Theory]
    [InlineData("UPDATE account_quota_locks SET touched_utc=SYSDATETIMEOFFSET() WHERE account_id=@account;")]
    [InlineData("UPDATE cloud_quota_reservations SET reserved_bytes=reserved_bytes WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;")]
    public async Task The_lock_probe_reports_a_deliberately_held_lock_and_clears_when_it_is_released(string holdStatement)
    {
        var reservation = Guid.NewGuid();
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        Assert.False(await LocksAreHeldAsync(reservation));

        await using (var holder = await SqlServerTestConnection.OpenAsync(_fixture))
        {
            await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync();
            await using var hold = holder.CreateCommand();
            hold.Transaction = transaction;
            hold.CommandText = holdStatement;
            hold.Parameters.AddWithValue("@account", _accounts.AccountA);
            hold.Parameters.AddWithValue("@vault", _accounts.VaultA);
            hold.Parameters.AddWithValue("@reservation", reservation);
            Assert.Equal(1, await hold.ExecuteNonQueryAsync());

            Assert.True(await LocksAreHeldAsync(reservation));
            await transaction.RollbackAsync();
        }

        Assert.False(await LocksAreHeldAsync(reservation));
        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, reservation, CancellationToken.None);
    }

    [Fact]
    public async Task Begin_callback_requires_a_live_reservation_locked_through_metadata_creation()
    {
        var reservation = Guid.NewGuid();
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 95, 1_000,
            CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE cloud_quota_reservations SET created_utc=DATEADD(day,-2,SYSDATETIMEOFFSET()),expires_utc=DATEADD(day,-1,SYSDATETIMEOFFSET()) WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;";
            command.Parameters.AddWithValue("@account", _accounts.AccountA);
            command.Parameters.AddWithValue("@vault", _accounts.VaultA);
            command.Parameters.AddWithValue("@reservation", reservation);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        var invoked = false;
        var expired = await _store.ExecuteWithActiveUploadReservationAsync(_accounts.AccountA, _accounts.VaultA,
            reservation, _ => { invoked = true; return Task.FromResult(DocumentContentBeginOutcome.Created); }, CancellationToken.None);
        Assert.False(expired.HasActiveReservation);
        Assert.False(invoked);

        await _store.ReleaseUploadAsync(_accounts.VaultA, reservation, CancellationToken.None);
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 95, 1_000,
            CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None));
        var active = await _store.ExecuteWithActiveUploadReservationAsync(_accounts.AccountA, _accounts.VaultA,
            reservation, _ => Task.FromResult(DocumentContentBeginOutcome.Created), CancellationToken.None);
        Assert.True(active.HasActiveReservation);
        Assert.Equal(DocumentContentBeginOutcome.Created, active.Result);
        await _store.ReleaseUploadAsync(_accounts.VaultA, reservation, CancellationToken.None);
    }

    [Fact]
    public async Task Existing_reservation_is_rechecked_when_the_current_quota_is_lower()
    {
        var reservation = Guid.NewGuid();
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));

        var stillFits = await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None);
        var loweredLimit = await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, reservation, 17, 49,
            TimeSpan.FromMinutes(15), CancellationToken.None);

        Assert.True(stillFits);
        Assert.False(loweredLimit);
        await _store.ReleaseAsync(_accounts.AccountA, _accounts.VaultA, reservation, CancellationToken.None);
    }

    [Fact]
    public async Task Quota_aggregates_all_owned_vaults_of_one_account()
    {
        var secondVault = Guid.NewGuid();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1); INSERT INTO encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@vault,1,@record,1,@envelope,0,SYSDATETIMEOFFSET()); UPDATE cloud_storage_usage SET used_bytes=used_bytes+DATALENGTH(@envelope) WHERE singleton=1;";
            command.Parameters.AddWithValue("@vault", secondVault);
            command.Parameters.AddWithValue("@account", _accounts.AccountA);
            command.Parameters.AddWithValue("@record", Guid.NewGuid());
            command.Parameters.AddWithValue("@envelope", new byte[20]);
            await command.ExecuteNonQueryAsync();
        }

        Assert.False(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(), 1, 53,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        Assert.True(await _store.TryReserveAsync(_accounts.AccountB, _accounts.VaultB, Guid.NewGuid(), 16, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
    }

    [Fact]
    public async Task Deleting_a_record_releases_its_logical_usage()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE encrypted_vault_records SET is_deleted=1,envelope=NULL WHERE vault_id=@vault AND record_id=@record;";
            command.Parameters.AddWithValue("@vault", _accounts.VaultA);
            command.Parameters.AddWithValue("@record", _accounts.RecordA);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        await CustomerAccountTestData.AddStorageBytesAsync(_fixture, -32);
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(), 49, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 83);
    }

    [Fact]
    public async Task Active_document_upload_reservation_can_be_renewed_and_released_by_cleanup()
    {
        var contentId = Guid.NewGuid();
        Assert.True(await _store.TryReserveAsync(_accounts.AccountA, _accounts.VaultA, contentId, 17, 50,
            TimeSpan.FromMinutes(15), CancellationToken.None));
        Assert.True(await _store.RenewAsync(_accounts.AccountA, _accounts.VaultA, contentId, 50,
            TimeSpan.FromHours(24), CancellationToken.None));

        await _store.ReleaseUploadAsync(_accounts.VaultA, contentId, CancellationToken.None);
        await _store.ReleaseUploadAsync(_accounts.VaultA, contentId, CancellationToken.None);

        Assert.Equal(0, await CountReservationsAsync(_accounts.AccountA));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture);
    }

    private async Task<int> CountReservationsAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM cloud_quota_reservations WHERE account_id=@account;";
        command.Parameters.AddWithValue("@account", accountId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<long> ReadLogicalUsageAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(r.envelope))) FROM encrypted_vault_records r INNER JOIN vault_memberships m ON m.vault_id=r.vault_id AND m.account_id=@account WHERE r.is_deleted=0 AND r.envelope IS NOT NULL),0)+COALESCE((SELECT SUM(d.ciphertext_bytes) FROM document_contents d INNER JOIN vault_memberships m ON m.vault_id=d.vault_id AND m.account_id=@account WHERE d.state=2 AND d.ciphertext_bytes IS NOT NULL),0)+COALESCE((SELECT SUM(q.reserved_bytes) FROM cloud_quota_reservations q WHERE q.account_id=@account AND q.expires_utc>SYSDATETIMEOFFSET()),0);";
        command.Parameters.AddWithValue("@account", accountId);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task<long> ReadGlobalUsageAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(envelope))) FROM encrypted_vault_records WHERE is_deleted=0 AND envelope IS NOT NULL),0)+COALESCE((SELECT SUM(ciphertext_bytes) FROM document_contents WHERE state=2 AND ciphertext_bytes IS NOT NULL),0)+COALESCE((SELECT SUM(reserved_bytes) FROM cloud_quota_reservations),0);";
        var bytes = Convert.ToInt64(await command.ExecuteScalarAsync());
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, bytes);
        return bytes;
    }

    private async Task SetGlobalStorageLimitAsync(long bytes)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE beta_access_settings SET max_storage_bytes=@bytes WHERE singleton=1;";
        command.Parameters.Add("@bytes", System.Data.SqlDbType.BigInt).Value = bytes;
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }
}
