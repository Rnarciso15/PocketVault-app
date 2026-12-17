// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Acquisition;

/// <summary>Pedido do <c>import-bak</c>: um .bak completo descarregado do painel do fornecedor e, opcionalmente, os blocos cifrados de documentos.</summary>
/// <param name="ExportedUtc">Instante (UTC) em que o fornecedor/o operador gerou o .bak; fica como <c>sqlExportSourceUtc</c> da prova v2.</param>
/// <param name="ExpectedSha256">SHA-256 esperado do ficheiro (opcional): calculado pelo operador logo após o descarregamento.</param>
/// <param name="DocumentsDirectory">Pasta com <c>&lt;vault&gt;/&lt;conteúdo&gt;/NNNNNN.pvchunk</c> (opcional; sem documentos confirmados não é precisa).</param>
public sealed record ManualBakImportRequest(string BakPath, DateTimeOffset ExportedUtc, string? ExpectedSha256, string? DocumentsDirectory);

public sealed record ManualBakImportResult(string DestinationPath, string Sha256, long Length, int DocumentFiles);

/// <summary>Campos de <c>RESTORE HEADERONLY</c> usados para confirmar que o ficheiro é um backup completo e coerente com a hora declarada.</summary>
public sealed record BakHeader(int BackupType, DateTime BackupFinishDate);

public delegate Task<BakHeader> BakHeaderReader(string bakPath, CancellationToken cancellationToken);

/// <summary>
/// Caminho manual suportado (ADR-0099) para alimentar <c>staging/acquired/</c> sem SFTP: valida o .bak descarregado do painel,
/// copia-o com SHA-256 para <c>database/pocketvault-web.bak</c> e fixa a hora declarada como data de origem. A partir daqui o
/// <c>package</c>, o <c>restore-check</c> e a prova v2 são exatamente os mesmos do caminho SFTP: não há atalho na cifra, na
/// assinatura, no restauro isolado nem no gate. Não executa SQL de escrita nem fala com a rede.
/// </summary>
public static partial class ManualBakImporter
{
    public const string DestinationRelativePath = "database/pocketvault-web.bak";
    private const long MaximumBytes = 1_099_511_627_776;
    /// <summary>O fuso do servidor de origem é desconhecido (BackupFinishDate não tem fuso): tolera-se o máximo real, ±14 h.</summary>
    private static readonly TimeSpan HeaderTimeTolerance = TimeSpan.FromHours(14);
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public static async Task<ManualBakImportResult> ImportAsync(string stagingRoot, ManualBakImportRequest request,
        BakHeaderReader readHeader, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingRoot);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(readHeader);

        var source = ValidateSource(request.BakPath);
        if (request.ExportedUtc > now + FutureTolerance)
            throw new BackupAcquisitionException("EXPORT_TIME_INVALID", "The declared export time is in the future.");
        if (request.ExpectedSha256 is not null && !IsSha256(request.ExpectedSha256))
            throw new BackupAcquisitionException("HASH_INVALID", "The expected SHA-256 must be 64 hexadecimal characters.");

        var documents = await ListDocumentsAsync(request.DocumentsDirectory, cancellationToken).ConfigureAwait(false);
        var sourceHash = await HashFileAsync(source.FullName, cancellationToken).ConfigureAwait(false);
        if (request.ExpectedSha256 is not null && !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(sourceHash), Convert.FromHexString(request.ExpectedSha256)))
            throw new BackupAcquisitionException("HASH_MISMATCH", "The backup file does not match the expected SHA-256.");

        var staging = Path.GetFullPath(stagingRoot);
        EnsureNoReparsePoints(staging);
        var acquiredRoot = Path.Combine(staging, "acquired");
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(acquiredRoot);
        EnsureNoReparsePoints(acquiredRoot);
        var destination = Path.Combine(acquiredRoot, "database", "pocketvault-web.bak");

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(destination) };
        foreach (var item in documents.Items) allowed.Add(Path.GetFullPath(Path.Combine(acquiredRoot, "documents", item.RelativePath.Replace('/', Path.DirectorySeparatorChar))));
        foreach (var existing in Directory.EnumerateFiles(acquiredRoot, "*", SearchOption.AllDirectories))
            if (!allowed.Contains(Path.GetFullPath(existing)))
                throw new BackupAcquisitionException("ACQUIRED_NOT_EMPTY", "The acquired staging directory already holds other files; clear it before importing.");

        var documentBytes = documents.Items.Aggregate(0L, (sum, item) => checked(sum + item.Length));
        DiskSpaceGuard.RequireAvailable(acquiredRoot, checked(source.Length + documentBytes));

        if (File.Exists(destination))
        {
            var existingHash = await HashFileAsync(destination, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(existingHash, sourceHash, StringComparison.OrdinalIgnoreCase)
                || Math.Abs((File.GetLastWriteTimeUtc(destination) - request.ExportedUtc.UtcDateTime).TotalSeconds) > 1)
                throw new BackupAcquisitionException("ACQUIRED_NOT_EMPTY", "A different backup was already imported; clear the acquired staging directory first.");
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await CopyValidatedAsync(source, destination, sourceHash, request.ExportedUtc, readHeader, cancellationToken).ConfigureAwait(false);
        }

        var count = 0;
        if (documents.Source is not null)
            foreach (var item in documents.Items)
            {
                var target = Path.GetFullPath(Path.Combine(acquiredRoot, "documents", item.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                await documents.Source.DownloadAsync(item, target, cancellationToken).ConfigureAwait(false);
                count++;
            }
        return new ManualBakImportResult(destination, sourceHash, source.Length, count);
    }

    private static async Task CopyValidatedAsync(FileInfo source, string destination, string expectedHash, DateTimeOffset exportedUtc,
        BakHeaderReader readHeader, CancellationToken cancellationToken)
    {
        var partial = destination + ".part." + Guid.NewGuid().ToString("N");
        try
        {
            string copiedHash;
            await using (var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
                copiedHash = Convert.ToHexString(hasher.GetHashAndReset());
            }
            if (!string.Equals(copiedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new BackupAcquisitionException("SOURCE_CHANGED", "The backup file changed while it was being copied.");

            var header = await readHeader(partial, cancellationToken).ConfigureAwait(false);
            if (header.BackupType != 1)
                throw new BackupAcquisitionException("BAK_HEADER_INVALID", "The file is not a full database backup.");
            var finishUtc = DateTime.SpecifyKind(header.BackupFinishDate, DateTimeKind.Utc);
            if ((finishUtc - exportedUtc.UtcDateTime).Duration() > HeaderTimeTolerance)
                throw new BackupAcquisitionException("EXPORT_TIME_MISMATCH", "The declared export time does not match the backup header time.");

            File.SetLastWriteTimeUtc(partial, exportedUtc.UtcDateTime);
            File.Move(partial, destination, overwrite: false);
        }
        finally
        {
            try { if (File.Exists(partial)) File.Delete(partial); } catch (IOException) { }
        }
    }

    private static FileInfo ValidateSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            throw new BackupAcquisitionException("BAK_PATH_INVALID", "The backup path must point to an existing .bak file.");
        FileInfo file;
        try { file = new FileInfo(Path.GetFullPath(path)); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new BackupAcquisitionException("BAK_PATH_INVALID", "The backup path must point to an existing .bak file.");
        }
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length is < 1 or > MaximumBytes)
            throw new BackupAcquisitionException("BAK_PATH_INVALID", "The backup path must point to an existing .bak file.");
        EnsureNoReparsePoints(file.DirectoryName!);
        return file;
    }

    private static async Task<(LocalFixtureBackupSource? Source, IReadOnlyList<BackupSourceItem> Items)> ListDocumentsAsync(
        string? directory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(directory)) return (null, []);
        LocalFixtureBackupSource source;
        IReadOnlyList<BackupSourceItem> items;
        try
        {
            source = new LocalFixtureBackupSource(directory);
            items = await source.ListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new BackupAcquisitionException("DOCUMENT_LAYOUT_INVALID", "The documents directory is missing, unsafe or unreadable.");
        }
        if (items.Any(item => !ChunkPath().IsMatch(item.RelativePath)))
            throw new BackupAcquisitionException("DOCUMENT_LAYOUT_INVALID", "The documents directory must only hold <vault>/<content>/NNNNNN.pvchunk files.");
        return (source, items);
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static void EnsureNoReparsePoints(string path)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(path)); current is not null; current = current.Parent)
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new BackupAcquisitionException("PATH_UNSAFE", "An import path contains a reparse point.");
    }

    [GeneratedRegex(@"^[0-9a-f]{32}/[0-9a-f]{32}/[0-9]{6}\.pvchunk$", RegexOptions.CultureInvariant)]
    private static partial Regex ChunkPath();
}
