// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerDisposableFixtureTests : IClassFixture<SqlServerDisposableFixture>
{
    private readonly SqlServerDisposableFixture _fixture;

    public SqlServerDisposableFixtureTests(SqlServerDisposableFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Fixture_creates_an_isolated_localdb_database_with_compatibility_170()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DB_NAME(), compatibility_level FROM sys.databases WHERE database_id = DB_ID();";
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(_fixture.DatabaseName, reader.GetString(0));
        Assert.Equal((byte)170, reader.GetByte(1));
    }

    [Fact]
    public void Sql_server_composition_registers_the_readiness_checker_requested_by_the_host()
    {
        var services = new ServiceCollection();
        services.AddPocketVaultWebInfrastructure(_fixture.ConnectionString, Guid.NewGuid(), replicaPath: null);
        using var provider = services.BuildServiceProvider();

        Assert.IsType<SqlServerAuthSchemaReadinessChecker>(provider.GetRequiredService<SqlServerAuthSchemaReadinessChecker>());
    }

    [Fact]
    public async Task Readiness_rejects_an_empty_database_without_creating_schema_objects()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        var checker = new SqlServerAuthSchemaReadinessChecker(
            new SqlServerConnectionProvider(_fixture.ConnectionString));

        await Assert.ThrowsAsync<InvalidOperationException>(() => checker.AcquireServingLeaseAsync());

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.tables;";
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
    }

}

public sealed class SqlServerRuntimePermissionTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public Task InitializeAsync() => _fixture.InitializeAsync();
    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Readiness_rejects_a_database_owner_as_the_runtime_identity()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        var checker = new SqlServerAuthSchemaReadinessChecker(
            new SqlServerConnectionProvider(_fixture.ConnectionString));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => checker.AcquireServingLeaseAsync());

        Assert.Contains("schema modification privileges", error.Message, StringComparison.Ordinal);
    }
}

public sealed class SqlServerDisposableFixtureOwnershipTests
{
    [Fact]
    public async Task Fixture_persists_its_manifest_and_database_owner_marker()
    {
        var fixture = new SqlServerDisposableFixture();
        var runId = fixture.RunId;
        var databaseGuid = fixture.DatabaseName.Split('_')[2];
        var manifestPath = Path.Combine(
            Path.GetTempPath(),
            "PocketVaultEmailProofRuns",
            runId,
            $"database-{databaseGuid}.json");

        await fixture.InitializeAsync();
        try
        {
            Assert.True(File.Exists(manifestPath), "The fixture must persist ownership before exposing the database to tests.");

            await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT CONVERT(nvarchar(256), value) FROM sys.extended_properties WHERE class = 0 AND name = N'PocketVaultFixtureOwnership';";
            var marker = await command.ExecuteScalarAsync();
            Assert.Equal($"{runId}|{databaseGuid}", marker);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dispose_refuses_to_drop_a_database_while_an_unreleased_session_exists()
    {
        var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();

        try
        {
            await using (var active = new SqlConnection(fixture.ConnectionString))
            {
                await active.OpenAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DisposeAsync());
            }

            await fixture.DisposeAsync();
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }
}
