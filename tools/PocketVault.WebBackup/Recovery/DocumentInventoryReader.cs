// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.Core.Documents;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Recovery;

public sealed record DocumentInventoryRow(Guid VaultId, Guid ContentId, short State, int TotalChunks,
    long TotalPlaintextBytes, long? CiphertextBytes, byte[]? Header, bool HasVaultOwner, bool HasCommittedTimestamp);

public sealed record RecoveryFinding(string Code, string Message);

public sealed record DocumentInventoryValidation(int CommittedContents, int UploadingContents, int AbortedContents,
    int ValidatedChunks, IReadOnlyList<RecoveryFinding> Failures, IReadOnlyList<RecoveryFinding> Warnings)
{
    public bool IsValid => Failures.Count == 0;
}

public static class DocumentInventoryReader
{
    private const int EnvelopeOverheadBytes = 94;
    private const long MaximumPlaintextBytes = 262_144_000;
    private const int MaximumChunks = 250;
    private const int MaximumChunkCiphertextBytes = DocumentPolicy.ChunkSize + EnvelopeOverheadBytes;
    private const int MinimumChunkCiphertextBytes = 1 + EnvelopeOverheadBytes;

    public static async Task<IReadOnlyList<DocumentInventoryRow>> ReadAsync(SqlConnection connection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != System.Data.ConnectionState.Open) throw new InvalidOperationException("The restored SQL connection must be open.");

        const string sql = "SELECT d.vault_id,d.content_id,d.state,d.total_chunks,d.total_plaintext_bytes,d.ciphertext_bytes,d.header,CASE WHEN v.vault_id IS NULL THEN 0 ELSE 1 END,CASE WHEN d.committed_utc IS NULL THEN 0 ELSE 1 END FROM document_contents AS d LEFT JOIN vaults AS v ON v.vault_id=d.vault_id;";
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<DocumentInventoryRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new DocumentInventoryRow(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt16(2),
                reader.GetInt32(3), reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : (byte[])reader[6], reader.GetInt32(7) != 0, reader.GetInt32(8) != 0));
        }
        return rows.AsReadOnly();
    }

    public static async Task<DocumentInventoryValidation> ValidateAsync(IReadOnlyCollection<DocumentInventoryRow> rows,
        string bundleRoot, BackupManifest manifest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Entries is null) throw new InvalidDataException("O manifesto não contém um inventário de ficheiros.");
        var root = Path.GetFullPath(bundleRoot);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("O diretório extraído do pacote não está disponível.");
        EnsureNoReparsePoints(root);
        var entries = new Dictionary<string, BackupManifestEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Entries)
        {
            var safePath = BundlePathPolicy.Validate(entry.Path);
            if (!entries.TryAdd(safePath, entry)) throw new InvalidDataException("O manifesto contém caminhos repetidos.");
        }

        var failures = new List<RecoveryFinding>();
        var warnings = new List<RecoveryFinding>();
        var referencedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var committed = 0;
        var uploading = 0;
        var aborted = 0;
        var validatedChunks = 0;

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row.State == 1)
            {
                uploading++;
                warnings.Add(new RecoveryFinding("DOCUMENT_UPLOAD_INCOMPLETE", "O inventário contém um upload de documento não confirmado."));
                continue;
            }
            if (row.State == 3)
            {
                aborted++;
                warnings.Add(new RecoveryFinding("DOCUMENT_UPLOAD_ABORTED", "O inventário contém um upload de documento abortado."));
                continue;
            }
            if (row.State != 2)
            {
                failures.Add(new RecoveryFinding("DOCUMENT_STATE_INVALID", "O inventário contém um estado de documento desconhecido."));
                continue;
            }

            committed++;
            if (row.VaultId == Guid.Empty || row.ContentId == Guid.Empty || !row.HasVaultOwner || !row.HasCommittedTimestamp)
            {
                failures.Add(new RecoveryFinding("DOCUMENT_OWNERSHIP_INVALID", "Um conteúdo confirmado não tem propriedade ou data de confirmação válida."));
                continue;
            }
            if (row.TotalChunks is < 1 or > MaximumChunks || row.TotalPlaintextBytes is < 1 or > MaximumPlaintextBytes
                || row.TotalChunks != DocumentPolicy.ChunkCountFor(row.TotalPlaintextBytes)
                || row.CiphertextBytes != row.TotalPlaintextBytes + (long)row.TotalChunks * EnvelopeOverheadBytes
                || row.Header is null || row.Header.Length is < 1 or > 1024)
            {
                failures.Add(new RecoveryFinding("DOCUMENT_DIMENSIONS_INVALID", "As dimensões do conteúdo confirmado não correspondem ao formato suportado."));
                continue;
            }

            long contentBytes = 0;
            var contentFailed = false;
            for (var index = 0; index < row.TotalChunks; index++)
            {
                var relativePath = $"documents/{row.VaultId:N}/{row.ContentId:N}/{index:D6}.pvchunk";
                referencedPaths.Add(relativePath);
                if (!entries.TryGetValue(relativePath, out var entry))
                {
                    failures.Add(new RecoveryFinding("DOCUMENT_CHUNK_MISSING", "Falta um bloco cifrado necessário para recuperar um conteúdo confirmado."));
                    contentFailed = true;
                    continue;
                }

                var filePath = Path.GetFullPath(relativePath.Replace('/', Path.DirectorySeparatorChar), root);
                EnsureContained(root, filePath);
                EnsureNoReparsePoints(Path.GetDirectoryName(filePath)!);
                var file = new FileInfo(filePath);
                if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    failures.Add(new RecoveryFinding("DOCUMENT_CHUNK_MISSING", "Falta um bloco cifrado necessário para recuperar um conteúdo confirmado."));
                    contentFailed = true;
                    continue;
                }
                if (entry.Length is < MinimumChunkCiphertextBytes or > MaximumChunkCiphertextBytes || file.Length != entry.Length
                    || !IsSha256(entry.Sha256))
                {
                    failures.Add(new RecoveryFinding("DOCUMENT_CHUNK_DIMENSIONS_INVALID", "O tamanho de um bloco cifrado não corresponde ao manifesto ou aos limites do formato."));
                    contentFailed = true;
                    continue;
                }

                var digest = await HashFileAsync(filePath, cancellationToken).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest), Convert.FromHexString(entry.Sha256)))
                {
                    failures.Add(new RecoveryFinding("DOCUMENT_HASH_MISMATCH", "Um bloco cifrado não corresponde ao SHA-256 assinado no manifesto."));
                    contentFailed = true;
                    continue;
                }
                validatedChunks++;
                contentBytes = checked(contentBytes + file.Length);
            }

            if (!contentFailed && contentBytes != row.CiphertextBytes)
                failures.Add(new RecoveryFinding("DOCUMENT_TOTAL_SIZE_MISMATCH", "A soma dos blocos não corresponde ao tamanho cifrado registado em SQL."));
        }

        foreach (var path in entries.Keys.Where(path => path.StartsWith("documents/", StringComparison.OrdinalIgnoreCase)
            && !referencedPaths.Contains(path)))
            warnings.Add(new RecoveryFinding("DOCUMENT_FILE_UNREFERENCED", "O manifesto contém ficheiros de documento sem referência SQL confirmada."));

        var documentsDirectory = Path.Combine(root, "documents");
        if (Directory.Exists(documentsDirectory))
        {
            EnsureNoReparsePoints(documentsDirectory);
            var pendingDirectories = new Stack<string>();
            var physicalFiles = new List<string>();
            var visitedEntries = 0;
            pendingDirectories.Push(documentsDirectory);
            while (pendingDirectories.TryPop(out var directory))
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++visitedEntries > 20_000) throw new InvalidDataException("A árvore de documentos excede os limites do pacote.");
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("A árvore de documentos contém um reparse point.");
                    if ((attributes & FileAttributes.Directory) != 0) pendingDirectories.Push(path);
                    else physicalFiles.Add(path);
                }
            }
            foreach (var physicalPath in physicalFiles)
            {
                var relative = Path.GetRelativePath(root, physicalPath).Replace(Path.DirectorySeparatorChar, '/');
                if (!entries.ContainsKey(relative))
                    warnings.Add(new RecoveryFinding("DOCUMENT_FILE_NOT_IN_MANIFEST", "Existe um ficheiro de documento no pacote sem entrada no manifesto."));
            }
        }

        return new DocumentInventoryValidation(committed, uploading, aborted, validatedChunks,
            failures.AsReadOnly(), warnings.AsReadOnly());
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static bool IsSha256(string value) => !string.IsNullOrEmpty(value) && value.Length == 64 && value.All(Uri.IsHexDigit);

    private static void EnsureContained(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative.Equals("..", StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("O caminho de documento sai da raiz do pacote.");
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A árvore de documentos contém um reparse point.");
            current = current.Parent;
        }
    }
}
