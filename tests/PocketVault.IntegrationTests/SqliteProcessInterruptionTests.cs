// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SqliteProcessInterruptionTests
{
    private const string WorkerMode = "POCKETVAULT_SQLITE_CRASH_WORKER";
    private const string PipeNameKey = "POCKETVAULT_SQLITE_CRASH_PIPE";
    private const string DatabasePathKey = "POCKETVAULT_SQLITE_CRASH_DATABASE";
    private const string EntryIdKey = "POCKETVAULT_SQLITE_CRASH_ENTRY_ID";
    private const string TestName = "PocketVault.IntegrationTests.SqliteProcessInterruptionTests.Process_termination_rolls_back_uncommitted_vault_changes";
    private const string T13WorkerModeKey = "POCKETVAULT_T13_CRASH_WORKER";
    private const string T13DatabasePathKey = "POCKETVAULT_T13_CRASH_DATABASE";
    private const string T13PipeNameKey = "POCKETVAULT_T13_CRASH_PIPE";
    private const string RecoveryTestName = "PocketVault.IntegrationTests.SqliteProcessInterruptionTests.Recovery_process_termination_after_ef_save_changes_rolls_back_and_retry_commits";
    private const string SyncTestName = "PocketVault.IntegrationTests.SqliteProcessInterruptionTests.Sync_process_termination_after_ef_save_changes_rolls_back_and_retry_commits";
    private const byte WorkerReadySignal = 1;
    private const byte SaveChangesCompletedSignal = 2;
    private const byte OperationCompletedSignal = 3;

    [Fact]
    public async Task Process_termination_rolls_back_uncommitted_vault_changes()
    {
        if (Environment.GetEnvironmentVariable(WorkerMode) == "1")
        {
            await RunWorkerAsync();
            return;
        }

        var directory = Path.Combine(Path.GetTempPath(), "PocketVaultTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "synthetic-vault.db");
        var password = "synthetic master password"u8.ToArray();
        var pipeName = "PocketVaultTest-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Process? worker = null;

        try
        {
            var repository = new SqliteVaultRepository(databasePath);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            var created = await service.CreateEntryAsync(access,
                new LoginEntry(Guid.Empty, "Synthetic original", "synthetic@example.test", "synthetic-password",
                    "https://example.test", "Synthetic notes", null, [], false, 0));
            var before = Assert.Single(await repository.ReadEntriesAsync());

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
            start.ArgumentList.Add("test");
            start.ArgumentList.Add(projectFile);
            start.ArgumentList.Add("--configuration");
            start.ArgumentList.Add(configuration);
            start.ArgumentList.Add("--no-build");
            start.ArgumentList.Add("--no-restore");
            start.ArgumentList.Add("--verbosity");
            start.ArgumentList.Add("quiet");
            start.ArgumentList.Add("--filter");
            start.ArgumentList.Add("FullyQualifiedName=" + TestName);
            start.Environment[WorkerMode] = "1";
            start.Environment[PipeNameKey] = pipeName;
            start.Environment[DatabasePathKey] = databasePath;
            start.Environment[EntryIdKey] = created.Id.ToString("D");

            worker = Process.Start(start) ?? throw new InvalidOperationException("Could not start the SQLite interruption test process.");
            var standardOutput = worker.StandardOutput.ReadToEndAsync();
            var standardError = worker.StandardError.ReadToEndAsync();

            var connection = pipe.WaitForConnectionAsync(timeout.Token);
            var exit = worker.WaitForExitAsync();
            if (await Task.WhenAny(connection, exit) != connection)
            {
                await exit;
                _ = await standardOutput;
                _ = await standardError;
                throw new InvalidOperationException($"The SQLite interruption worker exited before opening its pipe (exit code {worker.ExitCode}).");
            }
            await connection;
            var marker = new byte[1];
            await pipe.ReadExactlyAsync(marker, timeout.Token);
            Assert.Equal(1, marker[0]);
            KillIfRunning(worker);
            await worker.WaitForExitAsync(timeout.Token);
            Assert.NotEqual(0, worker.ExitCode);

            var after = Assert.Single(await repository.ReadEntriesAsync());
            Assert.Equal(before.EntryId, after.EntryId);
            Assert.Equal(before.Revision, after.Revision);
            Assert.Equal(before.Envelope, after.Envelope);
            using var verifiedAccess = await service.OpenAsync(password);
            var opened = Assert.IsType<LoginEntry>(await service.ReadEntryAsync(verifiedAccess, created.Id));
            Assert.Equal("Synthetic original", opened.Name);
        }
        finally
        {
            if (worker is not null) KillIfRunning(worker);
            if (worker is not null) await worker.WaitForExitAsync();
            CryptographicOperations.ZeroMemory(password);
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }

    [Fact]
    public async Task Recovery_process_termination_after_ef_save_changes_rolls_back_and_retry_commits()
    {
        if (Environment.GetEnvironmentVariable(T13WorkerModeKey) == "recovery")
        {
            await RunRecoveryWorkerAsync();
            return;
        }

        var directory = CreateTemporaryDirectory("PocketVault-t13-recovery-tests");
        var databasePath = Path.Combine(directory, "synthetic-vault.db");
        var repository = new SqliteVaultRepository(databasePath);

        try
        {
            var header = CreateHeader();
            await repository.CreateAsync(header);
            var initial = await repository.ReadAsync();
            var initialKit = new RecoveryKitRecord(1, header.VaultId, header.VaultKeyId,
                Guid.Parse("11111111-1111-4111-8111-111111111111"), 1, Enumerable.Repeat((byte)0x41, 126).ToArray());
            Assert.True(await repository.TryCommitAsync(initial,
                new RecoveryKitReplacement(header with { SchemaVersion = 4 }, initialKit, null)));
            var before = await repository.ReadAsync();
            var replacement = RecoveryReplacement(before);

            await KillAtSaveChangesCompletedAsync(databasePath, "recovery", RecoveryTestName);

            var afterInterruption = await repository.ReadAsync();
            AssertHeaderEqual(before.Header, afterInterruption.Header);
            Assert.Equal(RecoveryKitCodec.Serialize(before.Kit!), RecoveryKitCodec.Serialize(afterInterruption.Kit!));

            Assert.True(await repository.TryCommitAsync(before, replacement));
            var committed = await repository.ReadAsync();
            AssertHeaderEqual(replacement.Header, committed.Header);
            Assert.Equal(RecoveryKitCodec.Serialize(replacement.Kit!), RecoveryKitCodec.Serialize(committed.Kit!));
        }
        finally
        {
            DeleteTemporaryDirectory(directory, "PocketVault-t13-recovery-tests");
        }
    }

    [Fact]
    public async Task Sync_process_termination_after_ef_save_changes_rolls_back_and_retry_commits()
    {
        if (Environment.GetEnvironmentVariable(T13WorkerModeKey) == "sync")
        {
            await RunSyncWorkerAsync();
            return;
        }

        var directory = CreateTemporaryDirectory("PocketVault-t13-sync-tests");
        var databasePath = Path.Combine(directory, "synthetic-vault.db");
        var repository = new SqliteVaultRepository(databasePath);
        var recordId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var initialIntent = CreateIntent(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"), recordId,
            expectedRevision: null, revision: 1, [1]);
        var replacement = new EncryptedEntry(recordId, 2, [2, 10]);
        var replacementIntent = CreateIntent(Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"), recordId,
            expectedRevision: 1, revision: replacement.Revision, replacement.Envelope);

        try
        {
            await repository.CreateAsync(CreateHeader());
            await repository.MigrateToSyncSchemaAsync();
            await repository.CreateEntryWithSyncIntentAsync(new EncryptedEntry(recordId, 1, [1]), initialIntent);
            await repository.MarkSyncIntentAsync(initialIntent.OperationId, SyncOutboxState.Applied);
            var beforeProjection = await repository.ReadEntryAsync(recordId);
            var beforeApplied = await repository.ReadSyncOutboxAsync(SyncOutboxState.Applied);
            Assert.NotNull(beforeProjection);
            Assert.Single(beforeApplied);
            Assert.Empty(await repository.ReadSyncOutboxAsync(SyncOutboxState.Pending));

            await KillAtSaveChangesCompletedAsync(databasePath, "sync", SyncTestName);

            var afterProjection = await repository.ReadEntryAsync(recordId);
            Assert.Equal(beforeProjection.Revision, afterProjection!.Revision);
            Assert.Equal(beforeProjection.Envelope, afterProjection.Envelope);
            Assert.Equal(beforeApplied.Select(item => item.OperationId),
                (await repository.ReadSyncOutboxAsync(SyncOutboxState.Applied)).Select(item => item.OperationId));
            Assert.Empty(await repository.ReadSyncOutboxAsync(SyncOutboxState.Pending));

            Assert.True(await repository.UpdateEntryWithSyncIntentAsync(replacement, 1, replacementIntent));
            var committedProjection = await repository.ReadEntryAsync(recordId);
            Assert.Equal(replacement.Revision, committedProjection!.Revision);
            Assert.Equal(replacement.Envelope, committedProjection.Envelope);
            var committedIntent = Assert.Single(await repository.ReadSyncOutboxAsync(SyncOutboxState.Pending));
            Assert.Equal(replacementIntent.OperationId, committedIntent.OperationId);
            Assert.Equal(replacementIntent.RecordId, committedIntent.RecordId);
            Assert.Equal(replacementIntent.ExpectedRevision, committedIntent.ExpectedRevision);
            Assert.Equal(replacementIntent.Envelope, committedIntent.Envelope);
        }
        finally
        {
            DeleteTemporaryDirectory(directory, "PocketVault-t13-sync-tests");
        }
    }

    private static async Task RunWorkerAsync()
    {
        var pipeName = Environment.GetEnvironmentVariable(PipeNameKey)!;
        var databasePath = Environment.GetEnvironmentVariable(DatabasePathKey)!;
        var entryId = Guid.Parse(Environment.GetEnvironmentVariable(EntryIdKey)!);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(timeout.Token);
        var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync(timeout.Token);
        await using var transaction = connection.BeginTransaction();

        var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE entries SET revision = revision + 1, envelope = $envelope WHERE entry_id = $id;";
        update.Parameters.AddWithValue("$envelope", "uncommitted synthetic ciphertext"u8.ToArray());
        update.Parameters.AddWithValue("$id", entryId.ToByteArray(bigEndian: true));
        Assert.Equal(1, await update.ExecuteNonQueryAsync(timeout.Token));

        var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO entries (entry_id, revision, envelope) VALUES ($id, 1, $envelope);";
        insert.Parameters.AddWithValue("$id", Guid.NewGuid().ToByteArray(bigEndian: true));
        insert.Parameters.AddWithValue("$envelope", "uncommitted synthetic row"u8.ToArray());
        await insert.ExecuteNonQueryAsync(timeout.Token);

        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
        await pipe.FlushAsync(timeout.Token);
        await Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token);
    }

    private static async Task RunRecoveryWorkerAsync()
    {
        await using var pipe = await ConnectToT13PipeAsync();
        using var observer = new EfSaveChangesPauseObserver(
            Environment.GetEnvironmentVariable(T13DatabasePathKey)!, pipe);
        var repository = new SqliteVaultRepository(Environment.GetEnvironmentVariable(T13DatabasePathKey)!);
        var expected = await repository.ReadAsync();
        var committed = await repository.TryCommitAsync(expected, RecoveryReplacement(expected));
        await WriteSignalAsync(pipe, committed ? OperationCompletedSignal : (byte)0);
    }

    private static async Task RunSyncWorkerAsync()
    {
        await using var pipe = await ConnectToT13PipeAsync();
        using var observer = new EfSaveChangesPauseObserver(
            Environment.GetEnvironmentVariable(T13DatabasePathKey)!, pipe);
        var repository = new SqliteVaultRepository(Environment.GetEnvironmentVariable(T13DatabasePathKey)!);
        var recordId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var replacement = new EncryptedEntry(recordId, 2, [2, 10]);
        var intent = CreateIntent(Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"), recordId,
            expectedRevision: 1, revision: replacement.Revision, replacement.Envelope);
        var committed = await repository.UpdateEntryWithSyncIntentAsync(replacement, 1, intent);
        await WriteSignalAsync(pipe, committed ? OperationCompletedSignal : (byte)0);
    }

    private static async Task<NamedPipeClientStream> ConnectToT13PipeAsync()
    {
        var pipe = new NamedPipeClientStream(".", Environment.GetEnvironmentVariable(T13PipeNameKey)!,
            PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await pipe.ConnectAsync(timeout.Token);
        await WriteSignalAsync(pipe, WorkerReadySignal, timeout.Token);
        return pipe;
    }

    private static async Task WriteSignalAsync(Stream stream, byte signal, CancellationToken cancellationToken = default)
    {
        await stream.WriteAsync(new[] { signal }, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static async Task KillAtSaveChangesCompletedAsync(string databasePath, string mode, string testName)
    {
        var pipeName = "PocketVaultT13-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var worker = StartT13Worker(databasePath, pipeName, mode, testName);
        var stdout = DrainOutputAsync(worker.StandardOutput);
        var stderr = DrainOutputAsync(worker.StandardError);

        try
        {
            var connection = pipe.WaitForConnectionAsync(timeout.Token);
            var exit = worker.WaitForExitAsync();
            if (await Task.WhenAny(connection, exit) != connection)
            {
                await exit;
                throw new InvalidOperationException($"O worker T13 terminou antes do pipe (código {worker.ExitCode}).");
            }
            await connection;
            var signal = new byte[1];
            await pipe.ReadExactlyAsync(signal, timeout.Token);
            Assert.Equal(WorkerReadySignal, signal[0]);

            var saveChangesCompleted = pipe.ReadExactlyAsync(signal, timeout.Token).AsTask();
            if (await Task.WhenAny(saveChangesCompleted, exit) != saveChangesCompleted)
            {
                await exit;
                throw new InvalidOperationException($"O worker T13 terminou sem observar SaveChangesCompleted (código {worker.ExitCode}).");
            }
            await saveChangesCompleted;
            Assert.Equal(SaveChangesCompletedSignal, signal[0]);
            KillIfRunning(worker);
            await worker.WaitForExitAsync(timeout.Token);
            Assert.NotEqual(0, worker.ExitCode);
        }
        finally
        {
            KillIfRunning(worker);
            await worker.WaitForExitAsync();
            _ = await stdout;
            _ = await stderr;
        }
    }

    private static Process StartT13Worker(string databasePath, string pipeName, string mode, string testName)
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
                     "--verbosity", "quiet", "--filter", "FullyQualifiedName=" + testName })
            start.ArgumentList.Add(argument);
        start.Environment[T13WorkerModeKey] = mode;
        start.Environment[T13DatabasePathKey] = databasePath;
        start.Environment[T13PipeNameKey] = pipeName;
        return Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar o worker T13.");
    }

    private static async Task<string> DrainOutputAsync(StreamReader reader)
    {
        var output = new System.Text.StringBuilder(4096);
        var buffer = new char[1024];
        int read;
        while ((read = await reader.ReadAsync(buffer)) != 0)
            if (output.Length < 4096) output.Append(buffer, 0, Math.Min(read, 4096 - output.Length));
        return output.ToString();
    }

    private static RecoveryKitReplacement RecoveryReplacement(RecoveryKitState expected) =>
        new(expected.Header with { WrappedVaultKey = [4, 5, 6] },
            new RecoveryKitRecord(1, expected.Header.VaultId, expected.Header.VaultKeyId,
                Guid.Parse("22222222-2222-4222-8222-222222222222"), expected.Kit!.Generation + 1,
                Enumerable.Repeat((byte)0xA2, 126).ToArray()), null);

    private static void AssertHeaderEqual(VaultHeader expected, VaultHeader actual)
    {
        Assert.Equal(expected.FormatVersion, actual.FormatVersion);
        Assert.Equal(expected.SchemaVersion, actual.SchemaVersion);
        Assert.Equal(expected.VaultId, actual.VaultId);
        Assert.Equal(expected.KdfAlgorithm, actual.KdfAlgorithm);
        Assert.Equal(expected.KdfParameters, actual.KdfParameters);
        Assert.Equal(expected.Salt, actual.Salt);
        Assert.Equal(expected.VaultKeyId, actual.VaultKeyId);
        Assert.Equal(expected.WrappedVaultKey, actual.WrappedVaultKey);
    }

    private static VaultHeader CreateHeader() => new(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
        new KdfParameters(65536, 3, 1), new byte[16], Guid.NewGuid(), [1, 2, 3]);

    private static SyncOutboxItem CreateIntent(Guid operationId, Guid recordId, long? expectedRevision,
        long revision, byte[] envelope) => new(operationId, VaultRecordType.Entry,
            expectedRevision is null ? SyncOperationKind.Create : SyncOperationKind.Update,
            recordId, expectedRevision, revision, envelope, operationId, DateTimeOffset.UnixEpoch);

    private static string CreateTemporaryDirectory(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), name, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTemporaryDirectory(string path, string parentName)
    {
        var fullPath = Path.GetFullPath(path);
        var temporaryRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), parentName));
        if (Directory.Exists(fullPath)
            && string.Equals(Path.GetDirectoryName(fullPath), temporaryRoot, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(Path.GetFileName(fullPath), "N", out _))
            TestDirectory.Delete(fullPath);
    }

    private sealed class EfSaveChangesPauseObserver : IDisposable
    {
        private readonly string _databasePath;
        private readonly NamedPipeClientStream _pipe;
        private readonly List<IDisposable> _subscriptions = [];
        private readonly ManualResetEventSlim _hold = new(false);
        private readonly IDisposable _allListeners;
        private int _paused;

        public EfSaveChangesPauseObserver(string databasePath, NamedPipeClientStream pipe)
        {
            _databasePath = Path.GetFullPath(databasePath);
            _pipe = pipe;
            _allListeners = DiagnosticListener.AllListeners.Subscribe(new DelegateObserver<DiagnosticListener>(Subscribe));
        }

        private void Subscribe(DiagnosticListener listener) => _subscriptions.Add(listener.Subscribe(
            new DelegateObserver<KeyValuePair<string, object?>>(OnEvent),
            (eventName, _, _) => eventName == CoreEventId.SaveChangesCompleted.Name));

        private void OnEvent(KeyValuePair<string, object?> eventData)
        {
            if (eventData.Value is not SaveChangesCompletedEventData saveChanges
                || saveChanges.EntitiesSavedCount == 0
                || saveChanges.Context is not { } context
                || context.Database.CurrentTransaction is null
                || !string.Equals(Path.GetFullPath(context.Database.GetDbConnection().DataSource),
                    _databasePath, StringComparison.OrdinalIgnoreCase)
                || Interlocked.Exchange(ref _paused, 1) != 0)
                return;

            _pipe.WriteByte(SaveChangesCompletedSignal);
            _pipe.Flush();
            _hold.Wait(TimeSpan.FromMinutes(2));
        }

        public void Dispose()
        {
            _allListeners.Dispose();
            foreach (var subscription in _subscriptions) subscription.Dispose();
            _hold.Dispose();
        }
    }

    private sealed class DelegateObserver<T>(Action<T> onNext) : IObserver<T>
    {
        public void OnCompleted() { }
        public void OnError(Exception error) => throw error;
        public void OnNext(T value) => onNext(value);
    }

    private static string FindProjectDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.IntegrationTests.csproj")))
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
