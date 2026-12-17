// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerIdempotencyStoreTests : IAsyncLifetime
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

    private SqlServerIdempotencyStore Store() => new(_fixture.ConnectionString);
    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unavailable_storage_is_sanitized_for_every_operation(bool missingDatabase)
    {
        var connection = missingDatabase ? new SqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            InitialCatalog = "PocketVaultMissingSynthetic_" + Guid.NewGuid().ToString("N"),
            ConnectRetryCount = 0, ConnectTimeout = 1
        }.ConnectionString : "";
        var store = new SqlServerIdempotencyStore(connection);
        var key = Guid.NewGuid();
        var hash = SHA256.HashData("synthetic unavailable request"u8);
        Func<Task>[] operations = [
            async () => { await store.BeginAsync(_vaultId, key, hash, CancellationToken.None); },
            () => store.CompleteAsync(_vaultId, key, 201, [71], CancellationToken.None),
            () => store.AbandonAsync(_vaultId, key, CancellationToken.None),
            async () => { await store.PurgeAsync(TimeSpan.FromDays(1), CancellationToken.None); }
        ];
        foreach (var operation in operations)
        {
            var error = await Assert.ThrowsAsync<IdempotencyUnavailableException>(operation);
            Assert.Null(error.InnerException);
            Assert.Equal("Idempotent write storage is unavailable.", error.Message);
        }
    }

    [Fact]
    public async Task Concurrent_reservations_across_instances_have_one_owner()
    {
        var key = Guid.NewGuid();
        var hash = SHA256.HashData("synthetic concurrent request"u8);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store().BeginAsync(_vaultId, key, hash, CancellationToken.None)));
        Assert.Single(results, x => x.State == IdempotencyState.New);
        Assert.Equal(15, results.Count(x => x.State == IdempotencyState.InProgress));
        var otherHash = SHA256.HashData("synthetic different request"u8);
        var mismatches = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Store().BeginAsync(_vaultId, key, otherHash, CancellationToken.None)));
        Assert.All(mismatches, x => Assert.Equal(IdempotencyState.Mismatch, x.State));
    }

    [Fact]
    public async Task Same_key_is_isolated_by_vault_and_replay_buffers_are_independent()
    {
        var otherVault = Guid.NewGuid();
        await using (var db = Context())
        {
            db.Vaults.Add(new VaultRootRow { VaultId = otherVault });
            await db.SaveChangesAsync();
        }
        var key = Guid.NewGuid();
        var hash = SHA256.HashData("synthetic scoped request"u8);
        Assert.Equal(IdempotencyState.New, (await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
        Assert.Equal(IdempotencyState.New, (await Store().BeginAsync(otherVault, key, hash, CancellationToken.None)).State);
        byte[] firstBody = [71, 72];
        await Store().CompleteAsync(_vaultId, key, 201, firstBody, CancellationToken.None);
        Assert.Equal(IdempotencyState.InProgress, (await Store().BeginAsync(otherVault, key, hash, CancellationToken.None)).State);
        await Store().CompleteAsync(otherVault, key, 202, [81, 82], CancellationToken.None);
        var first = await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None);
        Assert.Equal(201, first.Status);
        first.Body![0] = 0;
        Assert.Equal(firstBody, (await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None)).Body);
        Assert.Equal(202, (await Store().BeginAsync(otherVault, key, hash, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task First_completion_wins_atomically_and_cannot_be_abandoned()
    {
        var key = Guid.NewGuid();
        var hash = SHA256.HashData("synthetic completion request"u8);
        await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None);
        await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Store().CompleteAsync(_vaultId, key, 200 + i % 2, [(byte)(i % 2)], CancellationToken.None)));
        var replay = await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None);
        Assert.Equal(IdempotencyState.Replay, replay.State);
        Assert.True(replay.Status is 200 or 201);
        Assert.Equal((byte)(replay.Status!.Value - 200), Assert.Single(replay.Body!));
        await Store().CompleteAsync(_vaultId, key, 500, [9], CancellationToken.None);
        await Store().AbandonAsync(_vaultId, key, CancellationToken.None);
        Assert.Equal(replay.Status, (await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Abandon_releases_only_pending_requests_and_purge_respects_age()
    {
        var key = Guid.NewGuid();
        var hash = SHA256.HashData("synthetic abandoned request"u8);
        await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None);
        await Store().AbandonAsync(_vaultId, key, CancellationToken.None);
        Assert.Equal(IdempotencyState.New, (await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
        var future = Guid.NewGuid();
        await Store().BeginAsync(_vaultId, future, hash, CancellationToken.None);
        await using (var db = Context())
        {
            await db.Idempotency.Where(x => x.VaultId == _vaultId && x.Key == key)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedUtc, DateTimeOffset.UnixEpoch));
            var later = DateTimeOffset.UtcNow.AddDays(1);
            await db.Idempotency.Where(x => x.VaultId == _vaultId && x.Key == future)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedUtc, later));
        }
        Assert.Equal(1, await Store().PurgeAsync(TimeSpan.FromDays(1), CancellationToken.None));
        Assert.Equal(IdempotencyState.New, (await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
        Assert.Equal(IdempotencyState.InProgress, (await Store().BeginAsync(_vaultId, future, hash, CancellationToken.None)).State);
    }

    [Fact]
    public async Task Purge_in_batches_removes_only_old_keys_oldest_first_and_the_retention_service_drains_them()
    {
        var hash = SHA256.HashData("synthetic batched purge"u8);
        var old = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var fresh = Guid.NewGuid();
        foreach (var key in old.Append(fresh)) await Store().BeginAsync(_vaultId, key, hash, CancellationToken.None);
        await using (var db = Context())
        {
            var step = 0;
            foreach (var key in old)
            {
                var created = DateTimeOffset.UtcNow.AddDays(-30).AddMinutes(step++);
                await db.Idempotency.Where(x => x.VaultId == _vaultId && x.Key == key)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedUtc, created));
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => Store().PurgeAsync(TimeSpan.FromDays(1), CancellationToken.None, 0).GetAwaiter().GetResult());
        Assert.Equal(2, await Store().PurgeAsync(TimeSpan.FromDays(1), CancellationToken.None, 2));
        await using (var db = Context())
        {
            // Os dois mais antigos saíram primeiro.
            Assert.False(await db.Idempotency.AnyAsync(x => x.Key == old[0] || x.Key == old[1]));
            Assert.True(await db.Idempotency.AnyAsync(x => x.Key == old[2]));
        }
        var configuration = Microsoft.Extensions.Configuration.MemoryConfigurationBuilderExtensions.AddInMemoryCollection(new Microsoft.Extensions.Configuration.ConfigurationBuilder(),
            new Dictionary<string, string?> { [PocketVault.Web.Infrastructure.Vault.IdempotencyRetentionService.RetentionHoursKey] = "1" }).Build();
        var service = new PocketVault.Web.Infrastructure.Vault.IdempotencyRetentionService(Store(), configuration,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PocketVault.Web.Infrastructure.Vault.IdempotencyRetentionService>.Instance);
        // O mínimo é 24 h (1 h pedida é elevada); as chaves de 30 dias saem e a recente fica.
        Assert.Equal(3, await service.RunOnceAsync(CancellationToken.None));
        Assert.Equal(IdempotencyState.InProgress, (await Store().BeginAsync(_vaultId, fresh, hash, CancellationToken.None)).State);
    }

    [Fact]
    public async Task Creation_timestamp_comes_from_the_database_clock()
    {
        await using var db = Context();
        var before = await db.Vaults.Where(x => x.VaultId == _vaultId).Select(_ => DateTimeOffset.UtcNow).SingleAsync();
        var key = Guid.NewGuid();
        await Store().BeginAsync(_vaultId, key, SHA256.HashData("synthetic clock request"u8), CancellationToken.None);
        var created = await db.Idempotency.Where(x => x.VaultId == _vaultId && x.Key == key).Select(x => x.CreatedUtc).SingleAsync();
        var after = await db.Vaults.Where(x => x.VaultId == _vaultId).Select(_ => DateTimeOffset.UtcNow).SingleAsync();
        Assert.InRange(created.ToUniversalTime(), before, after);
    }

    [Fact]
    public async Task Invalid_arguments_and_cancelled_writes_do_not_change_the_reservation()
    {
        var store = Store();
        var key = Guid.NewGuid();
        var hash = SHA256.HashData("synthetic validation request"u8);
        await Assert.ThrowsAsync<ArgumentException>(() => store.BeginAsync(Guid.Empty, key, hash, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.BeginAsync(_vaultId, Guid.Empty, hash, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.BeginAsync(_vaultId, key, new byte[31], CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.BeginAsync(_vaultId, key, hash, cancelled.Token));
        Assert.Equal(IdempotencyState.New, (await store.BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.CompleteAsync(_vaultId, key, 600, null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.CompleteAsync(_vaultId, key, 200, new byte[4097], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.PurgeAsync(TimeSpan.FromSeconds(-1), CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.CompleteAsync(_vaultId, key, 201, null, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.AbandonAsync(_vaultId, key, cancelled.Token));
        Assert.Equal(IdempotencyState.InProgress, (await store.BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
    }

    [Fact]
    public async Task Request_hash_controls_new_in_progress_mismatch_and_replay_states()
    {
        var store = new SqlServerIdempotencyStore(_fixture.ConnectionString);
        var key = Guid.NewGuid();
        byte[] hash = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32];

        Assert.Equal(IdempotencyState.New, (await store.BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
        Assert.Equal(IdempotencyState.InProgress, (await store.BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
        Assert.Equal(IdempotencyState.Mismatch, (await store.BeginAsync(_vaultId, key, SHA256.HashData(hash), CancellationToken.None)).State);
        byte[] response = [71, 72, 73];
        await store.CompleteAsync(_vaultId, key, 201, response, CancellationToken.None);
        var replay = await store.BeginAsync(_vaultId, key, hash, CancellationToken.None);
        Assert.Equal(IdempotencyState.Replay, replay.State);
        Assert.Equal(201, replay.Status);
        Assert.Equal(response, replay.Body);

        await store.AbandonAsync(_vaultId, key, CancellationToken.None);
        Assert.Equal(IdempotencyState.Replay, (await store.BeginAsync(_vaultId, key, hash, CancellationToken.None)).State);
    }
}
