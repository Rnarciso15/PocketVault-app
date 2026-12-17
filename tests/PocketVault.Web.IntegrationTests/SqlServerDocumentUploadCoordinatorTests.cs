// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Leases dos uploads em tabela (ADR-0076): cada coordenador representa uma instância do Server.</summary>
public sealed class SqlServerDocumentUploadCoordinatorTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private SqlServerDocumentUploadCoordinator Instance(TimeSpan? duration = null, TimeSpan? acquireTimeout = null, TimeSpan? renewInterval = null) =>
        new(new SqlServerConnectionProvider(_fixture.ConnectionString), duration ?? TimeSpan.FromSeconds(30),
            acquireTimeout ?? TimeSpan.FromSeconds(10), renewInterval);

    [Fact]
    public async Task Separate_backend_coordinators_serialize_the_same_upload()
    {
        var firstBackend = Instance();
        var secondBackend = Instance();
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();

        await using var firstLease = await firstBackend.AcquireAsync(vaultId, contentId, CancellationToken.None);
        var secondAcquire = secondBackend.AcquireAsync(vaultId, contentId, CancellationToken.None);
        await Task.Delay(300);
        Assert.False(secondAcquire.IsCompleted);

        await firstLease.DisposeAsync();
        await using var secondLease = await secondAcquire.WaitAsync(TimeSpan.FromSeconds(5));
        await secondLease.EnsureHeldAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Different_uploads_do_not_wait_for_each_other()
    {
        var vaultId = Guid.NewGuid();
        await using var first = await Instance().AcquireAsync(vaultId, Guid.NewGuid(), CancellationToken.None);
        await using var second = await Instance(acquireTimeout: TimeSpan.Zero).AcquireAsync(vaultId, Guid.NewGuid(), CancellationToken.None);
        await second.EnsureHeldAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Concurrent_instances_get_exactly_one_holder_at_a_time()
    {
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        var inside = 0;
        var maximum = 0;
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var lease = await Instance(acquireTimeout: TimeSpan.FromSeconds(30)).AcquireAsync(vaultId, contentId, CancellationToken.None);
            var now = Interlocked.Increment(ref inside);
            InterlockedMax(ref maximum, now);
            await Task.Delay(40);
            Interlocked.Decrement(ref inside);
        });
        await Task.WhenAll(tasks);
        Assert.Equal(1, maximum);
        Assert.Equal(0, await CountRowsAsync(vaultId, contentId));
    }

    [Fact]
    public async Task Busy_upload_fails_cleanly_after_the_acquire_timeout()
    {
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        await using var holder = await Instance().AcquireAsync(vaultId, contentId, CancellationToken.None);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Instance(acquireTimeout: TimeSpan.FromMilliseconds(300)).AcquireAsync(vaultId, contentId, CancellationToken.None));
        Assert.Equal("The document upload is busy; retry the operation.", error.Message);
        await holder.EnsureHeldAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Cancelled_waiter_stops_without_touching_the_holder()
    {
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        await using var holder = await Instance().AcquireAsync(vaultId, contentId, CancellationToken.None);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Instance().AcquireAsync(vaultId, contentId, cancellation.Token));
        await holder.EnsureHeldAsync(CancellationToken.None);
        Assert.False(holder.LeaseLost.IsCancellationRequested);
    }

    [Fact]
    public async Task Expired_lease_is_taken_over_and_the_old_holder_loses_its_guarantee()
    {
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        var stale = await Instance(renewInterval: Timeout.InfiniteTimeSpan).AcquireAsync(vaultId, contentId, CancellationToken.None);

        // Expiração recuada no servidor (determinístico, sem espera em tempo real).
        await ExecuteAsync(vaultId, contentId, "UPDATE dbo.document_upload_leases SET acquired_utc=DATEADD(minute,-10,SYSUTCDATETIME()), renewed_utc=DATEADD(minute,-10,SYSUTCDATETIME()), expires_utc=DATEADD(minute,-9,SYSUTCDATETIME()) WHERE vault_id=@vault AND content_id=@content;");

        await using var current = await Instance(acquireTimeout: TimeSpan.FromSeconds(2)).AcquireAsync(vaultId, contentId, CancellationToken.None);
        await Assert.ThrowsAsync<DocumentUploadLeaseLostException>(() => stale.EnsureHeldAsync(CancellationToken.None));
        Assert.True(stale.LeaseLost.IsCancellationRequested);

        // A libertação da lease antiga não apaga a lease nova (CAS por lease_id).
        await stale.DisposeAsync();
        Assert.Equal(1, await CountRowsAsync(vaultId, contentId));
        await current.EnsureHeldAsync(CancellationToken.None);
        await current.DisposeAsync();
        Assert.Equal(0, await CountRowsAsync(vaultId, contentId));
    }

    [Fact]
    public async Task Lease_without_renewal_expires_on_the_server_and_signals_the_loss_locally()
    {
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        await using var lease = await Instance(duration: TimeSpan.FromSeconds(2), renewInterval: Timeout.InfiniteTimeSpan)
            .AcquireAsync(vaultId, contentId, CancellationToken.None);

        var lost = new TaskCompletionSource();
        using var registration = lease.LeaseLost.Register(() => lost.TrySetResult());
        await lost.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await using var next = await Instance(acquireTimeout: TimeSpan.FromSeconds(5)).AcquireAsync(vaultId, contentId, CancellationToken.None);
        await Assert.ThrowsAsync<DocumentUploadLeaseLostException>(() => lease.EnsureHeldAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Background_renewal_keeps_the_lease_beyond_its_initial_duration()
    {
        var vaultId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        await using var lease = await Instance(duration: TimeSpan.FromSeconds(2), renewInterval: TimeSpan.FromMilliseconds(300))
            .AcquireAsync(vaultId, contentId, CancellationToken.None);
        var versionBefore = await ReadVersionAsync(vaultId, contentId);

        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.False(lease.LeaseLost.IsCancellationRequested);
        Assert.True(await ReadVersionAsync(vaultId, contentId) > versionBefore);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Instance(acquireTimeout: TimeSpan.Zero).AcquireAsync(vaultId, contentId, CancellationToken.None));
        await lease.EnsureHeldAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Purge_removes_only_long_expired_leases()
    {
        var coordinator = Instance();
        var (vault, staleContent, liveContent) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var stale = await coordinator.AcquireAsync(vault, staleContent, CancellationToken.None);
        await using var live = await coordinator.AcquireAsync(vault, liveContent, CancellationToken.None);
        await ExecuteAsync(vault, staleContent, "UPDATE dbo.document_upload_leases SET acquired_utc=DATEADD(hour,-2,SYSUTCDATETIME()), renewed_utc=DATEADD(hour,-2,SYSUTCDATETIME()), expires_utc=DATEADD(hour,-1,SYSUTCDATETIME()) WHERE vault_id=@vault AND content_id=@content;");

        Assert.True(await coordinator.PurgeExpiredAsync(CancellationToken.None) >= 1);
        Assert.Equal(0, await CountRowsAsync(vault, staleContent));
        Assert.Equal(1, await CountRowsAsync(vault, liveContent));
        await Assert.ThrowsAsync<DocumentUploadLeaseLostException>(() => stale.EnsureHeldAsync(CancellationToken.None));
        await stale.DisposeAsync();
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current) { }
    }

    private async Task ExecuteAsync(Guid vaultId, Guid contentId, string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@vault", vaultId);
        command.Parameters.AddWithValue("@content", contentId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private async Task<int> CountRowsAsync(Guid vaultId, Guid contentId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.document_upload_leases WHERE vault_id=@vault AND content_id=@content;";
        command.Parameters.AddWithValue("@vault", vaultId);
        command.Parameters.AddWithValue("@content", contentId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<long> ReadVersionAsync(Guid vaultId, Guid contentId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM dbo.document_upload_leases WHERE vault_id=@vault AND content_id=@content;";
        command.Parameters.AddWithValue("@vault", vaultId);
        command.Parameters.AddWithValue("@content", contentId);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
