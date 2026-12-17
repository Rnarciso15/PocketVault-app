// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AcademicCloudStorageCapacity : Migration
{
    public const string Id = "20261115000100_AcademicCloudStorageCapacity";
    public const int AcademicMaxActiveAccounts = 25;
    public const long AcademicMaxStorageBytes = 15_000_000_000;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql($"""
        UPDATE dbo.beta_access_settings
        SET max_active_accounts=CASE WHEN max_active_accounts>{AcademicMaxActiveAccounts} THEN {AcademicMaxActiveAccounts} ELSE max_active_accounts END,
            max_storage_bytes=CASE WHEN max_storage_bytes>{AcademicMaxStorageBytes} THEN {AcademicMaxStorageBytes} ELSE max_storage_bytes END
        WHERE singleton=1;

        ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_accounts;
        ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_storage;
        ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_accounts
            CHECK(max_active_accounts >= 1 AND max_active_accounts <= {AcademicMaxActiveAccounts});
        ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_storage
            CHECK(max_storage_bytes > 0 AND max_storage_bytes <= {AcademicMaxStorageBytes});
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_accounts;
            ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_storage;
            ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_accounts CHECK(max_active_accounts BETWEEN 1 AND 1000000);
            ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_storage CHECK(max_storage_bytes>0);
            """);
    }
}
