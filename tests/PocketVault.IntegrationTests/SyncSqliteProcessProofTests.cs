// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SyncSqliteProcessProofTests
{
    private const string WorkerMode = "POCKETVAULT_SYNC_PROCESS_WORKER";
    private const string DatabasePathKey = "POCKETVAULT_SYNC_PROCESS_DATABASE";
    private const string ReadyEventKey = "POCKETVAULT_SYNC_PROCESS_READY";
    private const string StartEventKey = "POCKETVAULT_SYNC_PROCESS_START";
    private const string WorkerIdKey = "POCKETVAULT_SYNC_PROCESS_ID";
    private const string ResultPathKey = "POCKETVAULT_SYNC_PROCESS_RESULT";
    private const string TestName = "PocketVault.IntegrationTests.SyncSqliteProcessProofTests.Two_processes_updating_one_revision_commit_one_projection_and_intent";
    private const int MaximumWorkerOutputCharacters = 4096;

    [Fact]
    public async Task Two_processes_updating_one_revision_commit_one_projection_and_intent()
    {
        if (Environment.GetEnvironmentVariable(WorkerMode) == "1")
        {
            await RunWorkerAsync();
            return;
        }

        var temporaryRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVaultTests"));
        var directoryName = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(temporaryRoot, directoryName);
        var workers = new List<(Process Process, Task<string> Stdout, Task<string> Stderr)>();
        try
        {
            Directory.CreateDirectory(directory);
            var databasePath = Path.Combine(directory, "synthetic-sync.db");
            var startName = "PocketVaultSyncStart-" + Guid.NewGuid().ToString("N");
            var readyNames = Enumerable.Range(0, 2).Select(_ => "PocketVaultSyncReady-" + Guid.NewGuid().ToString("N")).ToArray();
            var resultPaths = Enumerable.Range(0, 2).Select(index => Path.Combine(directory, $"result-{index}.txt")).ToArray();
            using var start = new EventWaitHandle(false, EventResetMode.ManualReset, startName);
            using var ready0 = new EventWaitHandle(false, EventResetMode.ManualReset, readyNames[0]);
            using var ready1 = new EventWaitHandle(false, EventResetMode.ManualReset, readyNames[1]);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var recordId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            var initialIntent = Intent(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), recordId, null, 1, [1]);
            var repository = new SqliteVaultRepository(databasePath);
            var password = "synthetic sync process proof password"u8.ToArray();
            try
            {
                await new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService()).CreateAsync(password);
            }
            finally { CryptographicOperations.ZeroMemory(password); }
            await repository.MigrateToSyncSchemaAsync();
            await repository.CreateEntryWithSyncIntentAsync(new EncryptedEntry(recordId, 1, [1]), initialIntent);
            await repository.MarkSyncIntentAsync(initialIntent.OperationId, SyncOutboxState.Applied);

            try
            {
                for (var index = 0; index < 2; index++)
                    workers.Add(StartWorker(databasePath, readyNames[index], startName, index, resultPaths[index]));

                Assert.True(WaitHandle.WaitAll([ready0, ready1], TimeSpan.FromSeconds(90)), "Os processos Sync não chegaram à barreira.");
                start.Set();
                await Task.WhenAll(workers.Select(worker => worker.Process.WaitForExitAsync(timeout.Token)));
                var output = await Task.WhenAll(workers.Select(async worker => (await worker.Stdout, await worker.Stderr)));
                for (var index = 0; index < workers.Count; index++)
                    Assert.True(workers[index].Process.ExitCode == 0,
                        $"Worker {index} terminou com código {workers[index].Process.ExitCode}. stdout: {output[index].Item1} stderr: {output[index].Item2}");

                var results = resultPaths.Select(File.ReadAllText).ToArray();
                Assert.Equal(1, results.Count(result => result == "applied"));
                Assert.Equal(1, results.Count(result => result == "stale"));
                var appliedIndex = Array.IndexOf(results, "applied");
                var intents = await repository.ReadSyncOutboxAsync(SyncOutboxState.Pending);
                var intent = Assert.Single(intents);
                Assert.Equal(WorkerIntentId(appliedIndex), intent.OperationId);
                var projection = await repository.ReadEntryAsync(recordId);
                Assert.Equal(2, projection!.Revision);
                Assert.Equal(WorkerEnvelope(appliedIndex), projection.Envelope);
            }
            finally
            {
                start.Set();
                foreach (var worker in workers)
                {
                    if (!worker.Process.HasExited)
                    {
                        try { worker.Process.Kill(entireProcessTree: true); }
                        catch (InvalidOperationException) when (worker.Process.HasExited) { }
                    }
                    await worker.Process.WaitForExitAsync();
                    _ = await worker.Stdout;
                    _ = await worker.Stderr;
                    worker.Process.Dispose();
                }
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)
                && string.Equals(Path.GetDirectoryName(Path.GetFullPath(directory)), temporaryRoot, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(Path.GetFullPath(directory)), directoryName, StringComparison.Ordinal))
                TestDirectory.Delete(directory);
        }
    }

    private static (Process Process, Task<string> Stdout, Task<string> Stderr) StartWorker(
        string databasePath, string readyName, string startName, int workerId, string resultPath)
    {
        var projectDirectory = FindProjectDirectory();
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = projectDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("test");
        start.ArgumentList.Add(Path.Combine(projectDirectory, "PocketVault.IntegrationTests.csproj"));
        start.ArgumentList.Add("--configuration");
        start.ArgumentList.Add(new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Release");
        start.ArgumentList.Add("--no-build");
        start.ArgumentList.Add("--no-restore");
        start.ArgumentList.Add("--verbosity");
        start.ArgumentList.Add("quiet");
        start.ArgumentList.Add("--filter");
        start.ArgumentList.Add("FullyQualifiedName=" + TestName);
        start.Environment[WorkerMode] = "1";
        start.Environment[DatabasePathKey] = databasePath;
        start.Environment[ReadyEventKey] = readyName;
        start.Environment[StartEventKey] = startName;
        start.Environment[WorkerIdKey] = workerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment[ResultPathKey] = resultPath;
        var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar o processo de teste Sync.");
        return (process, DrainOutputAsync(process.StandardOutput), DrainOutputAsync(process.StandardError));
    }

    private static async Task<string> DrainOutputAsync(StreamReader reader)
    {
        var retained = new StringBuilder(MaximumWorkerOutputCharacters);
        var buffer = new char[1024];
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer)) != 0)
        {
            var remaining = MaximumWorkerOutputCharacters - retained.Length;
            if (remaining > 0) retained.Append(buffer, 0, Math.Min(read, remaining));
            if (read > remaining) truncated = true;
        }
        if (truncated) retained.Append(" [output truncated]");
        return retained.ToString();
    }

    private static async Task RunWorkerAsync()
    {
        using var ready = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable(ReadyEventKey)!);
        using var start = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable(StartEventKey)!);
        ready.Set();
        if (!start.WaitOne(TimeSpan.FromSeconds(90))) throw new TimeoutException("O início concorrente Sync expirou.");

        var workerId = int.Parse(Environment.GetEnvironmentVariable(WorkerIdKey)!, System.Globalization.CultureInfo.InvariantCulture);
        var recordId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var repository = new SqliteVaultRepository(Environment.GetEnvironmentVariable(DatabasePathKey)!);
        var applied = await repository.UpdateEntryWithSyncIntentAsync(
            new EncryptedEntry(recordId, 2, WorkerEnvelope(workerId)), 1,
            Intent(WorkerIntentId(workerId), recordId, 1, 2, WorkerEnvelope(workerId)));
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable(ResultPathKey)!, applied ? "applied" : "stale");
    }

    private static string FindProjectDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.IntegrationTests.csproj"))) return directory.FullName;
        throw new DirectoryNotFoundException("O projeto IntegrationTests não foi encontrado.");
    }

    private static Guid WorkerIntentId(int workerId) => workerId == 0
        ? Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc")
        : Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    private static byte[] WorkerEnvelope(int workerId) => workerId == 0 ? [2, 10] : [2, 11];

    private static SyncOutboxItem Intent(Guid operationId, Guid recordId, long? expectedRevision, long revision, byte[] envelope) =>
        new(operationId, VaultRecordType.Entry,
            expectedRevision is null ? SyncOperationKind.Create : SyncOperationKind.Update,
            recordId, expectedRevision, revision, envelope, operationId, DateTimeOffset.UnixEpoch);
}
