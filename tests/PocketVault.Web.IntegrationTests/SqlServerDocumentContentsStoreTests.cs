// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerDocumentContentsStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _vaultId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var db = Context();
        db.Vaults.Add(new VaultRootRow { VaultId = _vaultId });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private SqlServerDocumentContentsStore Store() => new(_fixture.ConnectionString);

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    [Fact]
    public async Task Upload_begin_commit_and_abort_are_idempotent_and_keep_ciphertext_metadata_bounded()
    {
        var store = Store();
        var id = Guid.NewGuid();
        Assert.Equal(DocumentContentBeginOutcome.Created, await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None));
        Assert.Equal(DocumentContentBeginOutcome.AlreadyPresent, await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None));
        Assert.Equal(DocumentContentBeginOutcome.Conflict, await store.BeginAsync(_vaultId, id, 1, 5, CancellationToken.None));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);

        byte[] header = [1, 2, 3];
        var ciphertextLength = DocumentContentLimits.ExpectedCiphertextBytes(4, 1);
        Assert.Equal(DocumentContentCommitOutcome.Committed, await store.CommitAsync(_vaultId, id, header, ciphertextLength, CancellationToken.None));
        Assert.Equal(DocumentContentCommitOutcome.AlreadyCommitted, await store.CommitAsync(_vaultId, id, header, ciphertextLength, CancellationToken.None));
        Assert.Equal(DocumentContentCommitOutcome.Conflict, await store.CommitAsync(_vaultId, id, [1, 2, 4], ciphertextLength, CancellationToken.None));
        Assert.Equal(DocumentContentState.Committed, (await store.GetAsync(_vaultId, id, CancellationToken.None))?.State);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, ciphertextLength);

        var abortedId = Guid.NewGuid();
        Assert.Equal(DocumentContentBeginOutcome.Created, await store.BeginAsync(_vaultId, abortedId, 1, 4, CancellationToken.None));
        Assert.Equal(DocumentContentAbortOutcome.Aborted, await store.AbortAsync(_vaultId, abortedId, CancellationToken.None));
        Assert.Equal(DocumentContentAbortOutcome.AlreadyAborted, await store.AbortAsync(_vaultId, abortedId, CancellationToken.None));
        var stale = await store.ListStaleUploadsAsync(DateTimeOffset.UtcNow.AddMinutes(1), DateTimeOffset.UtcNow.AddMinutes(1), CancellationToken.None);
        Assert.Contains(stale, row => row.ContentId == abortedId);
        await store.MarkCleanupAttemptedAsync(_vaultId, abortedId, DateTimeOffset.UtcNow, CancellationToken.None);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, ciphertextLength);
    }

    [Fact]
    public async Task A_counter_update_failure_rolls_back_the_content_commit()
    {
        var store = Store();
        var id = Guid.NewGuid();
        await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None);
        await using (var db = Context())
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER dbo.trg_test_fail_storage_commit ON dbo.cloud_storage_usage AFTER UPDATE AS BEGIN THROW 51000, 'synthetic counter failure', 1; END;");

        await Assert.ThrowsAnyAsync<Exception>(() => store.CommitAsync(_vaultId, id, [1],
            DocumentContentLimits.ExpectedCiphertextBytes(4, 1), CancellationToken.None));

        Assert.Equal(DocumentContentState.Uploading, (await store.GetAsync(_vaultId, id, CancellationToken.None))?.State);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
    }

    [Fact]
    public async Task Rows_expose_every_stored_field_and_unknown_rows_are_absent()
    {
        var store = Store();
        var id = Guid.NewGuid();
        Assert.Null(await store.GetAsync(_vaultId, Guid.NewGuid(), CancellationToken.None));

        await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None);
        var uploading = await store.GetAsync(_vaultId, id, CancellationToken.None);
        Assert.NotNull(uploading);
        Assert.Equal((_vaultId, id, DocumentContentState.Uploading, 1, 4L),
            (uploading.VaultId, uploading.ContentId, uploading.State, uploading.TotalChunks, uploading.TotalContentBytes));
        Assert.Null(uploading.Header);
        Assert.Null(uploading.CiphertextBytes);
        Assert.Null(uploading.CommittedUtc);
        Assert.InRange(uploading.CreatedUtc, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.InRange(uploading.LastActivityUtc, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));

        var length = DocumentContentLimits.ExpectedCiphertextBytes(4, 1);
        await store.CommitAsync(_vaultId, id, [9, 8, 7], length, CancellationToken.None);
        var committed = await store.GetAsync(_vaultId, id, CancellationToken.None);
        Assert.NotNull(committed);
        Assert.Equal(new byte[] { 9, 8, 7 }, committed.Header);
        Assert.Equal(length, committed.CiphertextBytes);
        Assert.NotNull(committed.CommittedUtc);
        Assert.InRange(committed.CommittedUtc.Value, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
    }

    [Fact]
    public async Task Invalid_arguments_are_refused_before_touching_the_database()
    {
        var store = Store();
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<ArgumentException>(() => store.BeginAsync(Guid.Empty, id, 1, 4, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.BeginAsync(_vaultId, id, 0, 4, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.BeginAsync(_vaultId, id, 1, 0, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.CommitAsync(_vaultId, id, [], 100, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.CommitAsync(_vaultId, id, [1], 0, CancellationToken.None));
        Assert.Null(await store.GetAsync(_vaultId, id, CancellationToken.None));
    }

    [Fact]
    public async Task Sixteen_concurrent_begins_create_one_row_and_resume_the_rest()
    {
        var store = Store();
        var id = Guid.NewGuid();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None)));

        Assert.Single(outcomes, outcome => outcome == DocumentContentBeginOutcome.Created);
        Assert.Equal(15, outcomes.Count(outcome => outcome == DocumentContentBeginOutcome.AlreadyPresent));
    }

    [Fact]
    public async Task Concurrent_commits_apply_once_and_only_the_same_header_is_idempotent()
    {
        var store = Store();
        var length = DocumentContentLimits.ExpectedCiphertextBytes(4, 1);
        var same = Guid.NewGuid();
        var different = Guid.NewGuid();
        await store.BeginAsync(_vaultId, same, 1, 4, CancellationToken.None);
        await store.BeginAsync(_vaultId, different, 1, 4, CancellationToken.None);

        var sameOutcomes = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => store.CommitAsync(_vaultId, same, [1, 2, 3], length, CancellationToken.None)));
        var differentOutcomes = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(index => store.CommitAsync(_vaultId, different, [(byte)(index + 1), 2], length, CancellationToken.None)));

        Assert.Single(sameOutcomes, outcome => outcome == DocumentContentCommitOutcome.Committed);
        Assert.Equal(11, sameOutcomes.Count(outcome => outcome == DocumentContentCommitOutcome.AlreadyCommitted));
        Assert.Single(differentOutcomes, outcome => outcome == DocumentContentCommitOutcome.Committed);
        Assert.Equal(7, differentOutcomes.Count(outcome => outcome == DocumentContentCommitOutcome.Conflict));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 2 * length);
    }

    [Fact]
    public async Task Commit_with_the_wrong_ciphertext_size_or_a_missing_row_conflicts_and_changes_nothing()
    {
        var store = Store();
        var id = Guid.NewGuid();
        await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None);

        Assert.Equal(DocumentContentCommitOutcome.Conflict,
            await store.CommitAsync(_vaultId, id, [1], DocumentContentLimits.ExpectedCiphertextBytes(4, 1) + 1, CancellationToken.None));
        Assert.Equal(DocumentContentCommitOutcome.Conflict,
            await store.CommitAsync(_vaultId, Guid.NewGuid(), [1], DocumentContentLimits.ExpectedCiphertextBytes(4, 1), CancellationToken.None));
        Assert.Equal(DocumentContentState.Uploading, (await store.GetAsync(_vaultId, id, CancellationToken.None))?.State);
    }

    [Fact]
    public async Task Aborted_and_committed_uploads_cannot_change_state_again()
    {
        var store = Store();
        var length = DocumentContentLimits.ExpectedCiphertextBytes(4, 1);
        var aborted = Guid.NewGuid();
        var committed = Guid.NewGuid();
        await store.BeginAsync(_vaultId, aborted, 1, 4, CancellationToken.None);
        await store.BeginAsync(_vaultId, committed, 1, 4, CancellationToken.None);
        await store.AbortAsync(_vaultId, aborted, CancellationToken.None);
        await store.CommitAsync(_vaultId, committed, [1], length, CancellationToken.None);

        Assert.Equal(DocumentContentCommitOutcome.Conflict, await store.CommitAsync(_vaultId, aborted, [1], length, CancellationToken.None));
        Assert.Equal(DocumentContentAbortOutcome.Conflict, await store.AbortAsync(_vaultId, committed, CancellationToken.None));
        Assert.Equal(DocumentContentAbortOutcome.Conflict, await store.AbortAsync(_vaultId, Guid.NewGuid(), CancellationToken.None));
        Assert.Equal(DocumentContentBeginOutcome.Conflict, await store.BeginAsync(_vaultId, aborted, 1, 4, CancellationToken.None));
        Assert.Equal(DocumentContentBeginOutcome.Conflict, await store.BeginAsync(_vaultId, committed, 1, 4, CancellationToken.None));
    }

    [Fact]
    public async Task Touch_moves_activity_only_for_uploads_in_progress()
    {
        var store = Store();
        var id = Guid.NewGuid();
        var done = Guid.NewGuid();
        await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None);
        await store.BeginAsync(_vaultId, done, 1, 4, CancellationToken.None);
        await store.CommitAsync(_vaultId, done, [1], DocumentContentLimits.ExpectedCiphertextBytes(4, 1), CancellationToken.None);
        var before = (await store.GetAsync(_vaultId, id, CancellationToken.None))!.LastActivityUtc;

        await Task.Delay(50);
        await store.TouchAsync(_vaultId, id, CancellationToken.None);

        Assert.True((await store.GetAsync(_vaultId, id, CancellationToken.None))!.LastActivityUtc > before);
        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => store.TouchAsync(_vaultId, done, CancellationToken.None));
        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => store.TouchAsync(_vaultId, Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Stale_listing_selects_expired_uploads_and_retryable_aborts_in_cleanup_order()
    {
        var now = DateTimeOffset.UtcNow;
        var oldUpload = Guid.NewGuid();
        var freshUpload = Guid.NewGuid();
        var abortedNever = Guid.NewGuid();
        var abortedLongAgo = Guid.NewGuid();
        var abortedRecently = Guid.NewGuid();
        var committedOld = Guid.NewGuid();
        await using (var db = Context())
        {
            db.Contents.AddRange(
                Row(oldUpload, 1, now.AddHours(-3), null),
                Row(freshUpload, 1, now.AddMinutes(-1), null),
                Row(abortedNever, 3, now.AddHours(-2), null),
                Row(abortedLongAgo, 3, now.AddHours(-5), now.AddHours(-4)),
                Row(abortedRecently, 3, now.AddHours(-5), now.AddMinutes(-2)),
                Row(committedOld, 2, now.AddHours(-9), null));
            await db.SaveChangesAsync();
        }

        await CustomerAccountTestData.AddStorageBytesAsync(_fixture, DocumentContentLimits.ExpectedCiphertextBytes(4, 1));
        var stale = await Store().ListStaleUploadsAsync(now.AddHours(-1), now.AddHours(-1), CancellationToken.None);

        // COALESCE(tentativa de limpeza, última atividade): -4h (abortada), -3h (upload), -2h (abortada sem tentativa).
        Assert.Equal([abortedLongAgo, oldUpload, abortedNever], stale.Select(row => row.ContentId).ToArray());
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture);
    }

    [Fact]
    public async Task Stale_listing_is_limited_to_one_hundred_rows()
    {
        var now = DateTimeOffset.UtcNow;
        await using (var db = Context())
        {
            for (var index = 0; index < 105; index++)
                db.Contents.Add(Row(Guid.NewGuid(), 1, now.AddHours(-2).AddSeconds(index), null));
            await db.SaveChangesAsync();
        }

        Assert.Equal(100, (await Store().ListStaleUploadsAsync(now.AddHours(-1), now, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task Cleanup_attempt_marks_only_aborted_rows()
    {
        var store = Store();
        var aborted = Guid.NewGuid();
        var uploading = Guid.NewGuid();
        await store.BeginAsync(_vaultId, aborted, 1, 4, CancellationToken.None);
        await store.BeginAsync(_vaultId, uploading, 1, 4, CancellationToken.None);
        await store.AbortAsync(_vaultId, aborted, CancellationToken.None);
        var attempted = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

        await store.MarkCleanupAttemptedAsync(_vaultId, aborted, attempted, CancellationToken.None);
        await store.MarkCleanupAttemptedAsync(_vaultId, uploading, attempted, CancellationToken.None);

        await using var db = Context();
        Assert.Equal(attempted, await db.Contents.Where(x => x.ContentId == aborted).Select(x => x.CleanupAttemptedUtc).SingleAsync());
        Assert.Null(await db.Contents.Where(x => x.ContentId == uploading).Select(x => x.CleanupAttemptedUtc).SingleAsync());
    }

    [Fact]
    public async Task Orphan_removal_runs_only_when_the_row_is_missing_and_reports_the_callback_result()
    {
        var store = Store();
        var present = Guid.NewGuid();
        await store.BeginAsync(_vaultId, present, 1, 4, CancellationToken.None);
        var calls = 0;

        Assert.False(await store.DeleteIfMissingAsync(_vaultId, present, _ => { calls++; return Task.FromResult(true); }, CancellationToken.None));
        Assert.Equal(0, calls);
        Assert.True(await store.DeleteIfMissingAsync(_vaultId, Guid.NewGuid(), _ => { calls++; return Task.FromResult(true); }, CancellationToken.None));
        Assert.False(await store.DeleteIfMissingAsync(_vaultId, Guid.NewGuid(), _ => { calls++; return Task.FromResult(false); }, CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Orphan_removal_holds_the_missing_key_until_the_callback_finishes()
    {
        var store = Store();
        var id = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var removal = store.DeleteIfMissingAsync(_vaultId, id, async _ =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        }, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var begin = store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None);
        await Task.Delay(750);
        Assert.False(begin.IsCompleted);

        release.SetResult();
        Assert.True(await removal);
        Assert.Equal(DocumentContentBeginOutcome.Created, await begin);
    }

    [Fact]
    public async Task A_failing_orphan_removal_releases_the_key_and_propagates_the_failure()
    {
        var store = Store();
        var id = Guid.NewGuid();

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.DeleteIfMissingAsync(_vaultId, id,
            _ => throw new InvalidOperationException("synthetic"), CancellationToken.None));

        Assert.Equal(DocumentContentBeginOutcome.Created, await store.BeginAsync(_vaultId, id, 1, 4, CancellationToken.None));
    }

    [Fact]
    public async Task Beginning_an_upload_for_a_missing_vault_fails_without_creating_a_row()
    {
        var store = Store();
        var missingVault = Guid.NewGuid();
        var id = Guid.NewGuid();

        await Assert.ThrowsAnyAsync<Exception>(() => store.BeginAsync(missingVault, id, 1, 4, CancellationToken.None));

        Assert.Null(await store.GetAsync(missingVault, id, CancellationToken.None));
    }

    private VaultDocumentContentRow Row(Guid id, short state, DateTimeOffset lastActivity, DateTimeOffset? cleanupAttempted) => new()
    {
        VaultId = _vaultId, ContentId = id, State = state, TotalChunks = 1, TotalPlaintextBytes = 4,
        CiphertextBytes = state == 2 ? DocumentContentLimits.ExpectedCiphertextBytes(4, 1) : null,
        Header = state == 2 ? [1] : null, CreatedUtc = lastActivity, CommittedUtc = state == 2 ? lastActivity : null,
        CleanupAttemptedUtc = cleanupAttempted, LastActivityUtc = lastActivity
    };
}
