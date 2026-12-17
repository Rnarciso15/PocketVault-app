// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerConnectionStringsTests
{
    private const string Base = "Data Source=db.invalid,1433;Initial Catalog=pv;User ID=u;Password=synthetic-x;Encrypt=True";

    [Fact]
    public void The_pool_never_blocks_after_a_failed_connection_unless_the_owner_chose_otherwise()
    {
        var added = new SqlConnectionStringBuilder(SqlServerConnectionStrings.WithNeverBlockingPool(Base));
        Assert.Equal(PoolBlockingPeriod.NeverBlock, added.PoolBlockingPeriod);
        Assert.Equal("db.invalid,1433", added.DataSource);
        Assert.Equal("pv", added.InitialCatalog);

        var explicitChoice = Base + ";Pool Blocking Period=AlwaysBlock";
        Assert.Equal(explicitChoice, SqlServerConnectionStrings.WithNeverBlockingPool(explicitChoice));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a connection string")]
    public void An_empty_or_invalid_string_comes_back_unchanged(string value) =>
        Assert.Equal(value, SqlServerConnectionStrings.WithNeverBlockingPool(value));
}
