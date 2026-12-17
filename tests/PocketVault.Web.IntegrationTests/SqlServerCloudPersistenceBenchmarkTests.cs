// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.Vault;
using Xunit.Abstractions;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerCloudPersistenceBenchmarkTests(ITestOutputHelper output)
{
    private const int WavesPerConcurrency = 10;
    private const int RecoverySamples = 20;
    private const long QuotaBytes = 5_000_000_000;
    private const long PlaintextBytes = 1;
    private const int CiphertextBytes = 95;
    private readonly SqlServerDisposableFixture _fixture = new();

    [Fact]
    [Trait("Category", "Performance")]
    public async Task Cloud_persistence_contention_reports_synthetic_LocalDb_metrics()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("POCKETVAULT_RUN_PERSISTENCE_BENCHMARKS"), "1", StringComparison.Ordinal))
        {
            output.WriteLine("NOT RUN: set POCKETVAULT_RUN_PERSISTENCE_BENCHMARKS=1 to create a disposable LocalDB fixture and run this measurement.");
            return;
        }

        await _fixture.InitializeAsync();
        var documentsRoot = Path.Combine(Path.GetTempPath(), "PocketVaultTest_CloudPersistence_" + Guid.NewGuid().ToString("N"));
        try
        {
            var initialOwners = await CustomerAccountTestData.SeedAsync(_fixture);
            var owners = await SeedBenchmarkOwnersAsync(initialOwners, 100);
            // O fluxo agora mantém quota e Begin em transações aninhadas; aumentar apenas o pool desta fixture
            // evita medir o limite default de 100 ligações do cliente como se fosse capacidade do SQL Server.
            var benchmarkConnectionString = new SqlConnectionStringBuilder(_fixture.ConnectionString) { MaxPoolSize = 512 }.ConnectionString;
            var provider = new SqlServerConnectionProvider(benchmarkConnectionString);
            var quotas = new SqlServerCloudQuotaReservationStore(provider);
            var contents = new SqlServerDocumentContentsStore(benchmarkConnectionString);
            var coordinator = new SqlServerDocumentUploadCoordinator(provider);
            var blocks = new DiskDocumentContentStore(documentsRoot);
            var cleanup = new DocumentUploadCleanupService(contents, blocks, quotas, coordinator);
            var sqlVersion = await ReadSqlVersionAsync();

            output.WriteLine($"environment=LocalDB; sqlVersion={sqlVersion}; runtime={RuntimeInformation.FrameworkDescription}; os={Environment.OSVersion.VersionString}; logicalProcessors={Environment.ProcessorCount}; fixtureDatabase=PocketVaultTest_<random>; syntheticOnly=true; warmupPerScenario=10; wavesPerConcurrency={WavesPerConcurrency}; bytesPerChunk={CiphertextBytes}; quotaBytes={QuotaBytes}; allocation=process-wide-approximate; cpu=runner-process-only");

            var sizes = new[] { 1, 5, 10, 25, 50, 100 };
            foreach (var concurrency in sizes)
            {
                await RunReservationBenchmarkAsync("same-account", concurrency, owners[0], quotas);
                await RunReservationBenchmarkAsync("distinct-accounts", concurrency, owners.Take(concurrency).ToArray(), quotas);
                await RunUploadBenchmarkAsync("same-account", concurrency, owners[0], owners, quotas, contents, blocks, coordinator);
                await RunUploadBenchmarkAsync("distinct-accounts", concurrency, null, owners, quotas, contents, blocks, coordinator);
            }

            await RunAbortAndCleanupBenchmarksAsync(owners[0], quotas, contents, blocks, coordinator, cleanup);
            Assert.Equal(0L, await ReadCountAsync("SELECT COUNT_BIG(1) FROM cloud_quota_reservations;"));
            Assert.Equal(0L, await ReadCountAsync("SELECT COUNT_BIG(1) FROM document_contents WHERE state=1;"));
        }
        finally
        {
            if (Directory.Exists(documentsRoot)) Directory.Delete(documentsRoot, recursive: true);
            await _fixture.DisposeAsync();
        }
    }

    private async Task RunReservationBenchmarkAsync(string grouping, int concurrency,
        (Guid AccountId, Guid VaultId) sameOwner,
        SqlServerCloudQuotaReservationStore quotas) =>
        await RunReservationBenchmarkAsync(grouping, concurrency, Enumerable.Repeat(sameOwner, concurrency).ToArray(), quotas);

    private async Task RunReservationBenchmarkAsync(string grouping, int concurrency,
        IReadOnlyList<(Guid AccountId, Guid VaultId)> owners,
        SqlServerCloudQuotaReservationStore quotas)
    {
        for (var warmup = 0; warmup < 10; warmup++)
            await ReserveAndReleaseAsync(owners[warmup % owners.Count], Guid.NewGuid(), quotas);

        var measure = await MeasureWavesAsync(concurrency, WavesPerConcurrency,
            index => ReserveAndReleaseAsync(owners[index % owners.Count], Guid.NewGuid(), quotas));
        Report("reserve+release", grouping, concurrency, measure, measure.Accepted);
    }

    private async Task RunUploadBenchmarkAsync(string grouping, int concurrency,
        (Guid AccountId, Guid VaultId)? sameOwner,
        IReadOnlyList<(Guid AccountId, Guid VaultId)> owners,
        SqlServerCloudQuotaReservationStore quotas, SqlServerDocumentContentsStore contents,
        DiskDocumentContentStore blocks, SqlServerDocumentUploadCoordinator coordinator)
    {
        if (sameOwner is not null && concurrency > CloudQuotaReservationPolicy.MaximumIncompleteUploadsPerAccount)
        {
            output.WriteLine($"NOT RUN: operation=upload-lifecycle; grouping={grouping}; concurrency={concurrency}; reason=the product caps one account at {CloudQuotaReservationPolicy.MaximumIncompleteUploadsPerAccount} incomplete uploads");
            return;
        }

        for (var warmup = 0; warmup < 3; warmup++)
            await CompleteUploadAsync(sameOwner ?? owners[warmup % owners.Count], quotas, contents, blocks, coordinator);

        var measure = await MeasureWavesAsync(concurrency, WavesPerConcurrency, index =>
            CompleteUploadAsync(sameOwner ?? owners[index % owners.Count], quotas, contents, blocks, coordinator));
        Report("begin+put+commit", grouping, concurrency, measure, measure.Accepted);
    }

    private async Task RunAbortAndCleanupBenchmarksAsync((Guid AccountId, Guid VaultId) owner,
        SqlServerCloudQuotaReservationStore quotas, SqlServerDocumentContentsStore contents,
        DiskDocumentContentStore blocks, SqlServerDocumentUploadCoordinator coordinator,
        DocumentUploadCleanupService cleanup)
    {
        var abortSamples = new double[RecoverySamples];
        var cleanupSamples = new double[RecoverySamples];
        var abortSeconds = 0d;
        var cleanupSeconds = 0d;
        var allocationsBefore = GC.GetTotalAllocatedBytes(false);
        var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
        for (var index = 0; index < RecoverySamples; index++)
        {
            var contentId = await CreateIncompleteUploadAsync(owner, quotas, contents, blocks);
            var timer = Stopwatch.StartNew();
            await AbortAsync(owner, contentId, quotas, contents, blocks, coordinator);
            timer.Stop();
            abortSamples[index] = timer.Elapsed.TotalMilliseconds;
            abortSeconds += timer.Elapsed.TotalSeconds;
            await contents.MarkCleanupAttemptedAsync(owner.VaultId, contentId, DateTimeOffset.UtcNow, CancellationToken.None);

            contentId = await CreateIncompleteUploadAsync(owner, quotas, contents, blocks);
            await MarkUploadStaleAsync(owner.VaultId, contentId);
            timer.Restart();
            var result = await cleanup.CleanAsync(DateTimeOffset.UtcNow - TimeSpan.FromDays(1));
            timer.Stop();
            if (result.BlockDirectoriesRemoved != 1 || result.FileSystemFailures != 0)
                throw new InvalidOperationException("Synthetic upload cleanup did not remove exactly one stale upload.");
            cleanupSamples[index] = timer.Elapsed.TotalMilliseconds;
            cleanupSeconds += timer.Elapsed.TotalSeconds;
        }
        var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpuBefore).TotalMilliseconds;
        var bytes = (GC.GetTotalAllocatedBytes(false) - allocationsBefore) / (RecoverySamples * 2);
        var abort = Summarize(abortSamples);
        var clean = Summarize(cleanupSamples);
        output.WriteLine($"operation=abort; grouping=one-account; concurrency=1; samples={RecoverySamples}; opsPerSecond={RecoverySamples / abortSeconds:F2}; p50Ms={abort.P50:F3}; p95Ms={abort.P95:F3}; p99Ms={abort.P99:F3}; meanMs={abort.Mean:F3}; approximateBytesPerOperation={bytes}; runnerCpuMs={cpu:F1}; errors=0; timeouts=0");
        output.WriteLine($"operation=cleanup-one-stale-upload; grouping=one-account; concurrency=1; samples={RecoverySamples}; opsPerSecond={RecoverySamples / cleanupSeconds:F2}; p50Ms={clean.P50:F3}; p95Ms={clean.P95:F3}; p99Ms={clean.P99:F3}; meanMs={clean.Mean:F3}; approximateBytesPerOperation={bytes}; errors=0; timeouts=0");
    }

    private async Task<bool> ReserveAndReleaseAsync((Guid AccountId, Guid VaultId) owner, Guid reservationId,
        SqlServerCloudQuotaReservationStore quotas)
    {
        if (!await quotas.TryReserveAsync(owner.AccountId, owner.VaultId, reservationId, CiphertextBytes,
                QuotaBytes, CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None))
            return false;
        await quotas.ReleaseAsync(owner.AccountId, owner.VaultId, reservationId, CancellationToken.None);
        return true;
    }

    private async Task<bool> CompleteUploadAsync((Guid AccountId, Guid VaultId) owner,
        SqlServerCloudQuotaReservationStore quotas, SqlServerDocumentContentsStore contents,
        DiskDocumentContentStore blocks, SqlServerDocumentUploadCoordinator coordinator)
    {
        var contentId = Guid.NewGuid();
        if (!await quotas.TryReserveAsync(owner.AccountId, owner.VaultId, contentId, CiphertextBytes,
                QuotaBytes, CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None))
            return false;

        await using var uploadLock = await coordinator.AcquireAsync(owner.VaultId, contentId, CancellationToken.None);
        var begin = await quotas.ExecuteWithActiveUploadReservationAsync(owner.AccountId, owner.VaultId, contentId,
            token => contents.BeginAsync(owner.VaultId, contentId, 1, PlaintextBytes, token), CancellationToken.None);
        if (!begin.HasActiveReservation || begin.Result != DocumentContentBeginOutcome.Created)
            throw new InvalidOperationException("Synthetic upload could not begin.");
        await blocks.BeginAsync(owner.VaultId, contentId, CancellationToken.None);
        await blocks.WriteChunkAsync(owner.VaultId, contentId, 0, new byte[CiphertextBytes], CancellationToken.None,
            async token => (await contents.GetAsync(owner.VaultId, contentId, token)) is { State: DocumentContentState.Uploading });
        var bytes = await blocks.VerifyCompleteAsync(owner.VaultId, contentId, 1, PlaintextBytes, CancellationToken.None);
        var committed = await contents.CommitAsync(owner.VaultId, contentId, [1], bytes, CancellationToken.None);
        if (committed != DocumentContentCommitOutcome.Committed)
            throw new InvalidOperationException("Synthetic upload could not commit.");
        await quotas.ReleaseAsync(owner.AccountId, owner.VaultId, contentId, CancellationToken.None);
        return true;
    }

    private async Task<Guid> CreateIncompleteUploadAsync((Guid AccountId, Guid VaultId) owner,
        SqlServerCloudQuotaReservationStore quotas, SqlServerDocumentContentsStore contents, DiskDocumentContentStore blocks)
    {
        var contentId = Guid.NewGuid();
        if (!await quotas.TryReserveAsync(owner.AccountId, owner.VaultId, contentId, CiphertextBytes,
                QuotaBytes, CloudQuotaReservationPolicy.UploadLifetime, CancellationToken.None))
            throw new InvalidOperationException("Synthetic upload could not reserve quota.");
        var begin = await quotas.ExecuteWithActiveUploadReservationAsync(owner.AccountId, owner.VaultId, contentId,
            token => contents.BeginAsync(owner.VaultId, contentId, 1, PlaintextBytes, token), CancellationToken.None);
        if (!begin.HasActiveReservation || begin.Result != DocumentContentBeginOutcome.Created)
            throw new InvalidOperationException("Synthetic upload could not begin.");
        await blocks.BeginAsync(owner.VaultId, contentId, CancellationToken.None);
        await blocks.WriteChunkAsync(owner.VaultId, contentId, 0, new byte[CiphertextBytes], CancellationToken.None);
        return contentId;
    }

    private async Task AbortAsync((Guid AccountId, Guid VaultId) owner, Guid contentId,
        SqlServerCloudQuotaReservationStore quotas, SqlServerDocumentContentsStore contents,
        DiskDocumentContentStore blocks, SqlServerDocumentUploadCoordinator coordinator)
    {
        await using var uploadLock = await coordinator.AcquireAsync(owner.VaultId, contentId, CancellationToken.None);
        var deleted = await blocks.DeleteIfAsync(owner.VaultId, contentId, async token =>
            await contents.AbortAsync(owner.VaultId, contentId, token) != DocumentContentAbortOutcome.Conflict,
            CancellationToken.None);
        if (!deleted) throw new InvalidOperationException("Synthetic upload abort conflicted.");
        await quotas.ReleaseAsync(owner.AccountId, owner.VaultId, contentId, CancellationToken.None);
    }

    private async Task MarkUploadStaleAsync(Guid vaultId, Guid contentId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE document_contents SET last_activity_utc=DATEADD(day,-2,SYSDATETIMEOFFSET()) WHERE vault_id=@vault AND content_id=@content AND state=1;";
        command.Parameters.AddWithValue("@vault", vaultId);
        command.Parameters.AddWithValue("@content", contentId);
        if (await command.ExecuteNonQueryAsync() != 1)
            throw new InvalidOperationException("Synthetic upload could not be marked stale.");
    }

    private async Task<Measurement> MeasureWavesAsync(int concurrency, int waves, Func<int, Task<bool>> operation)
    {
        var samples = new List<double>(concurrency * waves);
        var accepted = 0;
        var deadlockVictims = 0;
        var started = Stopwatch.StartNew();
        var allocatedBefore = GC.GetTotalAllocatedBytes(false);
        var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
        for (var wave = 0; wave < waves; wave++)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var readyCount = 0;
            var tasks = Enumerable.Range(0, concurrency).Select(worker => Task.Run(async () =>
            {
                if (Interlocked.Increment(ref readyCount) == concurrency) ready.TrySetResult();
                await release.Task;
                var timer = Stopwatch.StartNew();
                try
                {
                    var wasAccepted = await operation(worker);
                    timer.Stop();
                    return new OperationSample(timer.Elapsed.TotalMilliseconds, wasAccepted, false);
                }
                catch (SqlException exception) when (exception.Number == 1205)
                {
                    // Só o SQL Server confirma que a transação vítima foi revertida; este caso é medido e reportado.
                    timer.Stop();
                    return new OperationSample(timer.Elapsed.TotalMilliseconds, false, true);
                }
            })).ToArray();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            release.TrySetResult();
            var waveResults = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromMinutes(2));
            samples.AddRange(waveResults.Select(result => result.Milliseconds));
            accepted += waveResults.Count(result => result.Accepted);
            deadlockVictims += waveResults.Count(result => result.DeadlockVictim);
        }
        started.Stop();
        var cpuMilliseconds = (Process.GetCurrentProcess().TotalProcessorTime - cpuBefore).TotalMilliseconds;
        return new Measurement(samples.ToArray(), accepted, started.Elapsed.TotalSeconds,
            (GC.GetTotalAllocatedBytes(false) - allocatedBefore) / samples.Count, cpuMilliseconds, deadlockVictims);
    }

    private void Report(string operation, string grouping, int concurrency, Measurement measurement, int accepted)
    {
        var values = Summarize(measurement.Samples);
        output.WriteLine($"operation={operation}; grouping={grouping}; concurrency={concurrency}; samples={measurement.Samples.Length}; accepted={accepted}; rejected={measurement.Samples.Length - accepted - measurement.DeadlockVictims}; sqlDeadlockVictims={measurement.DeadlockVictims}; opsPerSecond={measurement.Samples.Length / measurement.WallSeconds:F2}; p50Ms={values.P50:F3}; p95Ms={values.P95:F3}; p99Ms={values.P99:F3}; meanMs={values.Mean:F3}; approximateBytesPerOperation={measurement.AllocationsPerOperation}; runnerCpuMs={measurement.CpuMilliseconds:F1}; errors={measurement.DeadlockVictims}; timeouts=0");
    }

    private async Task<(Guid AccountId, Guid VaultId)[]> SeedBenchmarkOwnersAsync(CustomerAccountPair initial, int total)
    {
        var owners = new List<(Guid AccountId, Guid VaultId)>(total) { (initial.AccountA, initial.VaultA), (initial.AccountB, initial.VaultB) };
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        var accountRows = new List<string>();
        var vaultRows = new List<string>();
        var membershipRows = new List<string>();
        for (var index = owners.Count; index < total; index++)
        {
            var account = Guid.NewGuid();
            var vault = Guid.NewGuid();
            owners.Add((account, vault));
            command.Parameters.AddWithValue($"@account{index}", account);
            command.Parameters.AddWithValue($"@vault{index}", vault);
            command.Parameters.AddWithValue($"@email{index}", $"BENCHMARK-{index}@EXAMPLE.INVALID");
            command.Parameters.AddWithValue($"@name{index}", $"Synthetic benchmark {index}");
            accountRows.Add($"(@account{index},@name{index},1,@email{index},N'SyntheticBenchmarkPasswordHash')");
            vaultRows.Add($"(@vault{index})");
            membershipRows.Add($"(@account{index},@vault{index},1)");
        }
        command.CommandText = $"INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES {string.Join(',', accountRows)}; INSERT INTO vaults(vault_id) VALUES {string.Join(',', vaultRows)}; INSERT INTO vault_memberships(account_id,vault_id,role) VALUES {string.Join(',', membershipRows)};";
        await command.ExecuteNonQueryAsync();
        return owners.ToArray();
    }

    private async Task<string> ReadSqlVersionAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(40));";
        return Convert.ToString(await command.ExecuteScalarAsync()) ?? "unknown";
    }

    private async Task<long> ReadCountAsync(string query)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Percentiles Summarize(double[] samples)
    {
        var ordered = samples.Order().ToArray();
        double NearestRank(double percentile) => ordered[Math.Max(0, (int)Math.Ceiling(ordered.Length * percentile) - 1)];
        return new Percentiles(NearestRank(0.50), NearestRank(0.95), NearestRank(0.99), samples.Average());
    }

    private sealed record OperationSample(double Milliseconds, bool Accepted, bool DeadlockVictim);
    private sealed record Measurement(double[] Samples, int Accepted, double WallSeconds, long AllocationsPerOperation,
        double CpuMilliseconds, int DeadlockVictims);
    private sealed record Percentiles(double P50, double P95, double P99, double Mean);
}
