// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

public static class SqlServerRuntimePrivilegePolicy
{
    public static bool RequiresLeastPrivilege(bool isProduction, bool allowSchemaModificationPrivileges)
        => isProduction && !allowSchemaModificationPrivileges;
}
