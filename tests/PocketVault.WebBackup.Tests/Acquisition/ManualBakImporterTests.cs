// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Acquisition;

namespace PocketVault.WebBackup.Tests.Acquisition;

/// <summary>ADR-0099: importação manual (suportada) de um .bak descarregado do painel para <c>staging/acquired/database/</c>. Só dados sintéticos.</summary>
public sealed class ManualBakImporterTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pv-import-" + Guid.NewGuid().ToString("N"));
    private readonly string _staging;
    private readonly string _download;

    public ManualBakImporterTests()
    {
        _staging = Path.Combine(_root, "staging");
        _download = Path.Combine(_root, "download");
        Directory.CreateDirectory(_staging);
        Directory.CreateDirectory(_download);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static BakHeaderReader Header(int type = 1, DateTime? finish = null) =>
        (_, _) => Task.FromResult(new BakHeader(type, finish ?? Now.UtcDateTime.AddHours(-1)));

    private string WriteBak(string name = "db.bak", string content = "synthetic-bak-content")
    {
        var path = Path.Combine(_download, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    [Fact]
    public async Task A_valid_bak_is_copied_with_its_hash_and_declared_export_time()
    {
        var exported = Now.AddHours(-1);
        var result = await ManualBakImporter.ImportAsync(_staging, new ManualBakImportRequest(WriteBak(), exported, Sha("synthetic-bak-content"), null),
            Header(), Now, CancellationToken.None);

        var expected = Path.Combine(_staging, "acquired", "database", "pocketvault-web.bak");
        Assert.Equal(expected, result.DestinationPath);
        Assert.Equal(Sha("synthetic-bak-content"), result.Sha256);
        Assert.Equal("synthetic-bak-content", File.ReadAllText(expected));
        Assert.Equal(exported.UtcDateTime, File.GetLastWriteTimeUtc(expected), TimeSpan.FromSeconds(1));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_staging, "acquired"), "*.part*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_wrong_expected_hash_is_rejected_and_leaves_nothing_behind()
    {
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(WriteBak(), Now.AddHours(-1), new string('0', 64), null), Header(), Now, CancellationToken.None));
        Assert.Equal("HASH_MISMATCH", error.Code);
        Assert.False(File.Exists(Path.Combine(_staging, "acquired", "database", "pocketvault-web.bak")));
    }

    [Fact]
    public async Task A_future_export_time_is_rejected()
    {
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(WriteBak(), Now.AddHours(2), null, null), Header(), Now, CancellationToken.None));
        Assert.Equal("EXPORT_TIME_INVALID", error.Code);
    }

    [Fact]
    public async Task A_non_bak_extension_is_rejected()
    {
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(WriteBak("db.zip"), Now.AddHours(-1), null, null), Header(), Now, CancellationToken.None));
        Assert.Equal("BAK_PATH_INVALID", error.Code);
    }

    [Fact]
    public async Task A_missing_file_is_rejected()
    {
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(Path.Combine(_download, "absent.bak"), Now.AddHours(-1), null, null), Header(), Now, CancellationToken.None));
        Assert.Equal("BAK_PATH_INVALID", error.Code);
    }

    [Fact]
    public async Task Only_a_full_database_backup_is_accepted()
    {
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(WriteBak(), Now.AddHours(-1), null, null), Header(type: 5), Now, CancellationToken.None));
        Assert.Equal("BAK_HEADER_INVALID", error.Code);
        Assert.False(File.Exists(Path.Combine(_staging, "acquired", "database", "pocketvault-web.bak")));
    }

    [Fact]
    public async Task A_declared_time_far_from_the_backup_header_time_is_rejected()
    {
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(WriteBak(), Now.AddHours(-1), null, null), Header(finish: Now.UtcDateTime.AddDays(-3)), Now, CancellationToken.None));
        Assert.Equal("EXPORT_TIME_MISMATCH", error.Code);
        Assert.False(File.Exists(Path.Combine(_staging, "acquired", "database", "pocketvault-web.bak")));
    }

    [Fact]
    public async Task A_different_bak_is_never_mixed_into_an_existing_acquisition_but_the_same_one_is_idempotent()
    {
        var request = new ManualBakImportRequest(WriteBak(), Now.AddHours(-1), null, null);
        await ManualBakImporter.ImportAsync(_staging, request, Header(), Now, CancellationToken.None);
        await ManualBakImporter.ImportAsync(_staging, request, Header(), Now, CancellationToken.None);

        var other = new ManualBakImportRequest(WriteBak("other.bak", "other-content"), Now.AddHours(-1), null, null);
        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging, other, Header(), Now, CancellationToken.None));
        Assert.Equal("ACQUIRED_NOT_EMPTY", error.Code);
        Assert.Equal("synthetic-bak-content", File.ReadAllText(Path.Combine(_staging, "acquired", "database", "pocketvault-web.bak")));
    }

    [Fact]
    public async Task Encrypted_document_chunks_are_copied_only_with_the_expected_layout()
    {
        var vault = Guid.NewGuid().ToString("N");
        var content = Guid.NewGuid().ToString("N");
        var documents = Path.Combine(_root, "documents");
        Directory.CreateDirectory(Path.Combine(documents, vault, content));
        File.WriteAllText(Path.Combine(documents, vault, content, "000000.pvchunk"), "chunk-0");

        var result = await ManualBakImporter.ImportAsync(_staging, new ManualBakImportRequest(WriteBak(), Now.AddHours(-1), null, documents),
            Header(), Now, CancellationToken.None);

        Assert.Equal(1, result.DocumentFiles);
        Assert.Equal("chunk-0", File.ReadAllText(Path.Combine(_staging, "acquired", "documents", vault, content, "000000.pvchunk")));
    }

    [Fact]
    public async Task A_document_folder_with_unexpected_files_is_rejected_before_anything_is_copied()
    {
        var documents = Path.Combine(_root, "documents");
        Directory.CreateDirectory(documents);
        File.WriteAllText(Path.Combine(documents, "notes.txt"), "not a chunk");

        var error = await Assert.ThrowsAsync<BackupAcquisitionException>(() => ManualBakImporter.ImportAsync(_staging,
            new ManualBakImportRequest(WriteBak(), Now.AddHours(-1), null, documents), Header(), Now, CancellationToken.None));
        Assert.Equal("DOCUMENT_LAYOUT_INVALID", error.Code);
        Assert.False(File.Exists(Path.Combine(_staging, "acquired", "database", "pocketvault-web.bak")));
    }

    [Fact]
    public async Task The_sql_header_reader_reads_a_real_full_backup_from_localdb()
    {
        const string localDb = "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog=master;Encrypt=false;";
        var name = "PocketVaultTest_" + Guid.NewGuid().ToString("N");
        var bak = Path.Combine(_download, "real.bak");
        await ExecuteAsync(localDb, $"CREATE DATABASE [{name}];");
        try
        {
            await ExecuteAsync(localDb, $"BACKUP DATABASE [{name}] TO DISK=N'{bak}' WITH INIT,COPY_ONLY,CHECKSUM;");
            var header = await SqlBakHeaderReader.ReadAsync(localDb, bak, CancellationToken.None);
            Assert.Equal(1, header.BackupType);
            Assert.True(Math.Abs((header.BackupFinishDate - DateTime.Now).TotalMinutes) < 10);
        }
        finally
        {
            await ExecuteAsync(localDb, $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END;");
        }
    }

    [Fact]
    public async Task The_sql_header_reader_refuses_a_non_localdb_target()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => SqlBakHeaderReader.ReadAsync(
            "Server=tcp:example.invalid;User Id=x;Password=y;Initial Catalog=master", WriteBak(), CancellationToken.None));
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}
