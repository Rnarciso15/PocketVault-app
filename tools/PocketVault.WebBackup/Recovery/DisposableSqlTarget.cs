// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Recovery;

public sealed class DisposableSqlTarget : IAsyncDisposable
{
    private readonly string _masterConnectionString;
    private bool _restoreStarted;
    private bool _restored;
    private bool _disposed;

    private DisposableSqlTarget(string masterConnectionString, string stagingRoot, string databaseName)
    {
        _masterConnectionString = masterConnectionString;
        StagingRoot = stagingRoot;
        DatabaseName = databaseName;
        RestoreDataDirectory = Path.Combine(stagingRoot, ".pv-restore", databaseName);
        var builder = new SqlConnectionStringBuilder(masterConnectionString) { InitialCatalog = databaseName };
        RestoredConnectionString = builder.ConnectionString;
    }

    public string DatabaseName { get; }
    public string StagingRoot { get; }
    public string RestoreDataDirectory { get; }
    public string RestoredConnectionString { get; }
    internal string MasterConnectionString => _masterConnectionString;

    public static bool IsAllowedConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            var localDb = string.Equals(builder.DataSource, @"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase)
                && builder.IntegratedSecurity && string.IsNullOrEmpty(builder.UserID)
                && !builder.Encrypt && string.IsNullOrEmpty(builder.AttachDBFilename);
            return localDb
                && string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrEmpty(builder.FailoverPartner)
                && !builder.MultiSubnetFailover;
        }
        catch (ArgumentException) { return false; }
    }

    public static string CreateDatabaseName() => "PocketVaultRestore_" + Guid.NewGuid().ToString("N");

    public static bool IsOwnedDatabaseName(string databaseName) =>
        databaseName.StartsWith("PocketVaultRestore_", StringComparison.Ordinal)
        && Guid.TryParseExact(databaseName["PocketVaultRestore_".Length..], "N", out _);

    public static async Task<DisposableSqlTarget> CreateAsync(string connectionString, string stagingRoot,
        CancellationToken cancellationToken)
    {
        if (!IsAllowedConnectionString(connectionString))
            throw new InvalidOperationException("The restore SQL target must be local and disposable, with master as its initial catalog.");
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master",
            PersistSecurityInfo = false,
            ConnectTimeout = 10,
            ApplicationName = "PocketVault.WebBackup.RestoreCheck"
        };
        var root = Path.GetFullPath(stagingRoot);
        Directory.CreateDirectory(root);
        EnsureNoReparsePoints(root);
        var restoreParent = Path.Combine(root, ".pv-restore");
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(restoreParent);
        EnsureNoReparsePoints(restoreParent);
        var name = CreateDatabaseName();
        var target = new DisposableSqlTarget(builder.ConnectionString, root, name);
        if (Directory.Exists(target.RestoreDataDirectory) || File.Exists(target.RestoreDataDirectory))
            throw new InvalidOperationException("The generated disposable restore folder already exists.");

        await using var connection = new SqlConnection(target.MasterConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("SELECT DB_ID(@name);", connection) { CommandTimeout = 10 };
        command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = name;
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not DBNull)
            throw new InvalidOperationException("The generated disposable restore database name already exists.");
        return target;
    }

    internal void MarkRestoreStarted()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_restoreStarted) throw new InvalidOperationException("This disposable target has already been used.");
        _restoreStarted = true;
    }

    internal void MarkRestored()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_restoreStarted) throw new InvalidOperationException("The restore has not started.");
        _restored = true;
    }

    internal async Task<SqlConnection> OpenRestoredConnectionAsync(CancellationToken cancellationToken)
    {
        if (!_restored || !IsOwnedDatabaseName(DatabaseName)) throw new InvalidOperationException("The disposable database is not available for validation.");
        var connection = new SqlConnection(RestoredConnectionString);
        try { await connection.OpenAsync(cancellationToken).ConfigureAwait(false); return connection; }
        catch { await connection.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Exception? cleanupFailure = null;
        var restoreDirectoryOwned = true;
        try
        {
            if (_restoreStarted && IsOwnedDatabaseName(DatabaseName))
            {
                restoreDirectoryOwned = false;
                restoreDirectoryOwned = await DropOwnedDatabaseAsync().ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is SqlException or IOException or InvalidOperationException)
        {
            cleanupFailure = exception;
        }

        try
        {
            if (restoreDirectoryOwned && Directory.Exists(RestoreDataDirectory))
            {
                EnsureNoReparsePoints(RestoreDataDirectory);
                Directory.Delete(RestoreDataDirectory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cleanupFailure ??= exception;
        }

        if (cleanupFailure is not null)
            throw new InvalidOperationException("The disposable SQL restore artifacts could not be completely removed.");
        if (!restoreDirectoryOwned)
            throw new InvalidOperationException("The SQL restore target could not be proven to belong to this operation; its files were preserved safely.");
    }

    private async Task<bool> DropOwnedDatabaseAsync()
    {
        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await using (var exists = new SqlCommand("SELECT DB_ID(@name);", connection) { CommandTimeout = 10 })
        {
            exists.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = DatabaseName;
            if (await exists.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false) is DBNull) return true;
        }
        if (!await OwnsDatabaseFilesAsync(connection).ConfigureAwait(false)) return false;
        var safeName = QuoteIdentifier(DatabaseName);
        await using var drop = new SqlCommand($"ALTER DATABASE {safeName} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {safeName};", connection)
        {
            CommandTimeout = 30
        };
        await drop.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> OwnsDatabaseFilesAsync(SqlConnection connection)
    {
        if (!Directory.Exists(RestoreDataDirectory)) return false;
        EnsureNoReparsePoints(RestoreDataDirectory);
        const string sql = "SELECT file_id,type_desc,physical_name FROM sys.master_files WHERE database_id=DB_ID(@name);";
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = DatabaseName;
        await using var reader = await command.ExecuteReaderAsync(CancellationToken.None).ConfigureAwait(false);
        var fileCount = 0;
        var expectedDirectory = Path.GetFullPath(RestoreDataDirectory);
        while (await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (++fileCount > 256) return false;
            var fileId = Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
            var type = reader.GetString(1);
            var actualPath = Path.GetFullPath(reader.GetString(2));
            var extension = type switch { "LOG" => ".ldf", "ROWS" => ".mdf", _ => string.Empty };
            if (fileId is < 1 or > 256 || extension.Length == 0) return false;
            var expectedPath = Path.GetFullPath(Path.Combine(expectedDirectory, $"file-{fileId:D3}{extension}"));
            if (!string.Equals(actualPath, expectedPath, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return fileCount is > 0 and <= 256;
    }

    private static string QuoteIdentifier(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The SQL restore path contains a reparse point.");
            current = current.Parent;
        }
    }
}
