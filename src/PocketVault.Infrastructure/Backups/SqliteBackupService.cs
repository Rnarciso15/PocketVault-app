// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using System.Globalization;
using PocketVault.Core.Backups;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Backups;

public sealed class SqliteBackupService : IBackupService, IPreMigrationBackupService
{
    private readonly string _databasePath;
    private readonly string _backupDirectory;

    public SqliteBackupService(string databasePath, string? backupDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = Path.GetFullPath(databasePath);
        _backupDirectory = Path.GetFullPath(backupDirectory ?? AppDataVaultPaths.ResolveUnderRoot("backups"));
    }

    public async Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_backupDirectory)) return [];
        // Os dois tipos: o rápido (`.pvbak`, só a base de dados) e o completo (`.pvbak-full`, com os
        // documentos). Temporários terminam em `.tmp` e não casam com nenhum dos padrões.
        return await Task.Run(() => Directory.EnumerateFiles(_backupDirectory, "*.pvbak", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(_backupDirectory, "*" + BackupDescriptor.FullExtension, SearchOption.TopDirectoryOnly))
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.CreationTimeUtc)
            .Select(file => new BackupDescriptor(file.Name, file.CreationTimeUtc, file.Length))
            .ToArray(), cancellationToken);
    }

    public Task DeleteAsync(string fileName, CancellationToken cancellationToken = default)
    {
        // Só ficheiros .pvbak / .pvbak-full, pelo nome simples, dentro da pasta de backups do PocketVault.
        if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName
            || !(fileName.EndsWith(".pvbak", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(BackupDescriptor.FullExtension, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("The backup name is invalid.", nameof(fileName));
        var path = Path.Combine(_backupDirectory, fileName);
        return Task.Run(() => { if (File.Exists(path)) File.Delete(path); }, cancellationToken);
    }

    public Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default) => CreateInternalAsync("backup", cancellationToken);

    public async Task<BackupDescriptor> CreateAndValidateAsync(
        Func<BackupDescriptor, CancellationToken, Task> validateAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(validateAsync);
        var backup = await CreateInternalAsync("pre-migration", cancellationToken, pruneRetention: false).ConfigureAwait(false);
        await validateAsync(backup, cancellationToken).ConfigureAwait(false);
        await PruneRetentionAsync(cancellationToken).ConfigureAwait(false);
        return backup;
    }

    public async Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default)
    {
        if (!confirmed) throw new InvalidOperationException("Restoring a backup requires explicit confirmation.");
        var source = ResolveBackup(fileName);
        if (!File.Exists(source)) throw new FileNotFoundException("The selected backup does not exist.");
        await ValidateDatabaseAsync(source, cancellationToken);

        Directory.CreateDirectory(_backupDirectory);
        var databaseDirectory = Path.GetDirectoryName(_databasePath) ?? throw new InvalidOperationException("The vault database path is invalid.");
        Directory.CreateDirectory(databaseDirectory);
        var replacement = Path.Combine(databaseDirectory, $".{Path.GetFileName(_databasePath)}.restore-{Guid.NewGuid():N}.tmp");
        string? preservationTemporary = null;
        try
        {
            await CopyFileAsync(source, replacement, cancellationToken);
            FlushFile(replacement);
            await ValidateDatabaseAsync(replacement, cancellationToken);
            if (File.Exists(_databasePath))
            {
                var preservation = Path.Combine(_backupDirectory, $"{PreRestorePrefix}{Guid.NewGuid():N}.pvbak");
                preservationTemporary = preservation + ".tmp";
                await Task.Run(() => CreateConsistentSnapshot(preservationTemporary), cancellationToken);
                FlushFile(preservationTemporary);
                await ValidateDatabaseAsync(preservationTemporary, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(preservationTemporary, preservation, overwrite: false);
                preservationTemporary = null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            // The validated replacement is adjacent to the database so the same-volume
            // rename is the narrowest replacement primitive available to this release.
            File.Move(replacement, _databasePath, overwrite: true);
            await PruneRetentionAsync();
        }
        finally
        {
            if (File.Exists(replacement)) File.Delete(replacement);
            if (preservationTemporary is not null && File.Exists(preservationTemporary)) File.Delete(preservationTemporary);
        }
    }

    private async Task<BackupDescriptor> CreateInternalAsync(string prefix, CancellationToken cancellationToken, bool pruneRetention = true)
    {
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("The vault database does not exist.");
        Directory.CreateDirectory(_backupDirectory);
        // O carimbo saiu do nome (ADR-0014). Limite: a data de criação do ficheiro e o vault.db continuam a denunciar o instante.
        var name = $"{prefix}-{Guid.NewGuid():N}.pvbak";
        var destination = Path.Combine(_backupDirectory, name);
        var temporary = Path.Combine(_backupDirectory, $".{name}.tmp");
        try
        {
            await Task.Run(() => CreateConsistentSnapshot(temporary), cancellationToken);
            FlushFile(temporary);
            await ValidateDatabaseAsync(temporary, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            var file = new FileInfo(destination);
            if (pruneRetention) await PruneRetentionAsync(cancellationToken);
            return new BackupDescriptor(file.Name, file.CreationTimeUtc, file.Length);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private async Task ValidateDatabaseAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            using var integrity = connection.CreateCommand();
            integrity.CommandText = "PRAGMA integrity_check;";
            var integrityResult = Convert.ToString(await integrity.ExecuteScalarAsync(cancellationToken));
            if (!string.Equals(integrityResult, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The backup database integrity check failed.");
            using var header = connection.CreateCommand();
            header.CommandText = "SELECT COUNT(*) FROM vault_header WHERE singleton = 1;";
            if (Convert.ToInt64(await header.ExecuteScalarAsync(cancellationToken)) != 1)
                throw new InvalidDataException("The backup does not contain a valid vault header.");
        }
        catch (SqliteException exception)
        {
            throw new InvalidDataException("The backup is not a valid PocketVault database.", exception);
        }
    }

    private void CreateConsistentSnapshot(string destination) => CreateConsistentSnapshot(_databasePath, destination);

    /// <summary>Um retrato coerente do `vault.db`, pelo mecanismo de backup do próprio SQLite.</summary>
    /// <remarks>Partilhado com o restauro por preparação, que precisa exatamente do mesmo.</remarks>
    internal static void CreateConsistentSnapshot(string databasePath, string destination)
    {
        var sourceConnectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        var destinationConnectionString = new SqliteConnectionStringBuilder { DataSource = destination, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        using var source = new SqliteConnection(sourceConnectionString);
        using var target = new SqliteConnection(destinationConnectionString);
        source.Open();
        target.Open();
        source.BackupDatabase(target);
    }

    private static void FlushFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        stream.Flush(flushToDisk: true);
    }

    private static async Task CopyFileAsync(string source, string destination, CancellationToken cancellationToken)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private string ResolveBackup(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName || !fileName.EndsWith(".pvbak", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The backup name is invalid.", nameof(fileName));
        return Path.Combine(_backupDirectory, fileName);
    }

    /// <summary>O prefixo das cópias do estado anterior que um restauro guarda antes de trocar a base de dados.</summary>
    public const string PreRestorePrefix = "pre-restore-";

    /// <summary>Uma cópia de segurança pré-restauro: nunca é apagada pela retenção automática.</summary>
    public static bool IsPreRestore(string fileName) => Path.GetFileName(fileName).StartsWith(PreRestorePrefix, StringComparison.OrdinalIgnoreCase);

    // Retain the newest ten snapshots, then independent daily and weekly recovery points; only validated
    // .pvbak files in PocketVault's own backup folder are ever removed. Pre-restore copies are neither
    // counted nor removed (deliberately no automatic policy for them yet).
    private async Task PruneRetentionAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_backupDirectory)) return;
        var candidates = Directory.EnumerateFiles(_backupDirectory, "*.pvbak", SearchOption.TopDirectoryOnly)
            .Where(path => !IsPreRestore(path)).ToArray();
        var files = new List<FileInfo>(candidates.Length);
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // A promoção já ocorreu; a limpeza não deve parar a meio por cancelamento.
                // Ficheiros inválidos ou alheios não ocupam vagas nem são removidos.
                await ValidateDatabaseAsync(candidate, CancellationToken.None);
                files.Add(new FileInfo(candidate));
            }
            catch (InvalidDataException)
            {
                // A validação de todos os candidatos termina antes de qualquer remoção.
            }
        }

        var ordered = files.OrderByDescending(file => file.CreationTimeUtc).ToArray();
        var retained = SelectRetained(ordered);
        foreach (var file in ordered.Where(file => !retained.Contains(file.FullName))) File.Delete(file.FullName);
    }

    /// <summary>
    /// A política de retenção, partilhada com os backups completos: os dez mais recentes, um por
    /// dia nos últimos cinco dias e um por semana nas últimas quatro. Recebe só ficheiros já
    /// validados, do mais recente para o mais antigo.
    /// </summary>
    internal static HashSet<string> SelectRetained(IReadOnlyList<FileInfo> orderedNewestFirst)
    {
        var retained = new HashSet<string>(orderedNewestFirst.Take(10).Select(file => file.FullName), StringComparer.OrdinalIgnoreCase);
        foreach (var file in orderedNewestFirst.GroupBy(file => DateOnly.FromDateTime(file.CreationTimeUtc)).OrderByDescending(group => group.Key).Take(5).Select(group => group.First())) retained.Add(file.FullName);
        foreach (var file in orderedNewestFirst.GroupBy(file => ISOWeek.GetYear(file.CreationTimeUtc) * 100 + ISOWeek.GetWeekOfYear(file.CreationTimeUtc)).OrderByDescending(group => group.Key).Take(4).Select(group => group.First())) retained.Add(file.FullName);
        return retained;
    }
}
