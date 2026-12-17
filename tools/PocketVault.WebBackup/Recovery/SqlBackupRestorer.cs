// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Recovery;

public sealed record SqlRestoreResult(string DatabaseName, string BackupRelativePath, int RestoredFileCount);

public sealed class SqlBackupRestorer
{
    public async Task<SqlRestoreResult> RestoreAsync(string bundleRoot, BackupManifest manifest,
        DisposableSqlTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(target);
        if (manifest.Entries is null) throw new InvalidDataException("O manifesto não contém inventário.");
        var candidates = manifest.Entries.Where(entry => entry.Path.StartsWith("database/", StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetExtension(entry.Path), ".bak", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length != 1) throw new InvalidDataException("O manifesto deve declarar exatamente um backup SQL completo.");

        var root = Path.GetFullPath(bundleRoot);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("O diretório extraído do pacote não está disponível.");
        var backupEntry = candidates[0];
        var relativePath = BundlePathPolicy.Validate(backupEntry.Path);
        var backupPath = Path.GetFullPath(relativePath.Replace('/', Path.DirectorySeparatorChar), root);
        EnsureContained(root, backupPath);
        EnsureNoReparsePoints(Path.GetDirectoryName(backupPath)!);
        var backupFile = new FileInfo(backupPath);
        if (!backupFile.Exists || (backupFile.Attributes & FileAttributes.ReparsePoint) != 0 || backupEntry.Length != backupFile.Length
            || !IsSha256(backupEntry.Sha256))
            throw new InvalidDataException("O backup SQL está ausente ou não corresponde ao manifesto.");
        var digest = await HashFileAsync(backupPath, cancellationToken).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest), Convert.FromHexString(backupEntry.Sha256)))
            throw new CryptographicException("O backup SQL falhou a verificação SHA-256.");

        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(target.RestoreDataDirectory);
        EnsureNoReparsePoints(target.RestoreDataDirectory);
        await using var connection = new SqlConnection(target.MasterConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteBackupCommandAsync(connection, $"RESTORE VERIFYONLY FROM DISK = {SqlLiteral(backupPath)};", cancellationToken).ConfigureAwait(false);
        var files = await ReadFileListAsync(connection, backupPath, cancellationToken).ConfigureAwait(false);
        if (files.Count is < 1 or > 256 || files.Any(file => file.Type is not ("D" or "L")))
            throw new InvalidDataException("O backup SQL contém uma lista de ficheiros não suportada.");

        var moves = new List<string>(files.Count);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = file.Type == "L" ? ".ldf" : ".mdf";
            var physicalPath = Path.Combine(target.RestoreDataDirectory, $"file-{file.FileId:D3}{extension}");
            moves.Add($"MOVE {SqlLiteral(file.LogicalName)} TO {SqlLiteral(physicalPath)}");
        }
        if (!DisposableSqlTarget.IsOwnedDatabaseName(target.DatabaseName))
            throw new InvalidOperationException("The restore database name is not tool-owned.");

        target.MarkRestoreStarted();
        var restoreSql = $"RESTORE DATABASE {SqlIdentifier(target.DatabaseName)} FROM DISK = {SqlLiteral(backupPath)} WITH {string.Join(", ", moves)}, RECOVERY;";
        await ExecuteBackupCommandAsync(connection, restoreSql, cancellationToken).ConfigureAwait(false);
        target.MarkRestored();
        return new SqlRestoreResult(target.DatabaseName, relativePath, files.Count);
    }

    private static async Task<IReadOnlyList<RestoreFile>> ReadFileListAsync(SqlConnection connection, string backupPath,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand($"RESTORE FILELISTONLY FROM DISK = {SqlLiteral(backupPath)};", connection)
        {
            CommandTimeout = 600
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var logicalOrdinal = reader.GetOrdinal("LogicalName");
        var typeOrdinal = reader.GetOrdinal("Type");
        var fileIdOrdinal = reader.GetOrdinal("FileId");
        var result = new List<RestoreFile>();
        var logicalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var logicalName = reader.GetString(logicalOrdinal);
            var type = reader.GetString(typeOrdinal);
            var fileId = Convert.ToInt32(reader.GetValue(fileIdOrdinal), System.Globalization.CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(logicalName) || !logicalNames.Add(logicalName) || fileId is < 1 or > 256)
                throw new InvalidDataException("O backup SQL contém um nome lógico de ficheiro inválido.");
            result.Add(new RestoreFile(logicalName, type, fileId));
            if (result.Count > 256) throw new InvalidDataException("O backup SQL contém demasiados ficheiros.");
        }
        return result.AsReadOnly();
    }

    private static async Task ExecuteBackupCommandAsync(SqlConnection connection, string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(commandText, connection) { CommandTimeout = 600 };
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static bool IsSha256(string value) => !string.IsNullOrEmpty(value) && value.Length == 64 && value.All(Uri.IsHexDigit);
    private static string SqlLiteral(string value) => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
    private static string SqlIdentifier(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static void EnsureContained(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative.Equals("..", StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("O caminho do backup SQL sai da raiz do pacote.");
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("O caminho do backup SQL contém um reparse point.");
            current = current.Parent;
        }
    }

    private sealed record RestoreFile(string LogicalName, string Type, int FileId);
}
