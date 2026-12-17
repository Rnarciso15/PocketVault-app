// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>Contador global inicializado pelo migrator explícito, sob o lock exclusivo de schema.</summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class CloudStorageUsage : Migration
{
    public const string Id = "20261116000100_CloudStorageUsage";
    public const string TableName = "cloud_storage_usage";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: TableName,
            schema: "dbo",
            columns: table => new
            {
                singleton = table.Column<bool>(type: "bit", nullable: false),
                used_bytes = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cloud_storage_usage", x => x.singleton);
                table.CheckConstraint("CK_cloud_storage_usage_singleton", "singleton=1");
                table.CheckConstraint("CK_cloud_storage_usage_bytes", "used_bytes IS NULL OR used_bytes>=0");
            });

        migrationBuilder.InsertData(
            schema: "dbo",
            table: TableName,
            columns: ["singleton", "used_bytes"],
            columnTypes: ["bit", "bigint"],
            values: new object?[] { true, null });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: TableName, schema: "dbo");
}
