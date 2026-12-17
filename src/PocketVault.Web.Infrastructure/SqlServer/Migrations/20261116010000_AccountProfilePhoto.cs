// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AccountProfilePhoto : Migration
{
    public const string Id = "20261116010000_AccountProfilePhoto";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "scope", schema: "dbo", table: "desktop_account_devices", type: "nvarchar(512)", maxLength: 512,
            nullable: false, defaultValue: "account.profile account.device");
        migrationBuilder.AddColumn<string>(name: "scope", schema: "dbo", table: "desktop_account_authorization_codes", type: "nvarchar(512)", maxLength: 512,
            nullable: false, defaultValue: "account.profile account.device");
        migrationBuilder.CreateTable(
            name: "account_profile_photos",
            schema: "dbo",
            columns: table => new
            {
                account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                photo_data = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_profile_photos", x => x.account_id);
                table.CheckConstraint("CK_account_profile_photos_size", "DATALENGTH(photo_data)>=1 AND DATALENGTH(photo_data)<=50000");
                table.ForeignKey("FK_account_profile_photos_accounts", x => x.account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "account_profile_photos", schema: "dbo");
        migrationBuilder.DropColumn(name: "scope", schema: "dbo", table: "desktop_account_authorization_codes");
        migrationBuilder.DropColumn(name: "scope", schema: "dbo", table: "desktop_account_devices");
    }
}
