// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>A prontidão com privilégio mínimo exige também a PRESENÇA dos privilégios de runtime, não só a ausência de DDL.</summary>
public sealed class SqlServerRuntimePrivilegePresenceTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly SqlServerDisposableFixture _empty = new();
    private SqlServerRuntimePrincipal _runtime = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _empty.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _runtime = await SqlServerRuntimePrincipal.CreateAsync(_fixture, _empty);
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        await _empty.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Least_privilege_readiness_fails_closed_when_a_required_privilege_is_missing_and_never_names_principals()
    {
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_runtime.ForDatabase(_fixture)));
        var cases = new (string Revoke, string Missing)[]
        {
            ("REVOKE DELETE ON OBJECT::dbo.[write_idempotency] FROM [{0}];", "DELETE dbo.write_idempotency"),
            ("REVOKE UPDATE ([version]) ON OBJECT::dbo.[document_upload_leases] FROM [{0}];", "UPDATE dbo.document_upload_leases(version)"),
            ("REVOKE UPDATE ([used_bytes]) ON OBJECT::dbo.[cloud_storage_usage] FROM [{0}];", "UPDATE dbo.cloud_storage_usage(used_bytes)"),
            ("REVOKE INSERT ON OBJECT::dbo.[account_invites] FROM [{0}];", "INSERT dbo.account_invites"),
            ("REVOKE SELECT ON OBJECT::dbo.[pro_cloud_demo_terms] FROM [{0}];", "SELECT dbo.pro_cloud_demo_terms")
        };

        foreach (var (revoke, missing) in cases)
        {
            await _runtime.GrantCombinedRuntimePermissionsAsync();
            await using (var lease = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true))
                Assert.True(lease.IsHealthy);

            await using (var admin = await SqlServerTestConnection.OpenAsync(_fixture))
            {
                await _fixture.AssertOpenConnectionIsFixtureOwnedAsync(admin);
                await using var command = admin.CreateCommand();
                command.CommandText = string.Format(System.Globalization.CultureInfo.InvariantCulture, revoke, _runtime.RoleName);
                await command.ExecuteNonQueryAsync();
            }

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true));
            Assert.Contains("lacks required privileges", failure.Message, StringComparison.Ordinal);
            Assert.Contains(missing, failure.Message, StringComparison.Ordinal);
            foreach (var secret in new[] { _runtime.LoginName, _runtime.UserName, _runtime.RoleName, _fixture.DatabaseName, "Password" })
                Assert.DoesNotContain(secret, failure.Message, StringComparison.OrdinalIgnoreCase);

            // Com privilégio pleno (identidade do fixture) a verificação não se aplica: só vale com requireLeastPrivilege.
            await using var relaxed = await new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_runtime.ForDatabase(_fixture)))
                .AcquireServingLeaseAsync(requireLeastPrivilege: false);
            Assert.True(relaxed.IsHealthy);
        }
    }

    [Fact]
    public async Task Least_privilege_readiness_refuses_forbidden_privileges_beyond_ddl()
    {
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_runtime.ForDatabase(_fixture)));
        var cases = new (string Grant, string Revoke, string Expected)[]
        {
            ("ALTER ROLE db_datawriter ADD MEMBER [{0}];", "ALTER ROLE db_datawriter DROP MEMBER [{0}];", "db_datawriter"),
            ("ALTER ROLE db_datareader ADD MEMBER [{0}];", "ALTER ROLE db_datareader DROP MEMBER [{0}];", "db_datareader"),
            ("ALTER ROLE db_securityadmin ADD MEMBER [{0}];", "ALTER ROLE db_securityadmin DROP MEMBER [{0}];", "db_securityadmin"),
            ("ALTER ROLE db_accessadmin ADD MEMBER [{0}];", "ALTER ROLE db_accessadmin DROP MEMBER [{0}];", "db_accessadmin"),
            ("GRANT DELETE ON OBJECT::dbo.[accounts] TO [{0}];", "REVOKE DELETE ON OBJECT::dbo.[accounts] FROM [{0}];", "DELETE dbo.accounts"),
            ("GRANT UPDATE ([event_type]) ON OBJECT::dbo.[admin_auth_audit] TO [{0}];", "REVOKE UPDATE ([event_type]) ON OBJECT::dbo.[admin_auth_audit] FROM [{0}];", "UPDATE dbo.admin_auth_audit"),
            ("GRANT DELETE ON OBJECT::dbo.[feedback_admin_audit] TO [{0}];", "REVOKE DELETE ON OBJECT::dbo.[feedback_admin_audit] FROM [{0}];", "DELETE dbo.feedback_admin_audit"),
            ("GRANT UPDATE ON OBJECT::dbo.[beta_access_audit] TO [{0}];", "REVOKE UPDATE ON OBJECT::dbo.[beta_access_audit] FROM [{0}];", "UPDATE dbo.beta_access_audit"),
            ("GRANT ALTER ON SCHEMA::dbo TO [{0}];", "REVOKE ALTER ON SCHEMA::dbo FROM [{0}];", "ALTER SCHEMA::dbo"),
            ("GRANT CONTROL ON SCHEMA::dbo TO [{0}];", "REVOKE CONTROL ON SCHEMA::dbo FROM [{0}];", "CONTROL SCHEMA::dbo")
        };

        await _runtime.GrantCombinedRuntimePermissionsAsync();
        await using (var clean = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true))
            Assert.True(clean.IsHealthy);

        foreach (var (grant, revoke, expected) in cases)
        {
            await ExecuteAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, grant, _runtime.RoleName));
            try
            {
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true));
                Assert.Contains("forbidden privileges", failure.Message, StringComparison.Ordinal);
                Assert.Contains(expected, failure.Message, StringComparison.Ordinal);
                foreach (var secret in new[] { _runtime.LoginName, _runtime.UserName, _runtime.RoleName, _fixture.DatabaseName })
                    Assert.DoesNotContain(secret, failure.Message, StringComparison.OrdinalIgnoreCase);
            }
            finally { await ExecuteAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, revoke, _runtime.RoleName)); }
        }

        await using var again = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true);
        Assert.True(again.IsHealthy);
    }

    [Fact]
    public async Task An_unprepared_runtime_role_gets_an_actionable_but_sanitized_message()
    {
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_runtime.ForDatabase(_fixture)));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true));

        Assert.Contains("Grant-RuntimePermissions.sql", failure.Message, StringComparison.Ordinal);
        foreach (var secret in new[] { _runtime.LoginName, _runtime.UserName, _runtime.RoleName, _fixture.DatabaseName })
            Assert.DoesNotContain(secret, failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var admin = await SqlServerTestConnection.OpenAsync(_fixture);
        await _fixture.AssertOpenConnectionIsFixtureOwnedAsync(admin);
        await using var command = admin.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
