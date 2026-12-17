// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Recovery;

namespace PocketVault.WebBackup.Tests.Recovery;

public sealed class DisposableSqlTargetTests
{
    [Fact]
    public void Accepts_only_known_local_disposable_SQL_targets()
    {
        Assert.True(DisposableSqlTarget.IsAllowedConnectionString(
            "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog=master;Encrypt=false;"));
        Assert.False(DisposableSqlTarget.IsAllowedConnectionString(
            "Server=127.0.0.1,14333;User ID=sa;Password=synthetic-password;Initial Catalog=master;Encrypt=true;TrustServerCertificate=true;"));
        Assert.False(DisposableSqlTarget.IsAllowedConnectionString(
            "Server=database.example.test;User ID=sa;Password=synthetic-password;Initial Catalog=master;Encrypt=true;TrustServerCertificate=true;"));
        Assert.False(DisposableSqlTarget.IsAllowedConnectionString(
            "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog=PocketVault;Encrypt=false;"));
    }

    [Fact]
    public void Restore_database_names_are_generated_and_fixture_owned()
    {
        var name = DisposableSqlTarget.CreateDatabaseName();

        Assert.StartsWith("PocketVaultRestore_", name, StringComparison.Ordinal);
        Assert.True(Guid.TryParseExact(name["PocketVaultRestore_".Length..], "N", out _));
        Assert.False(DisposableSqlTarget.IsOwnedDatabaseName("PocketVaultRestore_admin"));
    }
}
