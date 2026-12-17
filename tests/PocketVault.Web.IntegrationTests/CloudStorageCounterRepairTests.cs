// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// O contador global não pode prender libertações nem eliminações quando fica abaixo da soma real, e o desvio tem de ser
/// detetável e reparável pelo comando explícito de recontagem.
/// </summary>
public sealed class CloudStorageCounterRepairTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private Task SetCounterAsync(long? bytes) => bytes is null
        ? AccountDeletionTestData.ScalarAsync(_fixture, "UPDATE dbo.cloud_storage_usage SET used_bytes=NULL WHERE singleton=1; SELECT 0;")
        : AccountDeletionTestData.ScalarAsync(_fixture, "UPDATE dbo.cloud_storage_usage SET used_bytes=@b WHERE singleton=1; SELECT 0;", ("@b", bytes.Value));

    private async Task<long> CounterAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT used_bytes FROM dbo.cloud_storage_usage WHERE singleton=1;";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task A_counter_below_the_data_does_not_block_the_account_deletion_and_saturates_at_zero()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await SetCounterAsync(1);
        var saturations = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "PocketVault.Web.CloudStorage") l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref saturations, value));
        listener.Start();
        var store = new SqlServerAccountDeletionStore(_fixture.ConnectionString,
            new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider()));

        var outcome = await store.DeleteAsync(account.AccountId, account.PasswordHash, null, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, outcome);
        Assert.Equal(0, await CounterAsync());
        // A eliminação abate o contador por lote e na transação final: com o contador abaixo dos dados cada abate que o encontra
        // abaixo satura e é sinalizado (antes, uma só transação sinalizava uma vez).
        Assert.True(Interlocked.Read(ref saturations) >= 1);
    }

    [Fact]
    public async Task A_saturation_is_logged_with_a_fixed_event_id_without_identifiers_and_at_most_once_a_minute()
    {
        var logs = new System.Collections.Concurrent.ConcurrentQueue<(EventId Id, LogLevel Level, string Text)>();
        CloudStorageTelemetry.ResetLogIntervalForTests();
        CloudStorageDiagnostics.UseLogger(new QueueLogger(logs));
        try
        {
            var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
            await SetCounterAsync(1);
            var store = new SqlServerAccountDeletionStore(_fixture.ConnectionString,
                new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider()));
            await store.DeleteAsync(account.AccountId, account.PasswordHash, null, DateTimeOffset.UtcNow, CancellationToken.None);

            var accounts = await CustomerAccountTestData.SeedQuotaAccountsAsync(_fixture, 1);
            var reservations = new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
            var id = Guid.NewGuid();
            Assert.True(await reservations.TryReserveAsync(accounts[0].AccountId, accounts[0].VaultId, id, 50, 1_000_000, TimeSpan.FromMinutes(5), CancellationToken.None));
            await SetCounterAsync(3);
            await reservations.ReleaseAsync(accounts[0].AccountId, accounts[0].VaultId, id, CancellationToken.None);

            var logged = Assert.Single(logs, entry => entry.Id.Id == 4551);
            Assert.Equal(LogLevel.Warning, logged.Level);
            Assert.DoesNotContain(account.AccountId.ToString(), logged.Text, StringComparison.OrdinalIgnoreCase);
        }
        finally { CloudStorageDiagnostics.UseLogger(null); }
    }

    private sealed class QueueLogger(System.Collections.Concurrent.ConcurrentQueue<(EventId Id, LogLevel Level, string Text)> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            sink.Enqueue((eventId, logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task A_counter_below_a_reservation_does_not_block_its_release()
    {
        var accounts = await CustomerAccountTestData.SeedQuotaAccountsAsync(_fixture, 1);
        var reservations = new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_fixture.ConnectionString));
        var id = Guid.NewGuid();
        Assert.True(await reservations.TryReserveAsync(accounts[0].AccountId, accounts[0].VaultId, id, 50, 1_000_000, TimeSpan.FromMinutes(5), CancellationToken.None));
        await SetCounterAsync(3);

        await reservations.ReleaseAsync(accounts[0].AccountId, accounts[0].VaultId, id, CancellationToken.None);

        Assert.Equal(0, await CounterAsync());
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.cloud_quota_reservations;"));
    }

    [Fact]
    public async Task The_reconciliation_reports_in_sync_drift_and_never_exposes_accounts()
    {
        await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var reconciler = new SqlServerCloudStorageReconciler(new SqlServerConnectionProvider(_fixture.ConnectionString));

        var inSync = await reconciler.CheckAsync(CancellationToken.None);
        Assert.Equal(CloudStorageReconciliationStatus.InSync, inSync.Status);
        Assert.Equal(0, inSync.DifferenceBytes);

        await SetCounterAsync(inSync.ActualBytes - 7);
        var drift = await reconciler.CheckAsync(CancellationToken.None);
        Assert.Equal(CloudStorageReconciliationStatus.Drift, drift.Status);
        Assert.Equal(7, drift.DifferenceBytes);

        await SetCounterAsync(null);
        Assert.Equal(CloudStorageReconciliationStatus.Drift, (await reconciler.CheckAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task The_scan_gives_up_quickly_on_a_blocked_table_as_a_low_priority_deadlock_victim()
    {
        await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await using var blocker = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await using (var hold = new SqlCommand("UPDATE dbo.encrypted_vault_records SET revision=revision WHERE 1=1;", blocker, transaction))
            await hold.ExecuteNonQueryAsync();
        int blockerSession;
        await using (var id = new SqlCommand("SELECT @@SPID;", blocker, transaction)) blockerSession = Convert.ToInt32(await id.ExecuteScalarAsync());
        var reconciler = new SqlServerCloudStorageReconciler(new SqlServerConnectionProvider(_fixture.ConnectionString), TimeSpan.FromMilliseconds(1500));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var scan = reconciler.CheckAsync(CancellationToken.None);
        (int Priority, int Timeout)? seen = null;
        for (var attempt = 0; attempt < 40 && seen is null && !scan.IsCompleted; attempt++)
        {
            await Task.Delay(100);
            await using var probe = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = new SqlCommand("SELECT s.deadlock_priority, s.lock_timeout FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON s.session_id=r.session_id WHERE r.blocking_session_id=@b;", probe);
            command.Parameters.AddWithValue("@b", blockerSession);
            await using var reader = await command.ExecuteReaderAsync();
            if (await reader.ReadAsync()) seen = (reader.GetInt32(0), reader.GetInt32(1));
        }

        var failure = await Assert.ThrowsAsync<SqlException>(() => scan);
        Assert.Equal(1222, failure.Number);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "O varrimento não pode esperar pelo CommandTimeout.");
        Assert.NotNull(seen);
        Assert.Equal(-5, seen!.Value.Priority);
        Assert.Equal(1500, seen.Value.Timeout);
        await transaction.RollbackAsync();

        // A ligação devolvida ao pool não pode levar as opções da sessão para o resto da aplicação.
        await using var reused = new SqlConnection(_fixture.ConnectionString);
        await reused.OpenAsync();
        await using var options = new SqlCommand("SELECT lock_timeout, deadlock_priority FROM sys.dm_exec_sessions WHERE session_id=@@SPID;", reused);
        await using var optionsReader = await options.ExecuteReaderAsync();
        Assert.True(await optionsReader.ReadAsync());
        Assert.Equal(-1, optionsReader.GetInt32(0));
        Assert.Equal(0, optionsReader.GetInt32(1));
    }

    [Fact]
    public async Task The_recount_command_repairs_the_counter_and_writes_an_append_only_audit_row()
    {
        await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await SetCounterAsync(0);

        var result = await SqlServerCloudStorageRecountCommand.RunAsync(_fixture.ConnectionString, "CONTOSO\\operator", TimeProvider.System, "Testing", null);

        Assert.Equal(0, result.CounterBefore);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture);
        Assert.True(result.CounterAfter > 0);
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture,
            "SELECT COUNT(*) FROM dbo.beta_access_audit WHERE action=N'limits-updated' AND administrator_id IS NULL AND detail LIKE N'storage-recount before=0;after=%;operator=CONTOSO\\operator';"));
    }

    [Fact]
    public async Task The_recount_command_refuses_while_a_server_holds_the_schema_lease_and_changes_nothing()
    {
        await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await SetCounterAsync(0);
        await using var lease = await new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_fixture.ConnectionString))
            .AcquireServingLeaseAsync(requireLeastPrivilege: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SqlServerCloudStorageRecountCommand.RunAsync(_fixture.ConnectionString, "operator", TimeProvider.System, "Testing", null));

        Assert.Equal(0, await CounterAsync());
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.beta_access_audit WHERE detail LIKE N'storage-recount%';"));
    }
}
