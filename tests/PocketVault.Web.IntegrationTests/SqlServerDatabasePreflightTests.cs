// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.DatabasePreflight;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerDatabasePreflightTests
{
    [Fact]
    public void Accepts_only_the_exact_sql_server_target_and_current_schema()
    {
        var connection = new SqlConnectionStringBuilder("Server=(localdb)\\MSSQLLocalDB;Initial Catalog=PocketVaultTest;Integrated Security=true;Encrypt=false");
        var identity = new SqlServerPreflightIdentity(
            @"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", 170,
            PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthSchemaMigrator.GetMigrationIds(),
            ExpectedTables(), ExpectedEfMigrations());

        SqlServerPreflightPolicy.Validate(connection, @"(localdb)\MSSQLLocalDB", @"(localdb)\MSSQLLocalDB",
            "PocketVaultTest", "POCKETVAULT_TEST", identity);
    }

    [Theory]
    [InlineData("wrong-server", "PocketVaultTest", "POCKETVAULT_TEST", 170)]
    [InlineData(@"(localdb)\MSSQLLocalDB", "wrong-database", "POCKETVAULT_TEST", 170)]
    [InlineData(@"(localdb)\MSSQLLocalDB", "PocketVaultTest", "wrong-principal", 170)]
    [InlineData(@"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", 150)]
    public void Rejects_a_mismatched_identity_or_compatibility(string server, string database, string principal, int compatibility)
    {
        var connection = new SqlConnectionStringBuilder("Server=(localdb)\\MSSQLLocalDB;Initial Catalog=PocketVaultTest;Integrated Security=true;Encrypt=false");
        var identity = new SqlServerPreflightIdentity(server, database, principal, compatibility,
            PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthSchemaMigrator.GetMigrationIds(),
            ExpectedTables(), ExpectedEfMigrations());

        var error = Assert.Throws<InvalidOperationException>(() => SqlServerPreflightPolicy.Validate(connection,
            @"(localdb)\MSSQLLocalDB", @"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", identity));
        Assert.DoesNotContain("PocketVaultTest", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_migration_or_table_drift()
    {
        var connection = new SqlConnectionStringBuilder("Server=(localdb)\\MSSQLLocalDB;Initial Catalog=PocketVaultTest;Integrated Security=true;Encrypt=false");
        var identity = new SqlServerPreflightIdentity(@"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", 170,
            ["unknown"], ["accounts"]);

        Assert.Throws<InvalidOperationException>(() => SqlServerPreflightPolicy.Validate(connection,
            @"(localdb)\MSSQLLocalDB", @"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", identity));
    }

    [Fact]
    public void Rejects_a_database_without_the_ef_migration_history()
    {
        var connection = new SqlConnectionStringBuilder(@"Server=(localdb)\MSSQLLocalDB;Initial Catalog=PocketVaultTest;Integrated Security=true;Encrypt=false");
        foreach (var efMigrations in new string[]?[] { null, [], ["20261111000000_LegacySchemaBaseline"], ExpectedEfMigrations().Append("29991231000000_Unknown").ToArray() })
        {
            var identity = new SqlServerPreflightIdentity(@"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", 170,
                PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthSchemaMigrator.GetMigrationIds(), ExpectedTables(), efMigrations);
            Assert.Throws<InvalidOperationException>(() => SqlServerPreflightPolicy.Validate(connection,
                @"(localdb)\MSSQLLocalDB", @"(localdb)\MSSQLLocalDB", "PocketVaultTest", "POCKETVAULT_TEST", identity));
        }
    }

    private static string[] ExpectedEfMigrations() =>
        PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthSchemaMigrator.GetEfMigrationIds().ToArray();

    private static string[] ExpectedTables() =>
        PocketVault.Web.Infrastructure.SqlServer.SqlServerSchemaContract.RequiredTableNames.ToArray();
}
