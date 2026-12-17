// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class ExtensionEntryWrites : Migration
{
    public const string Id = "20261114000300_ExtensionEntryWrites";
    protected override void Up(MigrationBuilder migration) => ChangeScopes(migration, true);
    protected override void Down(MigrationBuilder migration) => ChangeScopes(migration, false);

    private static void ChangeScopes(MigrationBuilder migration, bool allowWrites)
    {
        foreach (var table in new[] { "extension_grants", "extension_auth_transactions", "extension_authorization_codes" })
        {
            // Os CHECK originais não tinham nome explícito; resolve só a restrição da coluna scope desta tabela.
            migration.Sql($"""
                DECLARE @name sysname, @sql nvarchar(max);
                IF (SELECT COUNT(*) FROM sys.check_constraints c
                    WHERE c.parent_object_id=OBJECT_ID(N'dbo.{table}')
                    AND (c.parent_column_id=COLUMNPROPERTY(OBJECT_ID(N'dbo.{table}'),N'scope',N'ColumnId') OR c.name=N'CK_{table}_scope')) <> 1
                    THROW 51000, 'Extension scope constraint shape is incompatible.', 1;
                SELECT @name=c.name FROM sys.check_constraints c
                    WHERE c.parent_object_id=OBJECT_ID(N'dbo.{table}')
                    AND (c.parent_column_id=COLUMNPROPERTY(OBJECT_ID(N'dbo.{table}'),N'scope',N'ColumnId') OR c.name=N'CK_{table}_scope');
                SET @sql=N'ALTER TABLE dbo.{table} DROP CONSTRAINT '+QUOTENAME(@name);
                EXEC sp_executesql @sql;
                ALTER TABLE dbo.{table} WITH CHECK ADD CONSTRAINT CK_{table}_scope
                    CHECK((scope COLLATE Latin1_General_100_BIN2=N'vault.read' AND DATALENGTH(scope)=DATALENGTH(N'vault.read'))
                    {(allowWrites ? "OR (scope COLLATE Latin1_General_100_BIN2=N'vault.read vault.entries.write' AND DATALENGTH(scope)=DATALENGTH(N'vault.read vault.entries.write'))" : "")});
                """);
        }
    }
}
