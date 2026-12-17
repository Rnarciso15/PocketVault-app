// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed record SqlServerPreflightIdentity(
    string ServerName,
    string DatabaseName,
    string PrincipalName,
    int CompatibilityLevel,
    IReadOnlyCollection<string> MigrationIds,
    IReadOnlyCollection<string> TableNames,
    IReadOnlyCollection<string>? EfMigrationIds = null);

public static class SqlServerPreflightPolicy
{
    public static void Validate(
        SqlConnectionStringBuilder connection,
        string expectedDataSource,
        string expectedServerName,
        string expectedDatabase,
        string expectedPrincipal,
        SqlServerPreflightIdentity actual)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(actual);
        if (string.IsNullOrWhiteSpace(expectedDataSource)
            || string.IsNullOrWhiteSpace(expectedServerName)
            || string.IsNullOrWhiteSpace(expectedDatabase)
            || string.IsNullOrWhiteSpace(expectedPrincipal)
            || !string.Equals(connection.DataSource, expectedDataSource, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(connection.InitialCatalog, expectedDatabase, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.ServerName, expectedServerName, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.DatabaseName, expectedDatabase, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.PrincipalName, expectedPrincipal, StringComparison.OrdinalIgnoreCase)
            || actual.CompatibilityLevel != 170
            || !actual.MigrationIds.ToHashSet(StringComparer.Ordinal).SetEquals(SqlServerAuthSchemaMigrator.GetMigrationIds())
            || !actual.TableNames.ToHashSet(StringComparer.Ordinal).SetEquals(SqlServerSchemaContract.RequiredTableNames)
            || actual.EfMigrationIds is null
            || !actual.EfMigrationIds.ToHashSet(StringComparer.Ordinal).SetEquals(SqlServerAuthSchemaMigrator.GetEfMigrationIds()))
        {
            throw new InvalidOperationException("The SQL Server target identity or schema does not match the expected deployment.");
        }
    }
}
