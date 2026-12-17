// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Impede deriva entre os scripts GRANT operacionais, a matriz de produção e as matrizes dos testes de runtime.</summary>
public sealed class RuntimeGrantScriptDriftTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_operational_grant_script_grants_exactly_the_privileges_of_the_runtime_test_matrices()
    {
        var role = "pvdrift_" + Guid.NewGuid().ToString("N");
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await _fixture.AssertOpenConnectionIsFixtureOwnedAsync(connection);
        await ExecuteAsync(connection, $"CREATE ROLE [{role}] AUTHORIZATION dbo;");
        var othersBefore = await OtherPrincipalsPermissionsAsync(connection, role);

        await ExecuteAsync(connection, ScriptFor(role));

        // O script não pode alterar as permissões de mais ninguém (por exemplo um GRANT a public).
        Assert.Equal(othersBefore, await OtherPrincipalsPermissionsAsync(connection, role));

        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            "SCHEMA|dbo|VIEW DEFINITION||G",
            "OBJECT_OR_COLUMN|web_schema_migrations|SELECT||G",
            "OBJECT_OR_COLUMN|__EFMigrationsHistory|SELECT||G"
        };
        foreach (var (table, permission) in SqlServerRuntimePrincipal.ExpectedTablePermissions)
            expected.Add($"OBJECT_OR_COLUMN|{table}|{permission}||G");
        foreach (var (table, column) in SqlServerRuntimePrincipal.ExpectedUpdateColumns)
            expected.Add($"OBJECT_OR_COLUMN|{table}|UPDATE|{column}|G");

        Assert.Equal(expected.OrderBy(item => item, StringComparer.Ordinal), await EffectivePermissionsAsync(connection, role));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("public")]
    [InlineData("db_owner")]
    [InlineData("pvdrift-bad-name")]
    [InlineData("user")]
    public async Task The_grant_scripts_refuse_a_missing_fixed_public_user_or_malformed_role_and_grant_nothing(string kind)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await _fixture.AssertOpenConnectionIsFixtureOwnedAsync(connection);
        var suffix = Guid.NewGuid().ToString("N");
        var name = kind switch
        {
            "missing" => "pvdrift_missing_" + suffix,
            "user" => "pvdrift_user_" + suffix,
            _ => kind
        };
        if (kind == "user") await ExecuteAsync(connection, $"CREATE USER [{name}] WITHOUT LOGIN;");
        var before = await OtherPrincipalsPermissionsAsync(connection, "none");

        foreach (var file in new[] { "Grant-RuntimePermissions.sql" })
        {
            var failure = await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => ExecuteAsync(connection, ScriptFor(name, file)));
            Assert.Contains("nada foi concedido", failure.Message, StringComparison.Ordinal);
        }

        Assert.Equal(before, await OtherPrincipalsPermissionsAsync(connection, "none"));
    }

    [Fact]
    public void The_production_runtime_matrix_equals_the_runtime_test_matrices()
    {
        Assert.Equal(
            SqlServerRuntimePrincipal.ExpectedTablePermissions.OrderBy(item => item).ToArray(),
            SqlServerRuntimeGrantMatrix.TablePermissions.OrderBy(item => item).ToArray());
        Assert.Equal(
            SqlServerRuntimePrincipal.ExpectedUpdateColumns.OrderBy(item => item).ToArray(),
            SqlServerRuntimeGrantMatrix.UpdateColumns.OrderBy(item => item).ToArray());
    }

    [Fact]
    public void The_matrices_never_grant_schema_billing_admin_or_account_delete_privileges()
    {
        var tables = SqlServerRuntimeGrantMatrix.TablePermissions;
        Assert.DoesNotContain(tables, item => item.Table.StartsWith("billing_", StringComparison.Ordinal));
        Assert.DoesNotContain(("accounts", "DELETE"), tables);
        Assert.DoesNotContain(tables, item => item.Permission is not ("SELECT" or "INSERT" or "DELETE"));
        // Tabelas de auditoria/histórico: só SELECT/INSERT; nunca UPDATE (nem de colunas) nem DELETE.
        var append = new[] { "admin_auth_audit", "feedback_admin_audit", "commercial_catalog_audit", "commercial_catalog_versions", "beta_access_audit" };
        Assert.DoesNotContain(tables, item => append.Contains(item.Table) && item.Permission == "DELETE");
        Assert.DoesNotContain(SqlServerRuntimeGrantMatrix.UpdateColumns, item => append.Contains(item.Table));
        // Os administradores só são criados/removidos pelo comando de operador (ligação de migração).
        Assert.DoesNotContain(tables, item => item.Table == "admin_principals" && item.Permission != "SELECT");
        Assert.DoesNotContain(SqlServerRuntimeGrantMatrix.UpdateColumns, item => item.Table == "admin_principals"
            && item.Column is "password_hash" or "totp_secret_protected" or "permissions" or "login_normalized" or "administrator_id");
    }

    internal static string ScriptFor(string role, string file = "Grant-RuntimePermissions.sql")
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "scripts", "sql", file));
        return script.Replace("$(RuntimeRole)", role, StringComparison.Ordinal);
    }

    private static async Task ExecuteAsync(Microsoft.Data.SqlClient.SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string[]> OtherPrincipalsPermissionsAsync(Microsoft.Data.SqlClient.SqlConnection connection, string role)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT principal.name,p.class_desc,p.major_id,p.minor_id,p.permission_name,p.state FROM sys.database_permissions p JOIN sys.database_principals principal ON principal.principal_id=p.grantee_principal_id WHERE principal.name<>@role AND principal.name NOT LIKE N'pvdrift[_]%';";
        command.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = role;
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(string.Join('|', reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetString(4), reader.GetString(5)));
        rows.Sort(StringComparer.Ordinal);
        return rows.ToArray();
    }

    private static async Task<string[]> EffectivePermissionsAsync(Microsoft.Data.SqlClient.SqlConnection connection, string role)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT p.class_desc,CASE WHEN p.class=3 THEN SCHEMA_NAME(p.major_id) ELSE OBJECT_NAME(p.major_id) END,p.permission_name,COALESCE(COL_NAME(p.major_id,p.minor_id),N''),p.state FROM sys.database_permissions p JOIN sys.database_principals principal ON principal.principal_id=p.grantee_principal_id WHERE principal.name=@role AND p.state IN('G','W');";
        command.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = role;
        var actual = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            actual.Add($"{reader.GetString(0)}|{reader.GetString(1)}|{reader.GetString(2)}|{reader.GetString(3)}|{reader.GetString(4)}");
        return actual.OrderBy(item => item, StringComparer.Ordinal).ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root could not be resolved.");
    }
}
