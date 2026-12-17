// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Application.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Lifecycle;
using PocketVault.Application.Lifecycle;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;
using PocketVault.App.Presentation;

namespace PocketVault.PerformanceHarness;

internal static class Program
{
    private static readonly byte[] SyntheticPassword = "performance-only-synthetic-master"u8.ToArray();
    private static readonly int[] DatasetSizes = [10, 500, 5_000];

    public static async Task<int> Main(string[] args)
    {
        var target = args.SkipWhile(argument => !string.Equals(argument, "--target", StringComparison.OrdinalIgnoreCase))
            .Skip(1).FirstOrDefault() ?? "removable";
        var requestedSizes = args.SkipWhile(argument => !string.Equals(argument, "--sizes", StringComparison.OrdinalIgnoreCase))
            .Skip(1).FirstOrDefault();
        var sizes = requestedSizes is null
            ? DatasetSizes
            : requestedSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value => int.TryParse(value, out var size) ? size : 0)
                .Where(size => DatasetSizes.Contains(size)).Distinct().ToArray();
        if (target is not ("removable" or "local") || sizes.Length == 0)
        {
            Console.Error.WriteLine("Usage: --target removable|local [--sizes 10,500,5000]");
            return 2;
        }

        // O modo local não herda o caminho profundo do checkout; o removível fica junto ao executável.
        var root = target == "local"
            ? Path.Combine(Path.GetTempPath(), "PocketVault.PerformanceHarness")
            : Path.Combine(AppContext.BaseDirectory, ".performance-harness");
        var runRoot = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runRoot);
        Console.WriteLine($"target={target}; datasets={string.Join(',', sizes)}; synthetic-only=true");
        try
        {
            foreach (var size in sizes)
                await MeasureDatasetAsync(runRoot, size);
            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(SyntheticPassword);
            if (Directory.Exists(runRoot)) Directory.Delete(runRoot, recursive: true);
        }
    }

    private static async Task MeasureDatasetAsync(string runRoot, int count)
    {
        var scenarioRoot = Path.Combine(runRoot, $"dataset-{count}");
        Directory.CreateDirectory(scenarioRoot);
        var databasePath = Path.Combine(scenarioRoot, "data", "vault.db");
        var backupPath = Path.Combine(scenarioRoot, "backups");
        var repository = new SqliteVaultRepository(databasePath);
        var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        var create = await TimedAsync(() => service.CreateAsync(SyntheticPassword));
        using var access = await service.OpenAsync(SyntheticPassword);

        var writes = await TimedAsync(async () =>
        {
            for (var index = 0; index < count; index++)
                await service.CreateEntryAsync(access, SyntheticEntry(index));
        });
        var sqlite = await MeasureSqliteAsync(databasePath);

        using var operations = new ApplicationOperationCoordinator();
        var counting = new CountingVaultService(service);
        await using var sessionManager = new VaultSessionManager(counting);
        var sessionService = new SessionVaultService(counting, operations);
        var unlock = await TimedAsync(() => sessionManager.UnlockAsync(SyntheticPassword));
        var session = unlock.Value;

        var firstProjection = await TimedAsync(() => sessionService.ReadSessionProjectionsAsync(session));
        var favoriteLayout = await MeasureFavoritesLayoutAsync(Math.Min(count, 5_000));
        var query = await TimedAsync(() => Task.FromResult(Filter(firstProjection.Value, "account-00007")));
        if (query.Value.Count != 1)
            throw new InvalidOperationException("Synthetic search probe did not find exactly one entry.");
        var noResult = await TimedAsync(() => Task.FromResult(Filter(firstProjection.Value, "no-such-synthetic-account")));
        if (noResult.Value.Count != 0)
            throw new InvalidOperationException("Synthetic no-result probe unexpectedly found an entry.");
        var warmProjection = await TimedAsync(() => sessionService.ReadSessionProjectionsAsync(session));
        var readsAfterWarm = counting.ReadEntriesCalls;
        sessionService.ClearSessionProjection(session);
        var invalidatedProjection = await TimedAsync(() => sessionService.ReadSessionProjectionsAsync(session));
        var readsAfterInvalidation = counting.ReadEntriesCalls;

        var update = await TimedAsync(async () =>
        {
            var entry = await service.ReadEntryAsync(access, firstProjection.Value[0].Id) ?? throw new InvalidOperationException();
            await service.UpdateEntryAsync(access, entry with { Notes = "synthetic-update" });
        });
        var delete = await TimedAsync(() => service.DeleteEntryAsync(access, firstProjection.Value[^1].Id, firstProjection.Value[^1].Revision));

        var backups = new CoordinatedBackupService(new SqliteBackupService(databasePath, backupPath), operations);
        var backup = await TimedAsync(() => backups.CreateAsync());
        var restore = await TimedAsync(() => backups.RestoreAsync(backup.Value.FileName, confirmed: true));

        var beforeLock = Snapshot();
        sessionService.ClearSessionProjection(session);
        await sessionManager.LockAsync();
        var afterLock = Snapshot();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        var afterDiagnosticGc = Snapshot();

        Console.WriteLine(string.Join("; ", new[]
        {
            $"dataset={count}",
            $"createVaultMs={create.Milliseconds:F1}",
            $"writeAllMs={writes.Milliseconds:F1}",
            $"sqliteOpenMs={sqlite.OpenMilliseconds:F3}",
            $"sqlitePragmasMs={sqlite.PragmaMilliseconds:F3}",
            $"sqliteFirstQueryMs={sqlite.FirstQueryMilliseconds:F3}",
            $"unlockMs={unlock.Milliseconds:F1}",
            $"projectionFirstMs={firstProjection.Milliseconds:F1}",
            $"projectionWarmMs={warmProjection.Milliseconds:F1}",
            $"projectionAfterInvalidateMs={invalidatedProjection.Milliseconds:F1}",
            $"favoritesLayout={favoriteLayout}",
            $"globalDecryptReads=first:1,warm:{readsAfterWarm - 1},invalidated:{readsAfterInvalidation - readsAfterWarm}",
            $"queryMs={query.Milliseconds:F3}",
            $"queryMatches={query.Value.Count}",
            $"noResultMs={noResult.Milliseconds:F3}",
            $"updateMs={update.Milliseconds:F1}",
            $"deleteMs={delete.Milliseconds:F1}",
            $"backupMs={backup.Milliseconds:F1}",
            $"restoreMs={restore.Milliseconds:F1}",
            $"memoryBeforeLock={beforeLock}",
            $"memoryAfterLock={afterLock}",
            $"memoryAfterDiagnosticGc={afterDiagnosticGc}"
        }));
    }

    private static IReadOnlyList<SessionEntryProjection> Filter(IReadOnlyList<SessionEntryProjection> source, string query) =>
        source.Where(entry => entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || entry.Username.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || (entry.Category?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)).ToArray();

    private static LoginEntry SyntheticEntry(int index) => new(
        Guid.NewGuid(),
        $"account-{index:D5}",
        $"user-{index % 97:D2}@synthetic.invalid",
        $"synthetic-secret-{index:D5}",
        index % 3 == 0 ? $"https://service-{index % 31}.synthetic.invalid" : string.Empty,
        $"synthetic-notes-{index % 19}",
        index % 7 == 0 ? null : $"folder-{index % 11:D2}",
        [$"tag-{index % 13:D2}", $"group-{index % 5:D2}"],
        index % 4 == 0,
        0);

    private static async Task<Timed<T>> TimedAsync<T>(Func<Task<T>> action)
    {
        var stopwatch = Stopwatch.StartNew();
        var value = await action();
        return new Timed<T>(value, stopwatch.Elapsed.TotalMilliseconds);
    }

    private static async Task<SqliteMeasurement> MeasureSqliteAsync(string databasePath)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString());
        try
        {
            var stopwatch = Stopwatch.StartNew();
            await connection.OpenAsync();
            var open = stopwatch.Elapsed.TotalMilliseconds;
            var pragma = connection.CreateCommand();
            stopwatch.Restart();
            pragma.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync();
            var pragmas = stopwatch.Elapsed.TotalMilliseconds;
            var query = connection.CreateCommand();
            stopwatch.Restart();
            query.CommandText = "SELECT COUNT(*) FROM entries;";
            _ = await query.ExecuteScalarAsync();
            return new SqliteMeasurement(open, pragmas, stopwatch.Elapsed.TotalMilliseconds);
        }
        finally { await connection.DisposeAsync(); }
    }

    private static Task<string> MeasureFavoritesLayoutAsync(int count)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var panel = new ResponsiveCardPanel { Gap = 12 };
                for (var index = 0; index < count; index++) panel.Children.Add(new Border { Width = 240, Height = 164 });
                var stopwatch = Stopwatch.StartNew();
                panel.Measure(new Size(1_180, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 1_180, panel.DesiredSize.Height));
                var initial = stopwatch.Elapsed.TotalMilliseconds;
                stopwatch.Restart();
                panel.Measure(new Size(900, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 900, panel.DesiredSize.Height));
                completion.TrySetResult($"count:{count},openMs:{initial:F1},resizeMs:{stopwatch.Elapsed.TotalMilliseconds:F1}");
            }
            catch (Exception exception) { completion.TrySetException(exception); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static async Task<Timed<bool>> TimedAsync(Func<Task> action)
    {
        var stopwatch = Stopwatch.StartNew();
        await action();
        return new Timed<bool>(true, stopwatch.Elapsed.TotalMilliseconds);
    }

    private static string Snapshot()
    {
        using var process = Process.GetCurrentProcess();
        var gc = GC.GetGCMemoryInfo();
        return $"ws={process.WorkingSet64 / 1024 / 1024}MB,private={process.PrivateMemorySize64 / 1024 / 1024}MB,heap={gc.HeapSizeBytes / 1024 / 1024}MB,fragmented={gc.FragmentedBytes / 1024 / 1024}MB,g0={GC.CollectionCount(0)},g1={GC.CollectionCount(1)},g2={GC.CollectionCount(2)}";
    }

    private sealed record Timed<T>(T Value, double Milliseconds);
    private sealed record SqliteMeasurement(double OpenMilliseconds, double PragmaMilliseconds, double FirstQueryMilliseconds);

    private sealed class CountingVaultService(IVaultService inner) : IVaultService
    {
        public int ReadEntriesCalls { get; private set; }
        public Task CreateAsync(ReadOnlyMemory<byte> password, CancellationToken token = default) => inner.CreateAsync(password, token);
        public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> password, CancellationToken token = default) => inner.OpenAsync(password, token);
        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> current, ReadOnlyMemory<byte> replacement, CancellationToken token = default) => inner.ChangeMasterPasswordAsync(access, current, replacement, token);
        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken token = default) { ReadEntriesCalls++; return inner.ReadEntriesAsync(access, token); }
        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid id, CancellationToken token = default) => inner.ReadEntryAsync(access, id, token);
        public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken token = default) => inner.CreateEntryAsync(access, entry, token);
        public Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken token = default) => inner.ImportEntriesAsync(access, entries, batchSize, written, token);
        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken token = default) => inner.UpdateEntryAsync(access, entry, token);
        public Task DeleteEntryAsync(VaultAccess access, Guid id, long revision, CancellationToken token = default) => inner.DeleteEntryAsync(access, id, revision, token);
    }
}
