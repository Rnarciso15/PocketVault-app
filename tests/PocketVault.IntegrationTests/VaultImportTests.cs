// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Exercises the batched import path against a real SQLite vault. Every credential here is
/// synthetic and every host uses the reserved .invalid top-level domain.
/// </summary>
public sealed class VaultImportTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ImportsEveryEntryWithAFreshIdentityAndAnOpaqueRevision()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            var written = await service.ImportEntriesAsync(access, Rows(250), batchSize: 200, written: null);

            Assert.Equal(250, written);
            var stored = await service.ReadEntriesAsync(access);
            Assert.Equal(250, stored.Count);
            // A revisão deixou de ser um contador (ADR-0014): é aleatória, e o que importa é
            // ser válida e não repetir — um contador daria 1 a toda a gente.
            Assert.All(stored, entry => Assert.InRange(entry.Revision, 1L, (1L << 62)));
            Assert.True(stored.Select(entry => entry.Revision).Distinct().Count() > stored.Count / 2);
            Assert.Equal(250, stored.Select(entry => entry.Id).Distinct().Count());
            Assert.DoesNotContain(stored, entry => entry.Id == Guid.Empty);

            var sample = stored.Single(entry => entry.Name == "Synthetic 7");
            Assert.Equal("synthetic-password-7", sample.Password);
            Assert.Equal("https://host7.example.invalid", sample.Url);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task WritesTheRemainderAfterTheLastFullBatch()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            // 401 over a batch of 200 is two full batches and a remainder of one.
            var written = await service.ImportEntriesAsync(access, Rows(401), batchSize: 200, written: null);

            Assert.Equal(401, written);
            Assert.Equal(401, (await service.ReadEntriesAsync(access)).Count);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ReportsTheRunningTotalOncePerBatch()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            var reports = new List<int>();
            var reportsGate = new object();
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var progress = new Progress<int>(value =>
            {
                lock (reportsGate)
                {
                    reports.Add(value);
                    if (reports.Count == 3) completed.TrySetResult();
                }
            });

            await service.ImportEntriesAsync(access, Rows(250), batchSize: 100, written: progress);

            // Progress<T> marshals through the synchronisation context. A fixed delay flakes
            // under a busy test host, so wait for the exact contract we are asserting.
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(2));
            lock (reportsGate) Assert.Equal([100, 200, 250], reports);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AnEmptySequenceWritesNothing()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            Assert.Equal(0, await service.ImportEntriesAsync(access, Rows(0), batchSize: 200, written: null));
            Assert.Empty(await service.ReadEntriesAsync(access));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task CancellingKeepsEveryCommittedBatchAndLosesOnlyTheOneInFlight()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            using var cancellation = new CancellationTokenSource();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.ImportEntriesAsync(access, RowsCancellingAt(250, cancellation), batchSize: 100, written: null, cancellation.Token));

            // Two batches of a hundred committed; the fifty still in the chunk are gone.
            var stored = await service.ReadEntriesAsync(access);
            Assert.Equal(200, stored.Count);
            // A revisão deixou de ser um contador (ADR-0014): é aleatória, e o que importa é
            // ser válida e não repetir — um contador daria 1 a toda a gente.
            Assert.All(stored, entry => Assert.InRange(entry.Revision, 1L, (1L << 62)));
            Assert.True(stored.Select(entry => entry.Revision).Distinct().Count() > stored.Count / 2);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AnInvalidEntryFailsTheImportButLeavesEarlierBatchesCommitted()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            await Assert.ThrowsAsync<VaultFormatException>(() =>
                service.ImportEntriesAsync(access, RowsWithBlankNameAt(150), batchSize: 100, written: null));

            Assert.Equal(100, (await service.ReadEntriesAsync(access)).Count);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task RejectsANonPositiveBatchSize()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                service.ImportEntriesAsync(access, Rows(1), batchSize: 0, written: null));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ImportingTwiceKeepsBothCopiesBecauseDeduplicationIsNotThisLayersJob()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = CreateVault();
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            await service.ImportEntriesAsync(access, Rows(10), batchSize: 200, written: null);
            await service.ImportEntriesAsync(access, Rows(10), batchSize: 200, written: null);

            // The engine writes what it is handed; skipping duplicates belongs to the importer.
            Assert.Equal(20, (await service.ReadEntriesAsync(access)).Count);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private VaultService CreateVault()
    {
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(Path.Combine(_directory, "vault.db"));
        return new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
    }

    private static LoginEntry Row(int index) => new(
        Guid.Empty, $"Synthetic {index}", $"user{index}@example.invalid", $"synthetic-password-{index}",
        $"https://host{index}.example.invalid", "", null, [], false, 0);

    private static async IAsyncEnumerable<LoginEntry> Rows(int count)
    {
        for (var index = 0; index < count; index++)
        {
            yield return Row(index);
            await Task.Yield();
        }
    }

    private static async IAsyncEnumerable<LoginEntry> RowsCancellingAt(
        int cancelAt, CancellationTokenSource cancellation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var index = 0; ; index++)
        {
            if (index == cancelAt) cancellation.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            yield return Row(index);
            await Task.Yield();
        }
    }

    private static async IAsyncEnumerable<LoginEntry> RowsWithBlankNameAt(int badIndex)
    {
        for (var index = 0; index <= badIndex; index++)
        {
            yield return index == badIndex ? Row(index) with { Name = "   " } : Row(index);
            await Task.Yield();
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
