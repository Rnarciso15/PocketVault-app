// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Hosting;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerRuntimePrivilegePolicyTests
{
    [Fact]
    public void Production_requires_least_privilege_by_default()
    {
        Assert.True(SqlServerRuntimePrivilegePolicy.RequiresLeastPrivilege(isProduction: true, allowSchemaModificationPrivileges: false));
    }

    [Fact]
    public void Explicit_override_skips_only_the_runtime_privilege_requirement()
    {
        Assert.False(SqlServerRuntimePrivilegePolicy.RequiresLeastPrivilege(isProduction: true, allowSchemaModificationPrivileges: true));
    }

    [Fact]
    public void Non_production_does_not_require_the_production_privilege_check()
    {
        Assert.False(SqlServerRuntimePrivilegePolicy.RequiresLeastPrivilege(isProduction: false, allowSchemaModificationPrivileges: false));
    }
}
