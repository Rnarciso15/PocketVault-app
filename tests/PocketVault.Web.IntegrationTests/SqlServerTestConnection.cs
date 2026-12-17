// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests;

internal static class SqlServerTestConnection
{
    public static async Task<SqlConnection> OpenAsync(SqlServerDisposableFixture fixture)
    {
        var builder = new SqlConnectionStringBuilder(fixture.ConnectionString);
        fixture.Target.AssertConnectionString(builder.ConnectionString, fixture.DatabaseName);

        var connection = new SqlConnection(builder.ConnectionString);
        try
        {
            await connection.OpenAsync();
            await fixture.AssertOpenConnectionIsFixtureOwnedAsync(connection);

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
