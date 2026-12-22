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
/// End to end: a synthetic export on disk, through the importer, into a real vault. Every
/// credential is generated here and every host uses the reserved .invalid domain.
/// </summary>
public sealed class CsvImportTests : IDisposable
{
    private const string GoogleHeader = "name,url,username,password,note";
    private const string IcloudHeader = "Title,URL,Username,Password,Notes,OTPAuth";

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ImportsAGoogleExportAndRoundTripsThePasswords()
    {
        var csv = WriteCsv(GoogleHeader,
            "Conta A,https://a.example.invalid,user.a,synthetic-a,nota A",
            "Conta B,https://b.example.invalid,user.b,synthetic-b,");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(ImportFormat.GooglePasswordManager, report.Format);
        Assert.Equal(2, report.Imported);
        Assert.Equal(0, report.SkippedDuplicates);
        Assert.Equal(0, report.Rejected);
        Assert.False(report.Cancelled);

        var stored = await entries.ReadEntriesAsync(session);
        Assert.Equal(2, stored.Count);
        var a = stored.Single(e => e.Name == "Conta A");
        Assert.Equal("synthetic-a", a.Password);
        Assert.Equal("nota A", a.Notes);
        Assert.Null(a.Category);
        Assert.Empty(a.Tags);
        Assert.False(a.IsFavorite);
        vault.Dispose();
    }

    [Fact]
    public async Task ImportingTheSameFileTwiceSkipsEverySecondCopy()
    {
        var csv = WriteCsv(GoogleHeader,
            "Conta A,https://a.example.invalid,user.a,synthetic-a,",
            "Conta B,https://b.example.invalid,user.b,synthetic-b,");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        await importer.ImportAsync(session, csv);
        var second = await importer.ImportAsync(session, csv);

        Assert.Equal(0, second.Imported);
        Assert.Equal(2, second.SkippedDuplicates);
        Assert.Equal(2, (await entries.ReadEntriesAsync(session)).Count);
        vault.Dispose();
    }

    [Fact]
    public async Task ADuplicateInsideOneFileIsSkippedToo()
    {
        var csv = WriteCsv(GoogleHeader,
            "Primeira,https://a.example.invalid/login,user.a,synthetic-1,",
            "Segunda,https://a.example.invalid/outra-pagina,user.a,synthetic-2,");

        var (session, _, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(1, report.Imported);
        Assert.Equal(1, report.SkippedDuplicates);
        vault.Dispose();
    }

    [Fact]
    public async Task HostAndUserNameAreComparedWithoutCaseSensitivity()
    {
        var csv = WriteCsv(GoogleHeader,
            "Primeira,https://a.example.invalid,User.A,synthetic-1,",
            "Segunda,https://A.EXAMPLE.INVALID,user.a,synthetic-2,");

        var (session, _, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(1, report.Imported);
        Assert.Equal(1, report.SkippedDuplicates);
        vault.Dispose();
    }

    [Fact]
    public async Task RowsWithoutAResolvableHostAreNeverTreatedAsDuplicates()
    {
        var csv = WriteCsv(GoogleHeader,
            "Wi-Fi de casa,,rodrigo,synthetic-1,",
            "Wi-Fi do escritorio,,rodrigo,synthetic-2,");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        // They share a user name and nothing else. Discarding one would lose real data.
        Assert.Equal(2, report.Imported);
        Assert.Equal(0, report.SkippedDuplicates);
        Assert.Equal(2, (await entries.ReadEntriesAsync(session)).Count);
        vault.Dispose();
    }

    [Fact]
    public async Task ABitwardenExportImportsLoginsKeepsFoldersAndRefusesOtherItemTypes()
    {
        var csv = WriteCsv("folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp",
            "Banca,0,login,Conta A,,,0,https://a.example.invalid,user.a,synthetic-a,otpauth://totp/synthetic?secret=ABC",
            ",0,note,Nota solta,texto,,0,,,,",
            ",0,card,Cartao,,,0,,,,");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(ImportFormat.Bitwarden, report.Format);
        Assert.Equal(1, report.Imported);
        Assert.Equal(2, report.Rejected);
        Assert.All(report.Rejections, r => Assert.Equal(ImportRejectionReason.NotALogin, r.Reason));
        Assert.Equal(1, report.CarriedTotp);
        var stored = (await entries.ReadEntriesAsync(session)).Single();
        Assert.Equal("Banca", stored.Category);
        vault.Dispose();
    }

    [Fact]
    public async Task AnIcloudOtpAuthColumnIsKeptInTheNotes()
    {
        var csv = WriteCsv(IcloudHeader,
            "Conta A,https://a.example.invalid,user.a,synthetic-a,uma nota,otpauth://totp/synthetic?secret=ABC",
            "Conta B,https://b.example.invalid,user.b,synthetic-b,,");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(ImportFormat.IcloudPasswords, report.Format);
        Assert.Equal(2, report.Imported);
        Assert.Equal(1, report.CarriedTotp);

        var stored = await entries.ReadEntriesAsync(session);
        Assert.Contains("TOTP (importado): otpauth://totp/synthetic?secret=ABC",
            stored.Single(e => e.Name == "Conta A").Notes);
        vault.Dispose();
    }

    [Fact]
    public async Task AnUnrecognisedHeaderIsRefusedAndWritesNothing()
    {
        var csv = WriteCsv("coluna1,coluna2,coluna3", "a,b,c");

        var (session, entries, importer, vault) = await OpenVaultAsync();

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(session, csv));
        Assert.Contains("Google Password Manager", error.Message);
        Assert.Empty(await entries.ReadEntriesAsync(session));
        vault.Dispose();
    }

    [Fact]
    public async Task AHeaderWithNoDataRowsImportsNothingWithoutFailing()
    {
        var csv = WriteCsv(GoogleHeader);

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(0, report.Imported);
        Assert.Equal(0, report.Rejected);
        Assert.Empty(await entries.ReadEntriesAsync(session));
        vault.Dispose();
    }

    [Fact]
    public async Task AnOversizedRowIsRejectedWhileTheRestStillImports()
    {
        var huge = new string('p', LoginEntryLimits.Password + 1);
        var csv = WriteCsv(GoogleHeader,
            "Boa,https://a.example.invalid,user.a,synthetic-a,",
            $"Ma,https://b.example.invalid,user.b,{huge},");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(1, report.Imported);
        Assert.Equal(1, report.Rejected);
        var rejection = Assert.Single(report.Rejections);
        Assert.Equal(LoginEntryField.Password, rejection.Field);
        Assert.Equal(LoginEntryLimits.Password, rejection.Limit);
        Assert.Equal(3, rejection.RecordNumber);   // header is record 1
        Assert.Single(await entries.ReadEntriesAsync(session));
        vault.Dispose();
    }

    [Fact]
    public async Task TheSourceFileIsLeftUntouchedAndNothingIsWrittenBesideIt()
    {
        var csv = WriteCsv(GoogleHeader, "Conta A,https://a.example.invalid,user.a,synthetic-a,");
        var before = new FileInfo(csv);
        var length = before.Length;
        var written = before.LastWriteTimeUtc;
        var sourceDirectory = Path.GetDirectoryName(csv)!;

        var (session, _, importer, vault) = await OpenVaultAsync();
        await importer.ImportAsync(session, csv);

        var after = new FileInfo(csv);
        Assert.Equal(length, after.Length);
        Assert.Equal(written, after.LastWriteTimeUtc);
        Assert.Single(Directory.GetFileSystemEntries(sourceDirectory));
        vault.Dispose();
    }

    [Fact]
    public async Task PreviewCountsNewDuplicateAndInvalidRowsWithoutWritingOrExposingPasswords()
    {
        var csv = WriteCsv(GoogleHeader,
            "Conta A,https://a.example.invalid,user.a,synthetic-secret-a,",
            "Conta A repetida,https://a.example.invalid/outra,USER.A,synthetic-secret-b,",
            ",,,synthetic-secret-c,",
            "Conta B,https://b.example.invalid,user.b,synthetic-secret-d,");

        var (session, entries, importer, vault) = await OpenVaultAsync();
        var existing = await importer.ImportAsync(session, WriteCsv(GoogleHeader, "Conta B,https://b.example.invalid,user.b,synthetic-old,"));
        Assert.Equal(1, existing.Imported);

        var preview = await importer.PreviewAsync(session, csv);

        Assert.Equal(ImportFormat.GooglePasswordManager, preview.Format);
        Assert.Equal(1, preview.NewCount);
        Assert.Equal(2, preview.DuplicateCount);
        Assert.Equal(1, preview.InvalidCount);
        Assert.False(preview.Truncated);
        Assert.Equal([ImportPreviewStatus.New, ImportPreviewStatus.Duplicate, ImportPreviewStatus.Invalid, ImportPreviewStatus.Duplicate], preview.Rows.Select(row => row.Status));
        Assert.Equal(ImportRejectionReason.EmptyName, preview.Rows[2].Rejection!.Reason);
        Assert.DoesNotContain("synthetic-secret", string.Join("|", preview.Rows.Select(row => row.ToString())));
        // Nada foi escrito: o cofre continua só com a entrada que já tinha.
        Assert.Single(await entries.ReadEntriesAsync(session));
        vault.Dispose();
    }

    [Fact]
    public async Task PreviewMatchesWhatTheImportDoes()
    {
        var csv = WriteCsv(GoogleHeader,
            "A,https://a.example.invalid,u,p1,", "A2,https://a.example.invalid,u,p2,", "B,https://b.example.invalid,u,p3,", ",,,p4,", "Sem site,,u,p5,");
        var (session, _, importer, vault) = await OpenVaultAsync();
        var preview = await importer.PreviewAsync(session, csv);
        var report = await importer.ImportAsync(session, csv);

        Assert.Equal(report.Imported, preview.NewCount);
        Assert.Equal(report.SkippedDuplicates, preview.DuplicateCount);
        Assert.Equal(report.Rejected, preview.InvalidCount);
        vault.Dispose();
    }

    [Fact]
    public async Task PreviewKeepsExactCountsAndCapsTheListedRows()
    {
        var rows = Enumerable.Range(0, 1200).Select(i => $"Conta {i},https://h{i}.example.invalid,user,synthetic-{i},").ToArray();
        var (session, _, importer, vault) = await OpenVaultAsync();
        var preview = await importer.PreviewAsync(session, WriteCsv(GoogleHeader, rows), rowsPerStatus: 50);

        Assert.Equal(1200, preview.NewCount);
        Assert.Equal(50, preview.Rows.Count);
        Assert.True(preview.Truncated);
        vault.Dispose();
    }

    [Fact]
    public async Task PreviewRefusesAnUnrecognisedFormatWithoutEchoingTheContent()
    {
        var csv = WriteCsv("coluna1,coluna2", "synthetic-secret,b");
        var (session, _, importer, vault) = await OpenVaultAsync();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => importer.PreviewAsync(session, csv));
        Assert.DoesNotContain("synthetic-secret", error.Message);
        vault.Dispose();
    }

    private string WriteCsv(string header, params string[] rows)
    {
        var directory = Path.Combine(_root, "source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "export.csv");
        File.WriteAllText(path, string.Join("\n", [header, .. rows]) + "\n", new UTF8Encoding(false));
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

    private sealed class Closer(VaultSessionManager sessions, ApplicationOperationCoordinator coordinator) : IDisposable
    {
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
