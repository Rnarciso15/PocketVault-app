// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.DatabasePreflight;

const string ConnectionEnvironmentVariable = "ConnectionStrings__PocketVaultAuth";
const string ExpectedDataSourceVariable = "POCKETVAULT_SQLSERVER_EXPECTED_DATA_SOURCE";
const string ExpectedServerNameVariable = "POCKETVAULT_SQLSERVER_EXPECTED_SERVER_NAME";
const string ExpectedDatabaseVariable = "POCKETVAULT_SQLSERVER_EXPECTED_DATABASE";
const string ExpectedPrincipalVariable = "POCKETVAULT_SQLSERVER_EXPECTED_PRINCIPAL";
// Opcional: «true» declara que a base tem as tabelas billing_* do Sandbox (composição Academic); omisso = conjunto exato sem elas.
const string ExpectedBillingSandboxVariable = "POCKETVAULT_SQLSERVER_EXPECTED_BILLING_SANDBOX";

using var cancellation = new CancellationTokenSource();
ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};
Console.CancelKeyPress += cancelHandler;

try
{
    if (args.Length != 0) throw new InvalidOperationException();
    var connectionValue = Environment.GetEnvironmentVariable(ConnectionEnvironmentVariable);
    var expectedDataSource = Environment.GetEnvironmentVariable(ExpectedDataSourceVariable);
    var expectedServerName = Environment.GetEnvironmentVariable(ExpectedServerNameVariable);
    var expectedDatabase = Environment.GetEnvironmentVariable(ExpectedDatabaseVariable);
    var expectedPrincipal = Environment.GetEnvironmentVariable(ExpectedPrincipalVariable);
    if (string.IsNullOrWhiteSpace(connectionValue)
        || string.IsNullOrWhiteSpace(expectedDataSource)
        || string.IsNullOrWhiteSpace(expectedServerName)
        || string.IsNullOrWhiteSpace(expectedDatabase)
        || string.IsNullOrWhiteSpace(expectedPrincipal))
        throw new InvalidOperationException();

    var builder = new SqlConnectionStringBuilder(connectionValue);
    if (builder.IntegratedSecurity && !string.IsNullOrWhiteSpace(builder.UserID))
        throw new InvalidOperationException();

    await using var connection = new SqlConnection(builder.ConnectionString);
    await connection.OpenAsync(cancellation.Token);
    var identity = new SqlServerPreflightIdentity(
        ServerName: string.Empty,
        DatabaseName: string.Empty,
        PrincipalName: string.Empty,
        CompatibilityLevel: 0,
        MigrationIds: Array.Empty<string>(),
        TableNames: Array.Empty<string>());

    await using (var command = connection.CreateCommand())
    {
        command.CommandText = "SELECT CONVERT(nvarchar(256),SERVERPROPERTY('ServerName')), DB_NAME(), ORIGINAL_LOGIN(), compatibility_level FROM sys.databases WHERE database_id=DB_ID();";
        await using var reader = await command.ExecuteReaderAsync(cancellation.Token);
        if (!await reader.ReadAsync(cancellation.Token)) throw new InvalidOperationException();
        identity = identity with
        {
            ServerName = reader.GetString(0),
            DatabaseName = reader.GetString(1),
            PrincipalName = reader.GetString(2),
            CompatibilityLevel = reader.GetByte(3)
        };
    }

    var migrationIds = new List<string>();
    await using (var command = connection.CreateCommand())
    {
        command.CommandText = "SELECT migration_id FROM web_schema_migrations;";
        await using var reader = await command.ExecuteReaderAsync(cancellation.Token);
        while (await reader.ReadAsync(cancellation.Token)) migrationIds.Add(reader.GetString(0));
    }

    var efMigrationIds = new List<string>();
    await using (var command = connection.CreateCommand())
    {
        // Sem tabela de histórico EF a lista fica vazia e a política recusa (base ainda não migrada para ADR-0076).
        command.CommandText = "IF OBJECT_ID(N'dbo.__EFMigrationsHistory',N'U') IS NOT NULL SELECT MigrationId FROM dbo.__EFMigrationsHistory;";
        await using var reader = await command.ExecuteReaderAsync(cancellation.Token);
        while (await reader.ReadAsync(cancellation.Token)) efMigrationIds.Add(reader.GetString(0));
    }

    var tableNames = new List<string>();
    await using (var command = connection.CreateCommand())
    {
        command.CommandText = "SELECT name FROM sys.tables WHERE is_ms_shipped=0;";
        await using var reader = await command.ExecuteReaderAsync(cancellation.Token);
        while (await reader.ReadAsync(cancellation.Token)) tableNames.Add(reader.GetString(0));
    }

    SqlServerPreflightPolicy.Validate(
        builder,
        expectedDataSource,
        expectedServerName,
        expectedDatabase,
        expectedPrincipal,
        identity with { MigrationIds = migrationIds, TableNames = tableNames, EfMigrationIds = efMigrationIds },
        billingSandboxExpected: ParseBillingSandbox(Environment.GetEnvironmentVariable(ExpectedBillingSandboxVariable)));

    Console.WriteLine("SQL Server preflight: PASS (target identity and schema verified; read-only checks). ");
    return 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("SQL Server preflight: CANCELLED.");
    return 130;
}
catch (Exception)
{
    Console.Error.WriteLine("SQL Server preflight: FAIL (target identity, configuration or schema could not be verified).");
    return 1;
}
finally
{
    Console.CancelKeyPress -= cancelHandler;
}

static bool ParseBillingSandbox(string? value) => string.IsNullOrEmpty(value) ? false : value == "true" ? true : throw new InvalidOperationException();
