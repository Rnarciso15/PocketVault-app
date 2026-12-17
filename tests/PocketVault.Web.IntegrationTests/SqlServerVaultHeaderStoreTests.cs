// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerVaultHeaderStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public enum ExistingData { Record, Document, State, Change, Snapshot, SnapshotRecord }

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Header_import_is_byte_preserving_and_never_replaces_an_existing_header()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var original = new EncryptedVaultHeader(2, 7, Guid.NewGuid(), 1, 65536, 3, 2,
            [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], Guid.NewGuid(), [21, 22, 23, 24]);

        Assert.Equal(VaultHeaderImportOutcome.Created, await store.ImportAsync(original, CancellationToken.None));
        Assert.Equal(VaultHeaderImportOutcome.AlreadyPresent, await store.ImportAsync(original, CancellationToken.None));
        var different = original with { WrappedVaultKey = [21, 22, 23, 25] };
        Assert.Equal(VaultHeaderImportOutcome.Conflict, await store.ImportAsync(different, CancellationToken.None));
        var stored = await store.GetAsync(original.VaultId, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(original.VaultId, stored.VaultId);
        Assert.Equal(original.SchemaVersion, stored.SchemaVersion);
        Assert.Equal(original.Salt, stored.Salt);
        Assert.Equal(original.WrappedVaultKey, stored.WrappedVaultKey);
    }

    [Fact]
    public async Task Initial_header_creation_is_idempotent_and_rejects_replacement()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var original = NewHeader(Guid.NewGuid());

        Assert.Equal(VaultHeaderImportOutcome.Created, await store.InitializeAsync(original, CancellationToken.None));
        Assert.Equal(VaultHeaderImportOutcome.AlreadyPresent, await store.InitializeAsync(original, CancellationToken.None));
        Assert.Equal(VaultHeaderImportOutcome.Conflict,
            await store.InitializeAsync(original with { WrappedVaultKey = [21, 22, 23, 25] }, CancellationToken.None));

        var stored = await store.GetAsync(original.VaultId, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(original.WrappedVaultKey, stored.WrappedVaultKey);
    }

    [Theory]
    [InlineData(ExistingData.Record)]
    [InlineData(ExistingData.Document)]
    [InlineData(ExistingData.State)]
    [InlineData(ExistingData.Change)]
    [InlineData(ExistingData.Snapshot)]
    [InlineData(ExistingData.SnapshotRecord)]
    public async Task Initial_header_creation_refuses_to_attach_to_a_vault_with_existing_data(ExistingData existing)
    {
        var vaultId = Guid.NewGuid();
        await SeedAsync(vaultId, existing);

        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        Assert.Equal(VaultHeaderImportOutcome.Conflict,
            await store.InitializeAsync(NewHeader(vaultId), CancellationToken.None));
        Assert.Null(await store.GetAsync(vaultId, CancellationToken.None));
    }

    [Fact]
    public async Task Import_may_attach_a_header_to_a_vault_that_already_has_data()
    {
        var vaultId = Guid.NewGuid();
        await SeedAsync(vaultId, ExistingData.Record);

        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        Assert.Equal(VaultHeaderImportOutcome.Created, await store.ImportAsync(NewHeader(vaultId), CancellationToken.None));
        Assert.NotNull(await store.GetAsync(vaultId, CancellationToken.None));
    }

    [Fact]
    public async Task Data_of_another_vault_does_not_block_initialization()
    {
        await SeedAsync(Guid.NewGuid(), ExistingData.Record);
        await SeedAsync(Guid.NewGuid(), ExistingData.SnapshotRecord);

        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        Assert.Equal(VaultHeaderImportOutcome.Created,
            await store.InitializeAsync(NewHeader(Guid.NewGuid()), CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_first_initializations_create_exactly_one_header()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var header = NewHeader(Guid.NewGuid());

        var outcomes = await Task.WhenAll(
            store.InitializeAsync(header, CancellationToken.None),
            store.InitializeAsync(header, CancellationToken.None));

        Assert.Single(outcomes, outcome => outcome == VaultHeaderImportOutcome.Created);
        Assert.Single(outcomes, outcome => outcome == VaultHeaderImportOutcome.AlreadyPresent);
        Assert.NotNull(await store.GetAsync(header.VaultId, CancellationToken.None));
    }

    [Fact]
    public async Task Sixteen_concurrent_initializations_create_one_header_without_failures()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var header = NewHeader(Guid.NewGuid());

        var outcomes = await Task.WhenAll(
            Enumerable.Range(0, 16).Select(_ => store.InitializeAsync(header, CancellationToken.None)));

        Assert.Single(outcomes, outcome => outcome == VaultHeaderImportOutcome.Created);
        Assert.Equal(15, outcomes.Count(outcome => outcome == VaultHeaderImportOutcome.AlreadyPresent));
    }

    [Fact]
    public async Task Concurrent_different_headers_for_one_vault_keep_exactly_the_first()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var vaultId = Guid.NewGuid();
        var headers = Enumerable.Range(0, 8)
            .Select(index => NewHeader(vaultId) with { WrappedVaultKey = [(byte)(index + 1), 2, 3] }).ToArray();

        var outcomes = await Task.WhenAll(headers.Select(header => store.ImportAsync(header, CancellationToken.None)));

        Assert.Single(outcomes, outcome => outcome == VaultHeaderImportOutcome.Created);
        Assert.Equal(7, outcomes.Count(outcome => outcome == VaultHeaderImportOutcome.Conflict));
        var stored = await store.GetAsync(vaultId, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Contains(headers, header => header.WrappedVaultKey.AsSpan().SequenceEqual(stored.WrappedVaultKey));
    }

    [Fact]
    public async Task Creation_time_comes_from_the_server_clock()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var header = NewHeader(Guid.NewGuid());
        await store.InitializeAsync(header, CancellationToken.None);

        await using var db = Context();
        var created = await db.Headers.Where(row => row.VaultId == header.VaultId)
            .Select(row => row.CreatedUtc).SingleAsync();
        Assert.InRange(created, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
    }

    [Fact]
    public async Task Malformed_headers_and_cancelled_requests_leave_nothing_stored()
    {
        var store = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        var good = NewHeader(Guid.NewGuid());

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.InitializeAsync(good with { Salt = [1, 2, 3] }, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetAsync(Guid.Empty, CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.InitializeAsync(good, cancelled.Token));
        Assert.Null(await store.GetAsync(good.VaultId, CancellationToken.None));
    }

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    private async Task SeedAsync(Guid vaultId, ExistingData existing)
    {
        await using var db = Context();
        db.Vaults.Add(new VaultRootRow { VaultId = vaultId });
        var now = DateTimeOffset.UtcNow;
        switch (existing)
        {
            case ExistingData.Record:
                db.Records.Add(new VaultRecordRow
                {
                    VaultId = vaultId, RecordType = EncryptedVaultRecordType.VaultEntry, RecordId = Guid.NewGuid(),
                    Revision = 1, Envelope = [1, 2], UpdatedUtc = now
                });
                break;
            case ExistingData.Document:
                db.Contents.Add(new VaultDocumentContentRow
                {
                    VaultId = vaultId, ContentId = Guid.NewGuid(), State = 1, TotalChunks = 1,
                    TotalPlaintextBytes = 1, CreatedUtc = now, LastActivityUtc = now
                });
                break;
            case ExistingData.State:
                db.States.Add(new VaultStateRow { VaultId = vaultId, StoreVersion = 0 });
                break;
            case ExistingData.Change:
                db.Changes.Add(new VaultChangeRow
                {
                    VaultId = vaultId, StoreVersion = 1, RecordType = 1, RecordId = Guid.NewGuid(),
                    Revision = 1, IsDeleted = true
                });
                break;
            case ExistingData.Snapshot:
                db.Snapshots.Add(new VaultSyncSnapshotRow
                {
                    SnapshotId = Guid.NewGuid(), VaultId = vaultId, StoreVersion = 1, ExpiresUtc = now.AddMinutes(5)
                });
                break;
            case ExistingData.SnapshotRecord:
                var snapshot = Guid.NewGuid();
                db.Snapshots.Add(new VaultSyncSnapshotRow
                {
                    SnapshotId = snapshot, VaultId = vaultId, StoreVersion = 1, ExpiresUtc = now.AddMinutes(5)
                });
                db.SnapshotRecords.Add(new VaultSyncSnapshotRecordRow
                {
                    SnapshotId = snapshot, RecordType = 1, RecordId = Guid.NewGuid(), Revision = 1, Envelope = [1]
                });
                break;
        }
        await db.SaveChangesAsync();
        if (existing == ExistingData.Record) await CustomerAccountTestData.AddStorageBytesAsync(_fixture, 2);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture);
    }

    private static EncryptedVaultHeader NewHeader(Guid vaultId) => new(2, 1, vaultId, 1, 262_144, 3, 4,
        [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], Guid.NewGuid(),
        Enumerable.Range(1, 126).Select(value => (byte)value).ToArray());
}
