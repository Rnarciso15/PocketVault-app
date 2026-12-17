// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class RecoveryKitProcessConcurrencyTests
{
    private const string WorkerMode = "POCKETVAULT_RECOVERY_CAS_WORKER";
    private const string PipeNameKey = "POCKETVAULT_RECOVERY_CAS_PIPE";
    private const string DatabasePathKey = "POCKETVAULT_RECOVERY_CAS_DATABASE";
    private const string WorkerIndexKey = "POCKETVAULT_RECOVERY_CAS_WORKER_INDEX";
    private const string TestName = "PocketVault.IntegrationTests.RecoveryKitProcessConcurrencyTests.Concurrent_processes_commit_only_one_recovery_snapshot";

    [Fact]
    public async Task Concurrent_processes_commit_only_one_recovery_snapshot()
    {
        if (Environment.GetEnvironmentVariable(WorkerMode) == "1")
        {
            await RunWorkerAsync();
            return;
        }

        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-recovery-cas-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "synthetic-vault.db");
        var repository = new SqliteVaultRepository(databasePath);
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
            new KdfParameters(65536, 3, 1), new byte[16], Guid.NewGuid(), [1, 2, 3]);
        var pipeNames = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
        var pipes = pipeNames.Select(name => new NamedPipeServerStream(name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly)).ToArray();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var workers = new List<Process>();
        var outputs = new List<Task<string>>();
        var errors = new List<Task<string>>();

        try
        {
            await repository.CreateAsync(header);
            foreach (var (pipeName, index) in pipeNames.Select((name, index) => (name, index)))
            {
                var worker = StartWorker(databasePath, pipeName, index);
                workers.Add(worker);
                outputs.Add(worker.StandardOutput.ReadToEndAsync());
                errors.Add(worker.StandardError.ReadToEndAsync());
            }

            await Task.WhenAll(pipes.Select(pipe => pipe.WaitForConnectionAsync(timeout.Token)));
            foreach (var pipe in pipes)
            {
                var ready = new byte[1];
                await pipe.ReadExactlyAsync(ready, timeout.Token);
                Assert.Equal(1, ready[0]);
            }
            foreach (var pipe in pipes)
            {
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
                await pipe.FlushAsync(timeout.Token);
            }
            var outcomes = new byte[pipes.Length];
            for (var index = 0; index < pipes.Length; index++)
                await pipes[index].ReadExactlyAsync(outcomes.AsMemory(index, 1), timeout.Token);

            Assert.Equal(1, outcomes.Count(value => value == 1));
            Assert.Equal(1, outcomes.Count(value => value == 0));
            var winnerIndex = Array.IndexOf(outcomes, (byte)1);
            var loserIndex = 1 - winnerIndex;
            var actual = await repository.ReadAsync(timeout.Token);
            var expectedHeader = header with { SchemaVersion = 4 };
            Assert.Equal(expectedHeader.FormatVersion, actual.Header.FormatVersion);
            Assert.Equal(expectedHeader.SchemaVersion, actual.Header.SchemaVersion);
            Assert.Equal(expectedHeader.VaultId, actual.Header.VaultId);
            Assert.Equal(expectedHeader.KdfAlgorithm, actual.Header.KdfAlgorithm);
            Assert.Equal(expectedHeader.KdfParameters, actual.Header.KdfParameters);
            Assert.Equal(expectedHeader.Salt, actual.Header.Salt);
            Assert.Equal(expectedHeader.VaultKeyId, actual.Header.VaultKeyId);
            Assert.Equal(expectedHeader.WrappedVaultKey, actual.Header.WrappedVaultKey);
            Assert.Equal(RecoveryKitCodec.Serialize(Candidate(header, winnerIndex)), RecoveryKitCodec.Serialize(actual.Kit!));
            Assert.NotEqual(Candidate(header, loserIndex).RecoveryId, actual.Kit!.RecoveryId);
            Assert.NotEqual(Candidate(header, loserIndex).WrappedVaultKey, actual.Kit.WrappedVaultKey);
            await Task.WhenAll(workers.Select(worker => worker.WaitForExitAsync(timeout.Token)));
            Assert.All(workers, worker => Assert.Equal(0, worker.ExitCode));
            _ = await Task.WhenAll(outputs);
            _ = await Task.WhenAll(errors);
        }
        finally
        {
            foreach (var worker in workers) KillIfRunning(worker);
            foreach (var worker in workers) await worker.WaitForExitAsync();
            foreach (var pipe in pipes) pipe.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }

    private static Process StartWorker(string databasePath, string pipeName, int workerIndex)
    {
        var projectDirectory = FindProjectDirectory();
        var projectFile = Path.Combine(projectDirectory, "PocketVault.IntegrationTests.csproj");
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Release";
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = projectDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "test", projectFile, "--configuration", configuration, "--no-build", "--no-restore",
                     "--verbosity", "quiet", "--filter", "FullyQualifiedName=" + TestName })
            start.ArgumentList.Add(argument);
        start.Environment[WorkerMode] = "1";
        start.Environment[PipeNameKey] = pipeName;
        start.Environment[DatabasePathKey] = databasePath;
        start.Environment[WorkerIndexKey] = workerIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Process.Start(start) ?? throw new InvalidOperationException("Could not start a Recovery CAS worker process.");
    }

    private static async Task RunWorkerAsync()
    {
        var pipeName = Environment.GetEnvironmentVariable(PipeNameKey)!;
        var databasePath = Environment.GetEnvironmentVariable(DatabasePathKey)!;
        var workerIndex = int.Parse(Environment.GetEnvironmentVariable(WorkerIndexKey)!, System.Globalization.CultureInfo.InvariantCulture);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);

        var repository = new SqliteVaultRepository(databasePath);
        var expected = await repository.ReadAsync(timeout.Token);
        var replacement = new RecoveryKitReplacement(expected.Header with { SchemaVersion = 4 }, Candidate(expected.Header, workerIndex), null);
        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
        await pipe.FlushAsync(timeout.Token);
        var release = new byte[1];
        await pipe.ReadExactlyAsync(release, timeout.Token);
        if (release[0] != 1) throw new InvalidOperationException("The Recovery CAS worker was not released.");
        var committed = await repository.TryCommitAsync(expected, replacement, timeout.Token);
        await pipe.WriteAsync(new[] { committed ? (byte)1 : (byte)0 }, timeout.Token);
        await pipe.FlushAsync(timeout.Token);
    }

    private static RecoveryKitRecord Candidate(VaultHeader header, int workerIndex) => new(1, header.VaultId, header.VaultKeyId,
        workerIndex switch
        {
            0 => Guid.Parse("11111111-1111-4111-8111-111111111111"),
            1 => Guid.Parse("22222222-2222-4222-8222-222222222222"),
            _ => throw new ArgumentOutOfRangeException(nameof(workerIndex))
        }, 1, Enumerable.Repeat(workerIndex == 0 ? (byte)0xA1 : (byte)0xB2, 126).ToArray());

    private static string FindProjectDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.IntegrationTests.csproj"))
                && directory.FullName.Contains("tests", StringComparison.OrdinalIgnoreCase))
                return directory.FullName;
        throw new DirectoryNotFoundException("The integration test project path could not be located.");
    }

    private static void KillIfRunning(Process process)
    {
        if (process.HasExited) return;
        try { process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process.HasExited) { }
    }
}
