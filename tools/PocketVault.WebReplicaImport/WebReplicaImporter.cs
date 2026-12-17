// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Hosting;
using PocketVault.Web.Infrastructure.Replica;
using PocketVault.Web.Infrastructure.Vault;

namespace PocketVault.WebReplicaImport;

public sealed record WebReplicaImportResult(Guid VaultId, int Entries, int Notes);

/// <summary>One-shot recovery import. It only handles authenticated ciphertext and never opens a vault.</summary>
public static class WebReplicaImporter
{
    /// <summary>
    /// Confirms that an existing replica file (a backup copy, say) is one the site would serve, using the same reader
    /// and limits as the site. It reads ciphertext only and reports counts, never any content.
    /// </summary>
    public static async Task<WebReplicaImportResult> VerifyAsync(string replicaPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(replicaPath) || !File.Exists(replicaPath)) throw new ArgumentException("Replica unavailable.");
        var snapshot = await new FileEncryptedVaultSnapshotReader(replicaPath).ReadConfiguredSnapshotAsync(ct);
        return new WebReplicaImportResult(snapshot.Header.VaultId, snapshot.Entries.Count, snapshot.Notes.Count);
    }

    public static async Task<WebReplicaImportResult> ImportAsync(string backupPath, string outputRelativePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath)) throw new ArgumentException("Backup unavailable.");
        if (!EncryptedVaultReplicaPath.TryResolve(outputRelativePath, out var output)) throw new ArgumentException("Output must be below the application directory.");

        var work = Path.Combine(AppContext.BaseDirectory, ".web-replica-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var database = Path.Combine(work, "vault.db");
        var temporaryOutput = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await ExtractDatabaseAsync(backupPath, database, ct);
            var repository = new SqliteVaultRepository(database);
            var header = await repository.ReadHeaderAsync(ct);
            var entries = await repository.ReadEntriesAsync(ct);
            var notes = await repository.ReadNotesAsync(ct);
            var replicaHeader = new EncryptedVaultHeader(header.FormatVersion, header.SchemaVersion, header.VaultId,
                (byte)header.KdfAlgorithm, header.KdfParameters.MemoryKiB, header.KdfParameters.Iterations,
                header.KdfParameters.Parallelism, header.Salt, header.VaultKeyId, header.WrappedVaultKey);
            var snapshot = new EncryptedVaultReplicaSnapshot(2, replicaHeader,
                entries.Select(x => new EncryptedVaultEntry(x.EntryId, x.Envelope)).ToArray(),
                notes.Select(x => new EncryptedVaultNote(x.NoteId, x.Envelope)).ToArray());

            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            await using (var destination = new FileStream(temporaryOutput, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(destination, EncryptedReplicaDocument.ToSnapshotResponse(snapshot), new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
                await destination.FlushAsync(ct);
                destination.Flush(flushToDisk: true);
            }
            _ = await new FileEncryptedVaultSnapshotReader(temporaryOutput).ReadConfiguredSnapshotAsync(ct);
            File.Move(temporaryOutput, output, overwrite: true);
            return new WebReplicaImportResult(header.VaultId, entries.Count, notes.Count);
        }
        finally
        {
            if (File.Exists(temporaryOutput)) File.Delete(temporaryOutput);
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        }
    }

    private static async Task ExtractDatabaseAsync(string backupPath, string destination, CancellationToken ct)
    {
        if (backupPath.EndsWith(".pvbak", StringComparison.OrdinalIgnoreCase))
        {
            await CopySimpleBackupAsync(backupPath, destination, ct);
            return;
        }

        await using var input = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var manifest = await PvBakFullFormat.ReadManifestAsync(input, ct);
        foreach (var member in manifest.Members)
        {
            var length = await PvBakFullFormat.ReadMemberLengthAsync(input, member.Kind, ct);
            if (length != member.Bytes) throw new InvalidDataException("Backup member length is invalid.");
            if (member.Kind == FullBackupMemberKind.Database)
            {
                await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
                var hash = await PvBakFullFormat.CopyMemberAsync(input, output, length, null, ct);
                await output.FlushAsync(ct);
                output.Flush(flushToDisk: true);
                if (!CryptographicOperations.FixedTimeEquals(hash, member.Sha256)) throw new InvalidDataException("Backup database validation failed.");
            }
            else
            {
                var hash = await PvBakFullFormat.CopyMemberAsync(input, Stream.Null, length, null, ct);
                if (!CryptographicOperations.FixedTimeEquals(hash, member.Sha256)) throw new InvalidDataException("Backup member validation failed.");
            }
        }
        if (input.Position != input.Length) throw new InvalidDataException("Backup has trailing bytes.");
    }

    /// <summary>
    /// A regular .pvbak is already the SQLite snapshot made by SqliteBackupService. It has no
    /// document members, but Web Recovery intentionally reads only the encrypted vault database.
    /// The copied database is subsequently opened through the repository, which validates the
    /// PocketVault header/schema before any replica is published.
    /// </summary>
    private static async Task CopySimpleBackupAsync(string backupPath, string destination, CancellationToken ct)
    {
        var info = new FileInfo(backupPath);
        if (info.Length < 100 || info.Length > 512L * 1024 * 1024)
            throw new InvalidDataException("Backup size is invalid.");

        await using var input = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var magic = new byte[16];
        if (await input.ReadAsync(magic, ct) != magic.Length ||
            !magic.AsSpan().SequenceEqual("SQLite format 3\0"u8))
            throw new InvalidDataException("Backup is not a valid PocketVault database.");
        input.Position = 0;

        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await input.CopyToAsync(output, ct);
        await output.FlushAsync(ct);
        output.Flush(flushToDisk: true);
    }
}
