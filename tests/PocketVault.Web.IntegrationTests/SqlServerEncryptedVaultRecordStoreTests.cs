// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerEncryptedVaultRecordStoreTests : IAsyncLifetime
{
    private const long Quota = 1_000_000;
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _guest = Guid.NewGuid();
    private readonly Guid _vault = Guid.NewGuid();
    private SqlServerEncryptedVaultRecordStore _store = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var db = Context();
        db.QuotaAccounts.AddRange(
            new QuotaAccountRow { AccountId = _owner, DisplayName = "Synthetic owner", Status = 1 },
            new QuotaAccountRow { AccountId = _guest, DisplayName = "Synthetic guest", Status = 1 });
        db.Vaults.Add(new VaultRootRow { VaultId = _vault });
        db.QuotaLocks.Add(new AccountQuotaLockRow { AccountId = _owner });
        db.QuotaMemberships.AddRange(
            new QuotaMembershipRow { AccountId = _owner, VaultId = _vault, Role = 1 },
            new QuotaMembershipRow { AccountId = _guest, VaultId = _vault, Role = 2 });
        await db.SaveChangesAsync();
        _store = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Create_update_and_delete_keep_revisions_and_a_contiguous_change_feed()
    {
        var id = Guid.NewGuid();
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await CreateAsync(id, 1, Bytes(10)));
        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict, await CreateAsync(id, 1, Bytes(10)));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 10);
        var created = await _store.GetAsync(_vault, EncryptedVaultRecordType.VaultEntry, id, default);
        Assert.NotNull(created);
        Assert.Equal(1, created.Revision);
        Assert.Equal(Bytes(10), created.Envelope);

        Assert.Equal(EncryptedVaultRecordMutationResult.Applied,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, id, 1, 2, Bytes(12, 7), Quota, default));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 12);
        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, id, 1, 3, Bytes(12), Quota, default));
        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, 2, Bytes(12), Quota, default));

        Assert.False(await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, id, 1, 9, default));
        Assert.True(await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, id, 2, 3, default));
        Assert.False(await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, id, 3, 4, default));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
        Assert.Null(await _store.GetAsync(_vault, EncryptedVaultRecordType.VaultEntry, id, default));
        Assert.True(await _store.CursorExistsAsync(_vault, EncryptedVaultRecordType.VaultEntry, id, default));
        Assert.False(await _store.CursorExistsAsync(_vault, EncryptedVaultRecordType.VaultNote, id, default));

        var (version, changes) = await _store.ReadChangesAsync(_vault, 0, 500, default);
        Assert.Equal(3, version);
        // Compactação em linha (R4-A1): do histórico do registo só resta o tombstone final.
        var only = Assert.Single(changes);
        Assert.Equal(3, only.StoreVersion);
        Assert.Equal(3, only.Revision);
        Assert.True(only.IsDeleted);
        Assert.Null(only.Envelope);
    }

    [Fact]
    public async Task Feed_keeps_one_row_per_record_and_a_stale_cursor_still_gets_the_final_version()
    {
        var kept = Guid.NewGuid();
        var other = Guid.NewGuid();
        await CreateAsync(kept, 1, Bytes(10));
        await CreateAsync(other, 1, Bytes(11));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, kept, 1, 2, Bytes(12, 7), Quota, default));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, kept, 2, 3, Bytes(13, 8), Quota, default));

        var (version, changes) = await _store.ReadChangesAsync(_vault, 0, 500, default);
        Assert.Equal(4, version);
        Assert.Equal(2, changes.Count);
        Assert.Equal(Bytes(13, 8), changes.Single(change => change.RecordId == kept).Envelope);
        Assert.Equal(3, changes.Single(change => change.RecordId == kept).Revision);

        // Um cursor intermédio recebe só o que mudou depois dele.
        var (_, later) = await _store.ReadChangesAsync(_vault, 2, 500, default);
        Assert.Equal(kept, Assert.Single(later).RecordId);
    }

    [Fact]
    public async Task Expired_tombstones_are_purged_and_older_cursors_must_resynchronise()
    {
        var gone = Guid.NewGuid();
        var live = Guid.NewGuid();
        await CreateAsync(gone, 1, Bytes(10));
        await CreateAsync(live, 1, Bytes(11));
        Assert.True(await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, gone, 1, 2, default));   // tombstone na versão 3

        // Ainda dentro da janela: nada é removido.
        Assert.Equal(0, await _store.PurgeExpiredTombstonesAsync(DateTimeOffset.UtcNow.AddDays(-1), 100, default));
        Assert.Equal(2, (await _store.ReadChangesAsync(_vault, 0, 500, default)).Changes.Count);

        Assert.Equal(1, await _store.PurgeExpiredTombstonesAsync(DateTimeOffset.UtcNow.AddDays(1), 100, default));
        Assert.Equal(0, await _store.PurgeExpiredTombstonesAsync(DateTimeOffset.UtcNow.AddDays(1), 100, default));

        // Cursor anterior ao horizonte (3): precisa de snapshot. Cursor no horizonte ou depois: continua a funcionar.
        await Assert.ThrowsAsync<VaultChangeHistoryExpiredException>(() => _store.ReadChangesAsync(_vault, 1, 500, default));
        var (_, atHorizon) = await _store.ReadChangesAsync(_vault, 3, 500, default);
        Assert.Empty(atHorizon);
        var (_, fresh) = await _store.ReadChangesAsync(_vault, 0, 500, default);
        Assert.Equal(live, Assert.Single(fresh).RecordId);
    }

    [Fact]
    public async Task Only_the_owner_of_the_vault_can_create_or_update()
    {
        var id = Guid.NewGuid();
        await CreateAsync(id, 1, Bytes(10));

        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict,
            await _store.CreateAsync(_guest, _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, Bytes(5), Quota, default));
        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict,
            await _store.CreateAsync(Guid.NewGuid(), _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, Bytes(5), Quota, default));
        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict,
            await _store.UpdateAsync(_guest, _vault, EncryptedVaultRecordType.VaultEntry, id, 1, 2, Bytes(5), Quota, default));
        Assert.Equal(1, (await _store.ReadChangesAsync(_vault, 0, 500, default)).StoreVersion);
    }

    [Fact]
    public async Task Quota_counts_live_envelopes_and_allows_shrinking_but_refuses_growth()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await CreateAsync(first, 1, Bytes(10), quota: 20));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await CreateAsync(second, 1, Bytes(10), quota: 20));

        Assert.Equal(EncryptedVaultRecordMutationResult.QuotaExceeded, await CreateAsync(Guid.NewGuid(), 1, Bytes(1), quota: 20));
        Assert.Equal(EncryptedVaultRecordMutationResult.QuotaExceeded,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, first, 1, 2, Bytes(11), 20, default));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied,
            await _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, first, 1, 2, Bytes(5), 20, default));
        Assert.True(await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, second, 1, 2, default));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await CreateAsync(Guid.NewGuid(), 1, Bytes(15), quota: 20));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 20);
    }

    [Fact]
    public async Task Quota_counts_records_and_committed_documents_across_all_member_vaults()
    {
        var secondVault = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await using (var db = Context())
        {
            db.Vaults.Add(new VaultRootRow { VaultId = secondVault });
            db.QuotaMemberships.Add(new QuotaMembershipRow { AccountId = _owner, VaultId = secondVault, Role = 1 });
            db.Records.Add(new VaultRecordRow
            {
                VaultId = secondVault, RecordType = EncryptedVaultRecordType.VaultEntry, RecordId = Guid.NewGuid(), Revision = 1,
                Envelope = Bytes(6), IsDeleted = false, UpdatedUtc = now
            });
            db.Contents.Add(new VaultDocumentContentRow
            {
                VaultId = secondVault, ContentId = Guid.NewGuid(), State = 2, TotalChunks = 1,
                TotalPlaintextBytes = 1, CiphertextBytes = 7, Header = Bytes(1), CreatedUtc = now,
                CommittedUtc = now, LastActivityUtc = now
            });
            await db.SaveChangesAsync();
        }

        await CustomerAccountTestData.AddStorageBytesAsync(_fixture, 13);
        Assert.Equal(EncryptedVaultRecordMutationResult.QuotaExceeded,
            await CreateAsync(Guid.NewGuid(), 1, Bytes(1), quota: 13));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 13);
    }

    [Fact]
    public async Task Quota_usage_for_an_account_without_memberships_is_zero()
    {
        await using var db = Context();

        Assert.Equal(0, await SqlServerCloudQuotaAccounting.GetLogicalUsageAsync(db, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Concurrent_creates_of_one_record_apply_once()
    {
        var id = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CreateAsync(id, 1, Bytes(10))));

        Assert.Single(results, result => result == EncryptedVaultRecordMutationResult.Applied);
        Assert.Equal(7, results.Count(result => result == EncryptedVaultRecordMutationResult.Conflict));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 10);
        Assert.Equal(1, (await _store.ReadChangesAsync(_vault, 0, 500, default)).StoreVersion);
    }

    [Fact]
    public async Task Concurrent_creates_cannot_exceed_the_quota_and_leave_a_contiguous_feed()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => CreateAsync(Guid.NewGuid(), 1, Bytes(100), quota: 1000)));

        Assert.Equal(10, results.Count(result => result == EncryptedVaultRecordMutationResult.Applied));
        Assert.Equal(6, results.Count(result => result == EncryptedVaultRecordMutationResult.QuotaExceeded));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 1000);
        var (version, changes) = await _store.ReadChangesAsync(_vault, 0, 500, default);
        Assert.Equal(10, version);
        Assert.Equal(Enumerable.Range(1, 10).Select(index => (long)index).ToArray(), changes.Select(change => change.StoreVersion).ToArray());
    }

    [Fact]
    public async Task Concurrent_updates_and_deletes_with_one_expected_revision_apply_once_each()
    {
        var updated = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        await CreateAsync(updated, 1, Bytes(10));
        await CreateAsync(deleted, 1, Bytes(10));

        var updates = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, updated, 1, 2, Bytes(11), Quota, default)));
        var deletes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, deleted, 1, 2, default)));

        Assert.Single(updates, result => result == EncryptedVaultRecordMutationResult.Applied);
        Assert.Single(deletes, applied => applied);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 11);
        Assert.Equal(4, (await _store.ReadChangesAsync(_vault, 0, 500, default)).StoreVersion);
    }

    [Fact]
    public async Task Listing_pages_cover_every_live_record_once_and_reject_invalid_cursors()
    {
        var ids = new List<Guid>();
        for (var index = 0; index < 5; index++)
        {
            ids.Add(Guid.NewGuid());
            await CreateAsync(ids[^1], 1, Bytes(10));
        }
        var removed = Guid.NewGuid();
        await CreateAsync(removed, 1, Bytes(10));
        await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, removed, 1, 2, default);
        await CreateAsync(Guid.NewGuid(), 1, Bytes(10), EncryptedVaultRecordType.VaultNote);

        var seen = new List<Guid>();
        Guid? after = null;
        for (var pages = 0; pages < 10; pages++)
        {
            var page = await _store.ListPageAsync(_vault, EncryptedVaultRecordType.VaultEntry, after, 2, default);
            Assert.True(page.Records.Count <= 2);
            if (page.Records.Count == 0) { Assert.Null(page.NextAfter); break; }
            seen.AddRange(page.Records.Select(record => record.RecordId));
            after = page.NextAfter;
        }

        Assert.Equal(ids.Order().ToArray(), seen.Order().ToArray());
        Assert.Equal(seen.Count, seen.Distinct().Count());
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ListPageAsync(_vault, EncryptedVaultRecordType.VaultEntry, null, 0, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ListPageAsync(_vault, EncryptedVaultRecordType.VaultEntry, null, 101, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ListPageAsync(_vault, EncryptedVaultRecordType.VaultEntry, Guid.Empty, 10, default));
    }

    [Fact]
    public async Task Listing_pages_respect_the_byte_budget_and_still_cover_every_record()
    {
        var ids = new List<Guid>();
        for (var index = 0; index < 5; index++)
        {
            ids.Add(Guid.NewGuid());
            await CreateAsync(ids[^1], 1, Bytes(10));
        }

        var small = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString, maximumPageBytes: 25);   // cabem 2 registos de 10 bytes
        var seen = new List<Guid>();
        var pageSizes = new List<int>();
        Guid? after = null;
        for (var pages = 0; pages < 20; pages++)
        {
            var page = await small.ListPageAsync(_vault, EncryptedVaultRecordType.VaultEntry, after, 100, default);
            if (page.Records.Count == 0) break;
            pageSizes.Add(page.Records.Count);
            seen.AddRange(page.Records.Select(record => record.RecordId));
            after = page.NextAfter;
        }

        Assert.Equal([2, 2, 1], pageSizes);
        Assert.Equal(ids.Order().ToArray(), seen.Order().ToArray());
        var tiny = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString, maximumPageBytes: 1);   // um registo nunca fica de fora
        Assert.Single((await tiny.ListPageAsync(_vault, EncryptedVaultRecordType.VaultEntry, null, 100, default)).Records);
    }

    [Fact]
    public async Task Change_feed_honours_the_cursor_and_the_limit()
    {
        for (var index = 0; index < 3; index++) await CreateAsync(Guid.NewGuid(), 1, Bytes(10));

        var (version, changes) = await _store.ReadChangesAsync(_vault, 1, 1, default);

        Assert.Equal(2, version);
        Assert.Equal(2, Assert.Single(changes).StoreVersion);
        var empty = await _store.ReadChangesAsync(_vault, 3, 10, default);
        Assert.Equal(3, empty.StoreVersion);
        Assert.Empty(empty.Changes);
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ReadChangesAsync(_vault, -1, 10, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ReadChangesAsync(_vault, 0, 501, default));
    }

    [Fact]
    public async Task Snapshots_freeze_live_records_page_deterministically_and_expire()
    {
        var empty = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.Equal(0, empty.StoreVersion);
        Assert.Empty((await _store.ReadSnapshotAsync(empty.SnapshotId, _vault, 0, 10, default))!.Records);

        var live = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            live.Add(Guid.NewGuid());
            await CreateAsync(live[^1], 1, Bytes(10));
        }
        var removed = Guid.NewGuid();
        await CreateAsync(removed, 1, Bytes(10));
        await _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, removed, 1, 2, default);

        var snapshot = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        await CreateAsync(Guid.NewGuid(), 1, Bytes(10));

        Assert.Equal(5, snapshot.StoreVersion);
        var first = await _store.ReadSnapshotAsync(snapshot.SnapshotId, _vault, 0, 2, default);
        var second = await _store.ReadSnapshotAsync(snapshot.SnapshotId, _vault, 2, 2, default);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(2, first.Records.Count);
        Assert.True(first.HasMore);
        Assert.Single(second.Records);
        Assert.False(second.HasMore);
        Assert.Equal(live.Order().ToArray(), first.Records.Concat(second.Records).Select(record => record.RecordId).Order().ToArray());
        Assert.All(first.Records, record => Assert.False(record.IsDeleted));
        Assert.Null(await _store.ReadSnapshotAsync(snapshot.SnapshotId, Guid.NewGuid(), 0, 2, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddSeconds(-1), default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ReadSnapshotAsync(snapshot.SnapshotId, _vault, 0, 501, default));
    }

    [Fact]
    public async Task Expired_snapshots_are_unreadable_and_removed_by_the_next_creation()
    {
        // Determinístico: a expiração decide-se no relógio do SQL Server (é aí que a loja compara), por isso o teste
        // não espera por tempo real nem depende do relógio do processo de testes: cria com folga e recua a expiração em SQL.
        var shortLived = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        await CreateAsync(Guid.NewGuid(), 1, Bytes(10));
        var withRecords = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        Assert.NotNull(await _store.ReadSnapshotAsync(shortLived.SnapshotId, _vault, 0, 10, default));
        Assert.Single((await _store.ReadSnapshotAsync(withRecords.SnapshotId, _vault, 0, 10, default))!.Records);

        await using var db = Context();
        Assert.Equal(2, await db.Database.ExecuteSqlRawAsync(
            "UPDATE vault_sync_snapshots SET expires_utc = DATEADD(minute, -1, SYSDATETIMEOFFSET()) WHERE vault_id = {0}", _vault));

        Assert.Null(await _store.ReadSnapshotAsync(shortLived.SnapshotId, _vault, 0, 10, default));
        Assert.Null(await _store.ReadSnapshotAsync(withRecords.SnapshotId, _vault, 0, 10, default));
        await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);

        Assert.Equal(1, await db.Snapshots.CountAsync(x => x.VaultId == _vault));
        Assert.Equal(1, await db.SnapshotRecords.CountAsync());
    }

    [Fact]
    public async Task A_held_account_lock_makes_mutations_wait_then_refuse_and_a_missing_account_is_refused()
    {
        await using (var holder = Context())
        await using (var transaction = await holder.Database.BeginTransactionAsync())
        {
            await holder.QuotaLocks.Where(x => x.AccountId == _owner)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.TouchedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow));
            var watch = System.Diagnostics.Stopwatch.StartNew();

            // A busy lock is a transient 503, never a business answer (409/413) that the idempotency gate would then replay for 24 hours.
            await Assert.ThrowsAsync<CloudQuotaLockUnavailableException>(() => CreateAsync(Guid.NewGuid(), 1, Bytes(5)));

            watch.Stop();
            Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(25));
            await transaction.RollbackAsync();
        }

        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await CreateAsync(Guid.NewGuid(), 1, Bytes(5)));
        Assert.Equal(EncryptedVaultRecordMutationResult.Conflict,
            await _store.CreateAsync(Guid.NewGuid(), _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, Bytes(5), Quota, default));
        Assert.Equal(1, (await _store.ReadChangesAsync(_vault, 0, 500, default)).StoreVersion);
    }

    [Fact]
    public async Task A_held_account_lock_does_not_block_readers_of_the_account_row()
    {
        // Sessions, grants and logins read the same accounts row: the quota lock must be an update lock, not an exclusive one.
        await using var holder = Context();
        await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.QuotaLocks.Where(x => x.AccountId == _owner)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.TouchedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow));

        await using var reader = Context();
        reader.Database.SetCommandTimeout(3);
        var status = await reader.QuotaAccounts.Where(x => x.AccountId == _owner).Select(x => x.Status).SingleAsync();

        Assert.Equal(1, status);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task The_lock_row_of_an_account_created_after_the_migration_is_made_on_first_use_even_under_contention()
    {
        var account = Guid.NewGuid();
        var vault = Guid.NewGuid();
        await using (var db = Context())
        {
            db.QuotaAccounts.Add(new QuotaAccountRow { AccountId = account, DisplayName = "Synthetic late account", Status = 1 });
            db.Vaults.Add(new VaultRootRow { VaultId = vault });
            db.QuotaMemberships.Add(new QuotaMembershipRow { AccountId = account, VaultId = vault, Role = 1 });
            await db.SaveChangesAsync();
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => _store.CreateAsync(account, vault,
            EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, Bytes(4), Quota, default)));

        Assert.All(results, result => Assert.Equal(EncryptedVaultRecordMutationResult.Applied, result));
        await using var verify = Context();
        Assert.Equal(1, await verify.QuotaLocks.CountAsync(x => x.AccountId == account));
        Assert.Equal(12, (await _store.ReadChangesAsync(vault, 0, 500, default)).StoreVersion);
    }

    [Fact]
    public async Task A_busy_lock_makes_reservations_unavailable_but_releases_stay_best_effort()
    {
        var reservations = new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
        await using var holder = Context();
        await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.QuotaLocks.Where(x => x.AccountId == _owner)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.TouchedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<CloudQuotaLockUnavailableException>(() =>
            reservations.TryReserveAsync(_owner, _vault, Guid.NewGuid(), 10, Quota, TimeSpan.FromMinutes(5), default));
        await reservations.ReleaseAsync(_owner, _vault, Guid.NewGuid(), default);

        await transaction.RollbackAsync();
        Assert.True(await reservations.TryReserveAsync(_owner, _vault, Guid.NewGuid(), 10, Quota, TimeSpan.FromMinutes(5), default));
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(130, 75)]
    public async Task Snapshots_of_more_than_one_page_cover_every_live_record_across_the_type_boundary(int entries, int notes)
    {
        var expected = new HashSet<(short, Guid)>();
        for (var index = 0; index < entries; index++)
        {
            var id = Guid.NewGuid();
            await CreateAsync(id, 1, Bytes(4));
            expected.Add((1, id));
        }
        for (var index = 0; index < notes; index++)
        {
            var id = Guid.NewGuid();
            await CreateAsync(id, 1, Bytes(4), EncryptedVaultRecordType.VaultNote);
            expected.Add((2, id));
        }

        var snapshot = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        var seen = new List<(short, Guid)>();
        for (var offset = 0; ; offset += 50)
        {
            var page = await _store.ReadSnapshotAsync(snapshot.SnapshotId, _vault, offset, 50, default);
            Assert.NotNull(page);
            seen.AddRange(page.Records.Select(record => ((short)record.RecordType, record.RecordId)));
            if (!page.HasMore) break;
        }

        Assert.Equal(entries + notes, seen.Count);
        Assert.Equal(expected, seen.ToHashSet());
    }

    [Fact]
    public void Snapshot_pages_stop_at_the_byte_budget_but_always_make_progress()
    {
        const long mebibyte = 1024 * 1024;
        var budget = SqlServerEncryptedVaultRecordStore.SnapshotPageMaximumBytes;
        Assert.Equal(16 * mebibyte, budget);
        Assert.Equal(0, SqlServerEncryptedVaultRecordStore.TakeWithinBudget([], budget));
        Assert.Equal(100, SqlServerEncryptedVaultRecordStore.TakeWithinBudget(Enumerable.Repeat(1024L, 100).ToArray(), budget));
        // Envelopes de 1 MiB: 16 cabem exatamente; o 17.º abre a página seguinte.
        Assert.Equal(16, SqlServerEncryptedVaultRecordStore.TakeWithinBudget(Enumerable.Repeat(mebibyte, 100).ToArray(), budget));
        Assert.Equal(15, SqlServerEncryptedVaultRecordStore.TakeWithinBudget(Enumerable.Repeat(mebibyte + 128, 100).ToArray(), budget));
        // Um registo maior do que o teto ainda assim avança sozinho.
        Assert.Equal(1, SqlServerEncryptedVaultRecordStore.TakeWithinBudget([budget + 1, 1, 1], budget));
    }

    [Fact]
    public async Task Snapshots_with_large_envelopes_keep_order_and_contiguity_across_byte_limited_pages()
    {
        // 40 envelopes de ~1 MiB (> 2 páginas de 16 MiB) intercalados com pequenos: nenhum registo perdido ou repetido.
        var expected = new List<(short, Guid)>();
        for (var index = 0; index < 40; index++)
        {
            var id = Guid.NewGuid();
            await CreateAsync(id, 1, Bytes(index % 2 == 0 ? 1024 * 1024 : 16, (byte)(index + 1)), quota: 1_000_000_000);
            expected.Add((1, id));
        }
        var snapshot = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        await using var db = Context();
        var stored = await db.SnapshotRecords.Where(x => x.SnapshotId == snapshot.SnapshotId)
            .Select(x => new { x.RecordType, x.RecordId, Length = x.Envelope!.Length }).ToListAsync();
        Assert.Equal(expected.Count, stored.Count);
        Assert.Equal(expected.Select(x => x.Item2).ToHashSet(), stored.Select(x => x.RecordId).ToHashSet());
        Assert.Equal(20, stored.Count(x => x.Length == 1024 * 1024));
    }

    [Fact]
    public async Task Snapshot_pages_are_cut_by_the_byte_budget_not_by_the_record_count()
    {
        // 24 envelopes de 1 MiB: o limite de 100 registos por página nunca é atingido, só o orçamento de 16 MiB corta.
        for (var index = 0; index < 24; index++)
            await CreateAsync(Guid.NewGuid(), 1, Bytes(1024 * 1024, (byte)(index + 1)), quota: 1_000_000_000);
        var pages = new List<(long Records, long Bytes)>();
        var records = new Queue<long>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "PocketVault.Vault.Snapshot") meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            lock (pages)
            {
                if (instrument.Name == "vault.snapshot.page.records") records.Enqueue(value);
                else if (instrument.Name == "vault.snapshot.page.bytes") pages.Add((records.Dequeue(), value));
            }
        });
        listener.Start();

        var snapshot = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);

        listener.Dispose();
        Assert.True(pages.Count >= 2, $"Expected more than one byte-limited page, observed {pages.Count}.");
        Assert.All(pages, page => Assert.True(page.Bytes <= SqlServerEncryptedVaultRecordStore.SnapshotPageMaximumBytes));
        Assert.All(pages, page => Assert.InRange(page.Records, 1, 16)); // 16 MiB / 1 MiB; o teto de 100 registos não foi o que cortou
        Assert.Equal(24, pages.Sum(page => page.Records));
        await using var db = Context();
        Assert.Equal(24, await db.SnapshotRecords.CountAsync(x => x.SnapshotId == snapshot.SnapshotId));
    }

    [Fact]
    public async Task Writers_racing_a_snapshot_neither_fail_nor_corrupt_it()
    {
        for (var index = 0; index < 60; index++) await CreateAsync(Guid.NewGuid(), 1, Bytes(4));

        var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            for (var index = 0; index < 6; index++) await CreateAsync(Guid.NewGuid(), 1, Bytes(4));
        })).ToArray();
        var snapshot = await _store.CreateSnapshotAsync(_vault, DateTimeOffset.UtcNow.AddMinutes(5), default);
        await Task.WhenAll(writers);

        var page = await _store.ReadSnapshotAsync(snapshot.SnapshotId, _vault, 0, 500, default);
        Assert.NotNull(page);
        Assert.InRange(page.Records.Count, 60, 84);
        Assert.Equal(page.Records.Count, page.Records.Select(record => record.RecordId).Distinct().Count());
        Assert.Equal(84, (await _store.ReadChangesAsync(_vault, 0, 500, default)).StoreVersion);
    }

    [Fact]
    public async Task Invalid_arguments_are_refused_before_touching_the_database()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.GetAsync(Guid.Empty, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.CursorExistsAsync(_vault, (EncryptedVaultRecordType)99, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.CreateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, [], Quota, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.CreateAsync(Guid.Empty, _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, Bytes(3), Quota, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.UpdateAsync(_owner, _vault, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, 2, Bytes(3), 0, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.DeleteAsync(_vault, EncryptedVaultRecordType.VaultEntry, Guid.Empty, 1, 2, default));
    }

    private Task<EncryptedVaultRecordMutationResult> CreateAsync(Guid id, long revision, byte[] envelope,
        EncryptedVaultRecordType type = EncryptedVaultRecordType.VaultEntry, long quota = Quota) =>
        _store.CreateAsync(_owner, _vault, type, id, revision, envelope, quota, default);

    private static byte[] Bytes(int length, byte value = 1) => Enumerable.Repeat(value, length).ToArray();

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
}
