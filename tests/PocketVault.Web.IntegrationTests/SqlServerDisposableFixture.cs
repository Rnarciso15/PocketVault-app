// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerDisposableFixture : IAsyncLifetime
{
    private const string OwnershipMarkerName = "PocketVaultFixtureOwnership";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly SqlServerTestTarget _target;
    private readonly string _runId;
    private readonly string _databaseNameGuid;
    private readonly string _manifestDirectory;
    private readonly string _databaseManifestPath;
    private PreparedInstanceManifest? _preparedInstance;
    private SqlServerIdentity? _serverIdentity;
    private FixtureOwnershipManifest? _ownership;
    private bool _databaseCreated;

    public SqlServerDisposableFixture()
        : this(SqlServerTestTarget.FromEnvironment())
    {
    }

    internal SqlServerDisposableFixture(SqlServerTestTarget target)
    {
        _target = target;
        _runId = _target.RunId ?? Guid.NewGuid().ToString("N");
        _databaseNameGuid = Guid.NewGuid().ToString("N");
        DatabaseName = $"PocketVaultTest_{_runId}_{_databaseNameGuid}";
        _manifestDirectory = Path.Combine(Path.GetTempPath(), "PocketVaultEmailProofRuns", _runId);
        _databaseManifestPath = Path.Combine(_manifestDirectory, $"database-{_databaseNameGuid}.json");
    }

    public string DatabaseName { get; }
    public string ConnectionString => _target.ForDatabase(DatabaseName);
    public string MasterConnectionString => _target.MasterConnectionString;
    internal string RunId => _runId;
    internal SqlServerTestTarget Target => _target;

    public async Task InitializeAsync()
    {
        if (_databaseCreated || File.Exists(_databaseManifestPath))
            throw new InvalidOperationException("The SQL test fixture run or database identifier is already in use.");

        _preparedInstance = LoadPreparedInstanceManifest();
        PrepareManifestDirectory();

        try
        {
            await using var master = new SqlConnection(_target.MasterConnectionString);
            _target.AssertConnectionString(master.ConnectionString, "master");
            await master.OpenAsync();
            _serverIdentity = await ReadAndValidateServerIdentityAsync(master, "master");

            await using (var exists = master.CreateCommand())
            {
                exists.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name;";
                exists.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = DatabaseName;
                if (Convert.ToInt32(await exists.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) != 0)
                    throw new InvalidOperationException("The generated SQL test database name already exists; no database was modified.");
            }

            var intent = new FixtureOwnershipManifest(
                SchemaVersion: 1,
                State: "CreateIntent",
                RunId: _runId,
                InstanceName: _target.LocalDbInstanceName ?? _target.DataSource,
                DataSource: _target.DataSource,
                Owner: GetCurrentUserName(),
                OwnerSid: GetCurrentUserSid(),
                ServerName: _serverIdentity.ServerName,
                SqlInstanceName: _serverIdentity.InstanceName,
                ProductVersion: _serverIdentity.ProductVersion,
                SqlProcessId: _serverIdentity.ProcessId,
                DatabaseName: DatabaseName,
                DatabaseNameGuid: Guid.ParseExact(_databaseNameGuid, "N"),
                DatabaseId: null,
                SqlDatabaseGuid: null,
                DatabaseCreateUtc: null,
                OwnershipMarker: null);
            WriteNewManifest(intent);

            try
            {
                await using var create = master.CreateCommand();
                create.CommandText = $"CREATE DATABASE [{DatabaseName}];";
                await create.ExecuteNonQueryAsync();
                _databaseCreated = true;
            }
            catch
            {
                WriteManifest(intent with { State = "CreateFailed" });
                throw;
            }

            var created = intent with { State = "CreatedAwaitingMarker" };
            WriteManifest(created);

            await using (var database = new SqlConnection(ConnectionString))
            {
                _target.AssertConnectionString(database.ConnectionString, DatabaseName);
                await database.OpenAsync();
                await ReadAndValidateServerIdentityAsync(database, DatabaseName);

                var databaseIdentity = await ReadDatabaseIdentityAsync(database);
                var marker = $"{_runId}|{_databaseNameGuid}";
                await using (var addMarker = database.CreateCommand())
                {
                    addMarker.CommandText = "EXEC sys.sp_addextendedproperty @name = N'PocketVaultFixtureOwnership', @value = @marker;";
                    addMarker.Parameters.Add("@marker", System.Data.SqlDbType.NVarChar, 256).Value = marker;
                    await addMarker.ExecuteNonQueryAsync();
                }

                if (!string.Equals(await ReadOwnershipMarkerAsync(database), marker, StringComparison.Ordinal))
                    throw new InvalidOperationException("The SQL test database ownership marker could not be verified.");

                _ownership = created with
                {
                    State = "Owned",
                    DatabaseId = databaseIdentity.DatabaseId,
                    SqlDatabaseGuid = databaseIdentity.DatabaseGuid,
                    DatabaseCreateUtc = databaseIdentity.CreateDateUtc,
                    OwnershipMarker = marker
                };
                WriteManifest(_ownership);
            }

            await AssertOwnedDatabaseAsync(master, _ownership);
            await AssertNoOtherDatabaseSessionsAsync(master, _ownership.DatabaseId!.Value);
            await using var compatibility = master.CreateCommand();
            compatibility.CommandText = $"ALTER DATABASE [{DatabaseName}] SET COMPATIBILITY_LEVEL = 170;";
            await compatibility.ExecuteNonQueryAsync();
        }
        catch
        {
            if (_databaseCreated && _ownership is not null)
            {
                try { await DisposeAsync(); }
                catch { /* Keep the ownership manifest for explicit recovery if safe cleanup cannot be proven. */ }
            }
            else if (_databaseCreated)
            {
                try { WriteManifest(ReadFixtureManifest() with { State = "CreatedWithoutVerifiedOwnership" }); }
                catch { /* The original failure is preserved; an unmarked database is never dropped. */ }
            }

            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (!_databaseCreated)
            return;

        var manifest = ReadFixtureManifest();
        ValidateManifestBelongsToThisFixture(manifest);
        if (manifest.State is not ("Owned" or "CleanupRefusedActiveSessions" or "DropValidated"))
            throw new InvalidOperationException("The SQL test database ownership state is not safe for cleanup; the database was left untouched.");

        await using var master = new SqlConnection(_target.MasterConnectionString);
        _target.AssertConnectionString(master.ConnectionString, "master");
        await master.OpenAsync();
        await ReadAndValidateServerIdentityAsync(master, "master");
        await AssertOwnedDatabaseAsync(master, manifest);

        if (!await WaitForNoOtherDatabaseSessionsAsync(master, manifest.DatabaseId!.Value))
        {
            WriteManifest(manifest with { State = "CleanupRefusedActiveSessions" });
            throw new InvalidOperationException("Cleanup refused because the fixture database still has SQL sessions; it was not forced offline or dropped.");
        }

        manifest = manifest with { State = "DropValidated" };
        WriteManifest(manifest);
        await using (var drop = master.CreateCommand())
        {
            drop.CommandText = $"DROP DATABASE [{DatabaseName}];";
            await drop.ExecuteNonQueryAsync();
        }

        await using (var verify = master.CreateCommand())
        {
            verify.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name;";
            verify.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = DatabaseName;
            if (Convert.ToInt32(await verify.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) != 0)
            {
                WriteManifest(manifest with { State = "DropUnconfirmed" });
                throw new InvalidOperationException("The owned SQL test database still exists after cleanup.");
            }
        }

        WriteManifest(manifest with { State = "Dropped" });
        _databaseCreated = false;
    }

    internal async Task AssertOpenConnectionIsFixtureOwnedAsync(SqlConnection connection)
    {
        if (!_databaseCreated || _ownership is null)
            throw new InvalidOperationException("The SQL test fixture does not own an initialized database.");

        _target.AssertConnectionString(connection.ConnectionString, DatabaseName);
        await ReadAndValidateServerIdentityAsync(connection, DatabaseName);
        var databaseIdentity = await ReadDatabaseIdentityAsync(connection);
        if (databaseIdentity.DatabaseId != _ownership.DatabaseId
            || databaseIdentity.DatabaseGuid != _ownership.SqlDatabaseGuid
            || !string.Equals(await ReadOwnershipMarkerAsync(connection), _ownership.OwnershipMarker, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The SQL test connection no longer identifies the fixture-owned database.");
        }

        if (!string.Equals(databaseIdentity.State, "ONLINE", StringComparison.OrdinalIgnoreCase)
            || databaseIdentity.CompatibilityLevel != 170)
        {
            throw new InvalidOperationException("The fixture-owned SQL database is not online at the expected compatibility level.");
        }
    }

    internal async Task EnableReadCommittedSnapshotForOwnedDatabaseAsync()
    {
        if (!_databaseCreated || _ownership is null)
            throw new InvalidOperationException("The SQL test fixture does not own an initialized database.");

        var manifest = ReadFixtureManifest();
        ValidateManifestBelongsToThisFixture(manifest);
        if (manifest.State != "Owned")
            throw new InvalidOperationException("The SQL test database is not in an owned state; its options were not changed.");

        await using var master = new SqlConnection(_target.MasterConnectionString);
        _target.AssertConnectionString(master.ConnectionString, "master");
        await master.OpenAsync();
        await AssertOwnedDatabaseAsync(master, manifest);
        await AssertNoOtherDatabaseSessionsAsync(master, manifest.DatabaseId!.Value);

        await using var command = master.CreateCommand();
        command.CommandText = $"ALTER DATABASE [{DatabaseName}] SET READ_COMMITTED_SNAPSHOT ON;";
        await command.ExecuteNonQueryAsync();
    }

    private PreparedInstanceManifest? LoadPreparedInstanceManifest()
    {
        if (!_target.IsLocalDb)
            return null;

        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("The named LocalDB fixture requires the authorized Windows user context.");

        var path = _target.RunManifestPath;
        if (path is null || !File.Exists(path))
            throw new InvalidOperationException("The prepared LocalDB execution manifest is missing; no SQL operation was performed.");

        PreparedInstanceManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<PreparedInstanceManifest>(File.ReadAllText(path)); }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            throw new InvalidOperationException("The prepared LocalDB execution manifest could not be read safely.");
        }

        var expectedDatabases = new[] { "master", "tempdb", "model", "msdb" };
        var currentSid = GetCurrentUserSid();
        if (manifest is null
            || manifest.SchemaVersion != 1
            || manifest.RunId != _runId
            || manifest.InstanceName != _target.LocalDbInstanceName
            || manifest.Owner != GetCurrentUserName()
            || manifest.OwnerSid != currentSid
            || manifest.SqlProcessOwnerSid != currentSid
            || manifest.State != "IsolationValidatedBeforeFixtureDdl"
            || !manifest.SqlIdentityValidated
            || manifest.UserDatabaseCountBeforeFixture != 0
            || manifest.SqlCurrentDatabase != "master"
            || manifest.DataSource != _target.DataSource
            || manifest.SqlProductVersion != manifest.RequestedVersion
            || manifest.SqlProcessId <= 0
            || manifest.SqlProcessName != "sqlservr.exe"
            || string.IsNullOrWhiteSpace(manifest.SqlServerName)
            || string.IsNullOrWhiteSpace(manifest.SqlInstanceName)
            || !manifest.SqlServerName.EndsWith("\\" + manifest.SqlInstanceName, StringComparison.OrdinalIgnoreCase)
            || manifest.InstancePipe is null
            || !manifest.InstancePipe.Contains(manifest.SqlInstanceName + "\\tsql\\query", StringComparison.OrdinalIgnoreCase)
            || manifest.InitialDatabases is null
            || !expectedDatabases.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(manifest.InitialDatabases.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The prepared LocalDB manifest does not prove this exact private instance and empty baseline.");
        }

        return manifest;
    }

    private void PrepareManifestDirectory()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVaultEmailProofRuns"));
        var directory = Path.GetFullPath(_manifestDirectory);
        if (!directory.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The SQL fixture manifest directory is outside its allowed temporary root.");

        if (_target.IsLocalDb)
        {
            if (!Directory.Exists(directory) || !File.Exists(_target.RunManifestPath))
                throw new InvalidOperationException("The prevalidated LocalDB run directory is missing; no SQL operation was performed.");
        }
        else
        {
            Directory.CreateDirectory(directory);
        }
    }

    private async Task<SqlServerIdentity> ReadAndValidateServerIdentityAsync(SqlConnection connection, string expectedDatabase)
    {
        _target.AssertConnectionString(connection.ConnectionString, expectedDatabase);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DB_NAME(), CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')), CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName')), CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')), CONVERT(int, SERVERPROPERTY('ProcessID')), SUSER_SNAME();";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("SQL Server did not return its test target identity.");

        var currentDatabase = reader.GetString(0);
        var identity = new SqlServerIdentity(
            ServerName: reader.GetString(1),
            InstanceName: reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
            ProductVersion: reader.GetString(3),
            ProcessId: reader.GetInt32(4),
            LoginName: reader.GetString(5));
        if (!string.Equals(currentDatabase, expectedDatabase, StringComparison.Ordinal))
            throw new InvalidOperationException("The SQL connection reached an unexpected database.");

        if (_preparedInstance is not null
            && (!string.Equals(identity.ProductVersion, _preparedInstance.RequestedVersion, StringComparison.Ordinal)
                || !string.Equals(identity.LoginName, _preparedInstance.Owner, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("The active SQL Server owner or version differs from the prepared LocalDB manifest.");
        }

        if (_target.IsLocalDb
            && (identity.ProcessId <= 0
                || !identity.InstanceName.StartsWith("LOCALDB#", StringComparison.OrdinalIgnoreCase)
                || !identity.ServerName.EndsWith("\\" + identity.InstanceName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("The SQL Server response does not identify a LocalDB engine reached through the named private instance.");
        }

        if (!_target.IsLocalDb && _serverIdentity is not null && _serverIdentity != identity)
            throw new InvalidOperationException("The SQL Server instance changed during this fixture run.");

        _serverIdentity = identity;
        return identity;
    }

    private static async Task<SqlDatabaseIdentity> ReadDatabaseIdentityAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT d.database_id, r.database_guid, d.create_date, d.state_desc, d.compatibility_level FROM sys.databases AS d INNER JOIN sys.database_recovery_status AS r ON r.database_id = d.database_id WHERE d.name = DB_NAME();";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || reader.IsDBNull(1))
            throw new InvalidOperationException("SQL Server did not return the fixture database identity.");

        return new SqlDatabaseIdentity(
            DatabaseId: reader.GetInt32(0),
            DatabaseGuid: reader.GetGuid(1),
            CreateDateUtc: DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc),
            State: reader.GetString(3),
            CompatibilityLevel: reader.GetByte(4));
    }

    private async Task AssertOwnedDatabaseAsync(SqlConnection master, FixtureOwnershipManifest manifest)
    {
        ValidateManifestBelongsToThisFixture(manifest);
        await ReadAndValidateServerIdentityAsync(master, "master");

        SqlDatabaseIdentity? databaseIdentity = null;
        for (var attempt = 0; attempt < 10 && databaseIdentity is null; attempt++)
        {
            await using var query = master.CreateCommand();
            query.CommandText = "SELECT d.database_id, r.database_guid, d.create_date, d.state_desc, d.compatibility_level FROM sys.databases AS d INNER JOIN sys.database_recovery_status AS r ON r.database_id = d.database_id WHERE d.name = @name;";
            query.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = DatabaseName;
            await using var reader = await query.ExecuteReaderAsync();
            if (await reader.ReadAsync() && !reader.IsDBNull(1))
            {
                databaseIdentity = new SqlDatabaseIdentity(
                    DatabaseId: reader.GetInt32(0),
                    DatabaseGuid: reader.GetGuid(1),
                    CreateDateUtc: DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc),
                    State: reader.GetString(3),
                    CompatibilityLevel: reader.GetByte(4));
                break;
            }

            if (attempt < 9)
                await Task.Delay(TimeSpan.FromMilliseconds(100));
        }
        if (databaseIdentity is null)
            throw new InvalidOperationException("The fixture-owned database is missing or has no SQL identity; cleanup was refused.");

        if (databaseIdentity.DatabaseId != manifest.DatabaseId
            || databaseIdentity.DatabaseGuid != manifest.SqlDatabaseGuid
            || databaseIdentity.CreateDateUtc != manifest.DatabaseCreateUtc
            || !string.Equals(databaseIdentity.State, "ONLINE", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The SQL database identity does not match the persistent fixture ownership manifest; cleanup was refused.");
        }

        await using var database = new SqlConnection(ConnectionString);
        _target.AssertConnectionString(database.ConnectionString, DatabaseName);
        await database.OpenAsync();
        await ReadAndValidateServerIdentityAsync(database, DatabaseName);
        var currentDatabaseIdentity = await ReadDatabaseIdentityAsync(database);
        var marker = await ReadOwnershipMarkerAsync(database);
        if (currentDatabaseIdentity.DatabaseId != manifest.DatabaseId
            || currentDatabaseIdentity.DatabaseGuid != manifest.SqlDatabaseGuid
            || currentDatabaseIdentity.CreateDateUtc != manifest.DatabaseCreateUtc
            || !string.Equals(marker, manifest.OwnershipMarker, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The SQL database marker does not match this fixture execution; cleanup was refused.");
        }
    }

    private async Task AssertNoOtherDatabaseSessionsAsync(SqlConnection master, int databaseId)
    {
        if (!await WaitForNoOtherDatabaseSessionsAsync(master, databaseId))
            throw new InvalidOperationException("A SQL test database has an unexpected user session; the operation was refused.");
    }

    private static async Task<bool> WaitForNoOtherDatabaseSessionsAsync(SqlConnection master, int databaseId)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (await CountOtherDatabaseSessionsAsync(master, databaseId) == 0)
                return true;
            await Task.Delay(TimeSpan.FromMilliseconds(50));
        }

        return await CountOtherDatabaseSessionsAsync(master, databaseId) == 0;
    }

    private static async Task<int> CountOtherDatabaseSessionsAsync(SqlConnection master, int databaseId)
    {
        await using var command = master.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE is_user_process = 1 AND database_id = @databaseId AND session_id <> @@SPID;";
        command.Parameters.Add("@databaseId", System.Data.SqlDbType.Int).Value = databaseId;
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string?> ReadOwnershipMarkerAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONVERT(nvarchar(256), value) FROM sys.extended_properties WHERE class = 0 AND name = @name;";
        command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = OwnershipMarkerName;
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private void ValidateManifestBelongsToThisFixture(FixtureOwnershipManifest manifest)
    {
        if (manifest.SchemaVersion != 1
            || manifest.RunId != _runId
            || manifest.InstanceName != (_target.LocalDbInstanceName ?? _target.DataSource)
            || manifest.DataSource != _target.DataSource
            || manifest.OwnerSid != GetCurrentUserSid()
            || manifest.DatabaseName != DatabaseName
            || manifest.DatabaseNameGuid != Guid.ParseExact(_databaseNameGuid, "N")
            || manifest.DatabaseId is null
            || manifest.SqlDatabaseGuid is null
            || manifest.DatabaseCreateUtc is null
            || manifest.OwnershipMarker != $"{_runId}|{_databaseNameGuid}")
        {
            throw new InvalidOperationException("The SQL fixture manifest does not prove ownership by this execution.");
        }
    }

    private FixtureOwnershipManifest ReadFixtureManifest()
    {
        if (!File.Exists(_databaseManifestPath))
            throw new InvalidOperationException("The persistent SQL fixture ownership manifest is missing; cleanup was refused.");

        try
        {
            return JsonSerializer.Deserialize<FixtureOwnershipManifest>(File.ReadAllText(_databaseManifestPath))
                ?? throw new InvalidOperationException("The persistent SQL fixture ownership manifest is empty; cleanup was refused.");
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            throw new InvalidOperationException("The persistent SQL fixture ownership manifest is unreadable; cleanup was refused.");
        }
    }

    private void WriteNewManifest(FixtureOwnershipManifest manifest)
    {
        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        using var stream = new FileStream(_databaseManifestPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(json);
    }

    private void WriteManifest(FixtureOwnershipManifest manifest)
    {
        var temporaryPath = _databaseManifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(JsonSerializer.Serialize(manifest, JsonOptions));

            File.Move(temporaryPath, _databaseManifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static string GetCurrentUserName() =>
        OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().Name : Environment.UserName;

    private static string GetCurrentUserSid() =>
        OperatingSystem.IsWindows()
            ? WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("The Windows test identity has no SID.")
            : "not-applicable";

    private sealed record PreparedInstanceManifest(
        int SchemaVersion,
        string? RunId,
        string? InstanceName,
        string? RequestedVersion,
        string? Owner,
        string? OwnerSid,
        string? State,
        bool SqlIdentityValidated,
        int UserDatabaseCountBeforeFixture,
        string? DataSource,
        string? SqlCurrentDatabase,
        string? SqlServerName,
        string? SqlInstanceName,
        string? SqlProductVersion,
        int SqlProcessId,
        string? SqlProcessOwnerSid,
        string? SqlProcessName,
        string? InstancePipe,
        string[]? InitialDatabases);

    private sealed record SqlServerIdentity(
        string ServerName,
        string InstanceName,
        string ProductVersion,
        int ProcessId,
        string LoginName);

    private sealed record SqlDatabaseIdentity(
        int DatabaseId,
        Guid DatabaseGuid,
        DateTime CreateDateUtc,
        string State,
        byte CompatibilityLevel);

    private sealed record FixtureOwnershipManifest(
        int SchemaVersion,
        string State,
        string RunId,
        string InstanceName,
        string DataSource,
        string Owner,
        string OwnerSid,
        string ServerName,
        string SqlInstanceName,
        string ProductVersion,
        int SqlProcessId,
        string DatabaseName,
        Guid DatabaseNameGuid,
        int? DatabaseId,
        Guid? SqlDatabaseGuid,
        DateTime? DatabaseCreateUtc,
        string? OwnershipMarker);
}
