// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Import;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Import;
using PocketVault.Application.Lifecycle;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Cancelling an import, end to end against a real vault. A cancelled import stops reading at the
/// token, keeps what was already written (no rollback), reports the real counts and says it was
/// cancelled. Every export here is synthetic and every host uses the reserved .invalid domain.
/// </summary>
public sealed class CsvImportCancellationTests : IDisposable
{
    private const string GoogleHeader = "name,url,username,password,note";

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CancellingBeforeTheFirstRowImportsNothingAndSaysCancelled()
    {
        var csv = WriteCsv(Rows(50));
        var (session, entries, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var report = await importer.ImportAsync(session, csv, cancellationToken: cancellation.Token);

        Assert.True(report.Cancelled);
        Assert.Equal(ImportFormat.GooglePasswordManager, report.Format);
        Assert.Equal(0, report.Processed);
        Assert.Equal(0, report.Imported);
        Assert.Empty(await entries.ReadEntriesAsync(session));
        vault.Dispose();
    }

    /// <summary>Once the token is observed, not one more row is read: the count stops exactly where it was.</summary>
    [Fact]
    public async Task CancellingDuringAnImportStopsAtTheTokenAndReportsTheRealCounts()
    {
        const int total = 500;
        var csv = WriteCsv(Rows(total));
        var (session, entries, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();
        var observedAtCancel = -1;
        var reportsAfterCancel = 0;
        var progress = new InlineProgress(value =>
        {
            if (cancellation.IsCancellationRequested) { reportsAfterCancel++; return; }
            if (value.Processed < 60) return;
            observedAtCancel = value.Processed;
            cancellation.Cancel();
        });

        var report = await importer.ImportAsync(session, csv, progress, cancellationToken: cancellation.Token);

        Assert.True(report.Cancelled);
        Assert.True(observedAtCancel > 0);
        Assert.Equal(observedAtCancel, report.Processed);
        Assert.Equal(0, reportsAfterCancel);
        Assert.True(report.Processed < total);
        Assert.Equal(report.Imported, (await entries.ReadEntriesAsync(session)).Count);
        vault.Dispose();
    }

    /// <summary>Batches already committed stay in the vault: cancelling is not a rollback.</summary>
    [Fact]
    public async Task EntriesPersistedBeforeTheCancellationStayInTheVault()
    {
        const int batchSize = 10;
        var csv = WriteCsv(Rows(400));
        var (session, entries, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();
        var progress = new InlineProgress(value => { if (value.Processed >= 125 && !cancellation.IsCancellationRequested) cancellation.Cancel(); });

        var report = await importer.ImportAsync(session, csv, progress, batchSize, cancellation.Token);

        Assert.True(report.Cancelled);
        Assert.True(report.Imported > batchSize * 10, $"só {report.Imported} importadas");
        var stored = await entries.ReadEntriesAsync(session);
        Assert.Equal(report.Imported, stored.Count);
        Assert.All(stored, entry => Assert.StartsWith("synthetic-", entry.Password));
        vault.Dispose();
    }

    [Fact]
    public async Task DuplicatesAndRejectionsCountedBeforeTheCancellationAreKept()
    {
        var huge = new string('p', 5000);
        var rows = new List<string>
        {
            "Conta A,https://a.example.invalid,user.a,synthetic-a,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-a2,",
            $"Longa,https://l.example.invalid,user.l,{huge},",
            "Conta B,https://b.example.invalid,user.b,synthetic-b,",
            "Conta B bis,https://b.example.invalid,user.b,synthetic-b2,"
        };
        rows.AddRange(Rows(300));
        var csv = WriteCsv([.. rows]);
        var (session, entries, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();
        var progress = new InlineProgress(value => { if (value.Processed >= 40 && !cancellation.IsCancellationRequested) cancellation.Cancel(); });

        var report = await importer.ImportAsync(session, csv, progress, cancellationToken: cancellation.Token);

        Assert.True(report.Cancelled);
        Assert.Equal(2, report.SkippedDuplicates);
        Assert.Equal(1, report.Rejected);
        Assert.Equal(report.Imported + 3, report.Processed);
        Assert.Equal(report.Imported, (await entries.ReadEntriesAsync(session)).Count);
        Assert.DoesNotContain(report.Rejections, rejection => rejection.ToString().Contains("ppppp"));
        vault.Dispose();
    }

    [Fact]
    public async Task AnImportThatIsNotCancelledStillCompletes()
    {
        var csv = WriteCsv(Rows(300));
        var (session, entries, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();

        var report = await importer.ImportAsync(session, csv, new InlineProgress(_ => { }), cancellationToken: cancellation.Token);

        Assert.False(report.Cancelled);
        Assert.Equal(300, report.Imported);
        Assert.Equal(300, report.Processed);
        Assert.Equal(300, (await entries.ReadEntriesAsync(session)).Count);
        vault.Dispose();
    }

    /// <summary>A real error is never turned into a cancellation, even when the token is also cancelled.</summary>
    [Fact]
    public async Task AnUnrecognisedFileIsStillAnErrorWhenTheTokenIsCancelled()
    {
        var directory = Path.Combine(_root, "source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var csv = Path.Combine(directory, "export.csv");
        File.WriteAllText(csv, "coluna1,coluna2\nsynthetic-secret,b\n", new UTF8Encoding(false));
        var (session, entries, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(session, csv, cancellationToken: cancellation.Token));
        Assert.Empty(await entries.ReadEntriesAsync(session));
        vault.Dispose();
    }

    /// <summary>
    /// Locking the vault mid-import cancels the session's own token, not the caller's. That is a
    /// failure, and it must surface as one instead of a tidy "cancelled" report.
    /// </summary>
    [Fact]
    public async Task ALockDuringTheImportIsAFailureNotACancellation()
    {
        var csv = WriteCsv(Rows(400));
        var (session, _, importer, vault) = await OpenVaultAsync();
        using var cancellation = new CancellationTokenSource();
        var locked = false;
        var progress = new InlineProgress(value =>
        {
            if (locked || value.Processed < 50) return;
            locked = true;
            _ = ((Closer)vault).Sessions.LockAsync();
        });

        var error = await Record.ExceptionAsync(() => importer.ImportAsync(session, csv, progress, cancellationToken: cancellation.Token));

        Assert.True(locked);
        Assert.NotNull(error);
        Assert.False(cancellation.IsCancellationRequested);
        vault.Dispose();
    }

    private static string[] Rows(int count) =>
        [.. Enumerable.Range(0, count).Select(index => $"Conta {index},https://h{index}.example.invalid,user.{index},synthetic-{index},")];

    private string WriteCsv(params string[] rows)
    {
        var directory = Path.Combine(_root, "source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "export.csv");
        File.WriteAllText(path, string.Join("\n", [GoogleHeader, .. rows]) + "\n", new UTF8Encoding(false));
        return path;
    }

    private async Task<(IVaultSession Session, SessionVaultService Entries, CsvVaultImporter Importer, IDisposable Vault)> OpenVaultAsync()
    {
        var directory = Path.Combine(_root, "vault", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var repository = new SqliteVaultRepository(Path.Combine(directory, "vault.db"));
        var vaultService = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());

        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vaultService.CreateAsync(password);
            var coordinator = new ApplicationOperationCoordinator();
            var sessions = new VaultSessionManager(vaultService);
            var session = await sessions.UnlockAsync(password);
            var entries = new SessionVaultService(vaultService, coordinator);
            return (session, entries, new CsvVaultImporter(entries, new PocketVault.Infrastructure.Import.FileImportOpener()), new Closer(sessions, coordinator));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    /// <summary>Runs the callback on the importer's own thread, at the moment the row is counted.</summary>
    private sealed class InlineProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => report(value);
    }

    private sealed class Closer(VaultSessionManager sessions, ApplicationOperationCoordinator coordinator) : IDisposable
    {
        public VaultSessionManager Sessions => sessions;

        public void Dispose()
        {
            sessions.DisposeAsync().AsTask().GetAwaiter().GetResult();
            coordinator.Dispose();
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }
}
