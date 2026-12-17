// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerTestTargetTests
{
    [Fact]
    public void RequiresAnExplicitSqlTargetInsteadOfFallingBackToTheSharedLocalDb()
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(null, null));
    }

    [Fact]
    public void AcceptsOnlyAnExplicitNamedPocketVaultLocalDbInstanceAndRunId()
    {
        var target = SqlServerTestTarget.FromValues(
            connectionString: null,
            portValue: null,
            localDbInstanceName: "PocketVaultEmailProof_0123456789abcdef0123456789abcdef",
            runId: "abcdef0123456789abcdef0123456789");

        Assert.False(target.IsDocker);
        Assert.Equal(@"(localdb)\PocketVaultEmailProof_0123456789abcdef0123456789abcdef", target.DataSource);
        Assert.Equal("master", target.InitialCatalog);
    }

    [Fact]
    public void FixtureDatabaseNameCarriesTheRunGuidAndItsOwnDatabaseGuid()
    {
        const string runId = "abcdef0123456789abcdef0123456789";
        var target = SqlServerTestTarget.FromValues(
            connectionString: null,
            portValue: null,
            localDbInstanceName: "PocketVaultEmailProof_0123456789abcdef0123456789abcdef",
            runId);
        var fixture = new SqlServerDisposableFixture(target);

        Assert.Matches($"^PocketVaultTest_{runId}_[0-9a-f]{{32}}$", fixture.DatabaseName);
    }

    [Theory]
    [InlineData("MSSQLLocalDB", "abcdef0123456789abcdef0123456789")]
    [InlineData("PocketVaultEmailProof_invalid", "abcdef0123456789abcdef0123456789")]
    [InlineData("PocketVaultEmailProof_0123456789abcdef0123456789abcdef", null)]
    [InlineData(null, "abcdef0123456789abcdef0123456789")]
    public void RejectsIncompleteOrNonPrivateLocalDbTargets(string? instance, string? runId)
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(null, null, instance, runId));
    }

    [Fact]
    public void RejectsCombiningNamedLocalDbWithDockerConfiguration()
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(
            "Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;Encrypt=True;TrustServerCertificate=True",
            "43127",
            "PocketVaultEmailProof_0123456789abcdef0123456789abcdef",
            "abcdef0123456789abcdef0123456789"));
    }

    [Fact]
    public void AcceptsOnlyAnExplicitComposeConnectionToLoopbackMaster()
    {
        var target = SqlServerTestTarget.FromValues(
            "Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;Encrypt=True;TrustServerCertificate=True",
            "43127");

        Assert.True(target.IsDocker);
        Assert.Equal(43127, target.Port);
        Assert.Equal("master", target.InitialCatalog);
    }

    [Fact]
    public void AcceptsDockerConnectionPasswordsFromTheDisposableEnvironmentAlphabet()
    {
        const string password = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!%+=-_";
        var target = SqlServerTestTarget.FromValues(
            $"Server=127.0.0.1,43127;Database=master;User ID=sa;Password={password};Encrypt=True;TrustServerCertificate=True;Persist Security Info=False",
            "43127");

        Assert.True(target.IsDocker);
        Assert.Equal(password, new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(target.MasterConnectionString).Password);
    }

    [Fact]
    public void FixtureOwnedDockerDatabaseConnectionsDisablePooling()
    {
        const string runId = "abcdef0123456789abcdef0123456789";
        const string databaseId = "0123456789abcdef0123456789abcdef";
        var target = SqlServerTestTarget.FromValues(
            "Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;Encrypt=True;TrustServerCertificate=True",
            "43127");

        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            target.ForDatabase($"PocketVaultTest_{runId}_{databaseId}"));

        Assert.False(connection.Pooling);
    }

    [Fact]
    public void DockerTargetUsesItsRunGuidForFixtureOwnedDatabases()
    {
        const string runId = "abcdef0123456789abcdef0123456789";
        var target = SqlServerTestTarget.FromValues(
            "Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;Encrypt=True;TrustServerCertificate=True",
            "43127",
            localDbInstanceName: null,
            runId);

        Assert.True(target.IsDocker);
        Assert.Equal(runId, target.RunId);
        Assert.Throws<InvalidOperationException>(() => target.ForDatabase(
            "PocketVaultTest_0123456789abcdef0123456789abcdef_0123456789abcdef0123456789abcdef"));
    }

    [Fact]
    public void RejectsNonGuidDockerRunIds()
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(
            "Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;Encrypt=True;TrustServerCertificate=True",
            "43127",
            localDbInstanceName: null,
            runId: "../../outside"));
    }

    [Fact]
    public void AcceptsOnlyGuidOwnedDisposableLocalDbInstances()
    {
        var target = SqlServerTestTarget.FromLocalDbInstance("PocketVaultE2E_" + Guid.NewGuid().ToString("N"));
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(target.MasterConnectionString);

        Assert.False(target.IsDocker);
        Assert.Contains("(localdb)\\PocketVaultE2E_", target.DataSource, StringComparison.Ordinal);
        Assert.Equal("master", target.InitialCatalog);
        Assert.False(connection.Pooling);
        Assert.False(connection.PersistSecurityInfo);
    }

    [Theory]
    [InlineData("MSSQLLocalDB")]
    [InlineData("PocketVaultE2E_not-a-guid")]
    [InlineData("PocketVaultE2E_0123456789abcdef0123456789ABCDEF")]
    public void RejectsNonFixtureOwnedOrNonCanonicalLocalDbInstances(string instance)
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromLocalDbInstance(instance));
    }

    [Theory]
    [InlineData("Server=sql.example.test,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;TrustServerCertificate=True", "43127")]
    [InlineData("Server=127.0.0.1,43127;Database=master;Integrated Security=True;TrustServerCertificate=True", "43127")]
    [InlineData("Server=127.0.0.1,43127;Database=PocketVault;User ID=sa;Password=Synthetic-Test-Only-42!;TrustServerCertificate=True", "43127")]
    [InlineData("Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;TrustServerCertificate=True", "43128")]
    public void RejectsUnsafeDockerTargetsBeforeDatabaseOperations(string connectionString, string port)
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(connectionString, port));
    }

    [Theory]
    [InlineData(null, "43127")]
    [InlineData("Server=127.0.0.1,43127;Database=master;User ID=sa;Password=Synthetic-Test-Only-42!;TrustServerCertificate=True", null)]
    [InlineData("", "43127")]
    public void RejectsIncompleteComposeConfiguration(string? connectionString, string? port)
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(connectionString, port));
    }

}
