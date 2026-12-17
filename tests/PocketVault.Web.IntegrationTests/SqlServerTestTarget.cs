// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests;

internal sealed class SqlServerTestTarget
{
    private const string LocalDbInstancePrefix = "PocketVaultEmailProof_";
    private const string LocalDbRunIdEnvironmentVariable = "POCKETVAULT_TEST_SQL_RUN_ID";
    // Mecanismo da Cloud/E2E (instância «PocketVaultE2E_<guid>»), mantido ao lado do mecanismo da prova de email.
    public const string LocalDbInstanceEnvironmentVariable = "POCKETVAULT_TEST_SQL_INSTANCE";

    private SqlServerTestTarget(
        string masterConnectionString,
        string dataSource,
        int port,
        bool isDocker,
        string? localDbInstanceName = null,
        string? runId = null)
    {
        MasterConnectionString = masterConnectionString;
        DataSource = dataSource;
        Port = port;
        IsDocker = isDocker;
        LocalDbInstanceName = localDbInstanceName;
        RunId = runId;
        InitialCatalog = new SqlConnectionStringBuilder(masterConnectionString).InitialCatalog;
    }

    public string MasterConnectionString { get; }
    public string DataSource { get; }
    public int Port { get; }
    public bool IsDocker { get; }
    public bool IsLocalDb => LocalDbInstanceName is not null;
    public string? LocalDbInstanceName { get; }
    public string? RunId { get; }
    public string? RunManifestPath => RunId is null
        ? null
        : Path.Combine(Path.GetTempPath(), "PocketVaultEmailProofRuns", RunId, "manifest.json");
    public string InitialCatalog { get; }

    public static SqlServerTestTarget FromEnvironment()
    {
        var instance = Environment.GetEnvironmentVariable(LocalDbInstanceEnvironmentVariable);
        if (instance is not null)
        {
            if (Environment.GetEnvironmentVariable("POCKETVAULT_TEST_SQL_CONNECTION") is not null
                || Environment.GetEnvironmentVariable("POCKETVAULT_TEST_SQL_PORT") is not null
                || Environment.GetEnvironmentVariable("POCKETVAULT_TEST_SQL_LOCALDB_INSTANCE") is not null
                || Environment.GetEnvironmentVariable(LocalDbRunIdEnvironmentVariable) is not null)
                throw new InvalidOperationException("The disposable LocalDB instance configuration is invalid.");
            return FromLocalDbInstance(instance);
        }

        return FromValues(
            Environment.GetEnvironmentVariable("POCKETVAULT_TEST_SQL_CONNECTION"),
            Environment.GetEnvironmentVariable("POCKETVAULT_TEST_SQL_PORT"),
            Environment.GetEnvironmentVariable("POCKETVAULT_TEST_SQL_LOCALDB_INSTANCE"),
            Environment.GetEnvironmentVariable(LocalDbRunIdEnvironmentVariable));
    }

    public static SqlServerTestTarget FromLocalDbInstance(string instance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        if (!instance.StartsWith("PocketVaultE2E_", StringComparison.Ordinal)
            || !Guid.TryParseExact(instance["PocketVaultE2E_".Length..], "N", out var id)
            || !string.Equals(instance["PocketVaultE2E_".Length..], id.ToString("N"), StringComparison.Ordinal))
            throw new InvalidOperationException("The disposable LocalDB instance configuration is invalid.");

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = $@"(localdb)\{instance}",
            InitialCatalog = "master",
            IntegratedSecurity = true,
            Encrypt = false,
            Pooling = false,
            PersistSecurityInfo = false
        };
        return new SqlServerTestTarget(builder.ConnectionString, builder.DataSource, 0, false);
    }

    public static SqlServerTestTarget FromValues(
        string? connectionString,
        string? portValue,
        string? localDbInstanceName = null,
        string? runId = null)
    {
        if (localDbInstanceName is not null)
        {
            if (connectionString is not null || portValue is not null
                || !localDbInstanceName.StartsWith(LocalDbInstancePrefix, StringComparison.Ordinal)
                || !IsCanonicalGuidN(localDbInstanceName[LocalDbInstancePrefix.Length..])
                || !IsCanonicalGuidN(runId))
            {
                throw new InvalidOperationException("The disposable LocalDB target must name a private PocketVault instance and a run GUID, without Docker settings.");
            }

            var dataSource = $@"(localdb)\{localDbInstanceName}";
            var localDbBuilder = new SqlConnectionStringBuilder
            {
                DataSource = dataSource,
                IntegratedSecurity = true,
                InitialCatalog = "master",
                Encrypt = false,
                Pooling = false,
                PersistSecurityInfo = false
            };
            return new SqlServerTestTarget(localDbBuilder.ConnectionString, dataSource, 0, false, localDbInstanceName, runId);
        }

        if (connectionString is null && portValue is null)
            throw new InvalidOperationException("An explicit disposable SQL test target is required; the shared MSSQLLocalDB fallback is disabled.");

        if (runId is not null && !IsCanonicalGuidN(runId))
            throw new InvalidOperationException("The disposable Docker SQL target run ID must be a canonical GUID.");

        if (string.IsNullOrWhiteSpace(connectionString)
            || !int.TryParse(portValue, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port)
            || port is < 1 or > 65535)
        {
            throw new InvalidOperationException("The disposable SQL test target configuration is incomplete or invalid.");
        }

        SqlConnectionStringBuilder builder;
        try { builder = new SqlConnectionStringBuilder(connectionString); }
        catch (ArgumentException) { throw new InvalidOperationException("The disposable SQL test target connection string is invalid."); }

        var expectedLoopback = $"127.0.0.1,{port}";
        if (builder.IntegratedSecurity
            || !string.Equals(builder.UserID, "sa", StringComparison.Ordinal)
            || string.IsNullOrEmpty(builder.Password)
            || !string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase)
            || (!string.Equals(builder.DataSource, expectedLoopback, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(builder.DataSource, $"localhost,{port}", StringComparison.OrdinalIgnoreCase))
            || !builder.Encrypt
            || !builder.TrustServerCertificate
            || !string.IsNullOrEmpty(builder.AttachDBFilename))
        {
            throw new InvalidOperationException("The disposable SQL test target must use SQL authentication on the expected loopback port and master database.");
        }

        builder.PersistSecurityInfo = false;
        return new SqlServerTestTarget(builder.ConnectionString, builder.DataSource, port, true, runId: runId);
    }

    public string ForDatabase(string databaseName)
    {
        const string prefix = "PocketVaultTest_";
        var parts = databaseName.StartsWith(prefix, StringComparison.Ordinal)
            ? databaseName[prefix.Length..].Split('_')
            : [];
        if (parts.Length != 2
            || !IsCanonicalGuidN(parts[0])
            || !IsCanonicalGuidN(parts[1])
            || (RunId is not null && !string.Equals(parts[0], RunId, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("The disposable SQL test database name is not fixture-owned.");
        }

        var builder = new SqlConnectionStringBuilder(MasterConnectionString)
        {
            InitialCatalog = databaseName,
            Pooling = false
        };
        return builder.ConnectionString;
    }

    public void AssertConnectionString(string connectionString, string expectedDatabase)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!string.Equals(builder.DataSource, DataSource, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(builder.InitialCatalog, expectedDatabase, StringComparison.Ordinal)
            || builder.IntegratedSecurity == IsDocker
            || !string.IsNullOrEmpty(builder.AttachDBFilename)
            || (IsDocker && (builder.UserID != "sa" || builder.PersistSecurityInfo))
            || (IsLocalDb && (!string.IsNullOrEmpty(builder.UserID)
                || !string.IsNullOrEmpty(builder.Password)
                || builder.Pooling
                || builder.Encrypt)))
        {
            throw new InvalidOperationException("The SQL test connection does not match its fixture-owned target.");
        }
    }

    private static bool IsCanonicalGuidN(string? value) =>
        value is { Length: 32 }
        && Guid.TryParseExact(value, "N", out var parsed)
        && string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);
}
