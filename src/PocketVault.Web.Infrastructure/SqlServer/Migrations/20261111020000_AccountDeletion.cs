// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Eliminação de conta (ADR-0080): tombstone em <c>accounts.deleted_utc</c> (a linha fica sem dados pessoais para manter a
/// FK da faturação) e fila de purga do conteúdo de documentos em disco, executada depois do commit.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AccountDeletion : Migration
{
    public const string Id = "20261111020000_AccountDeletion";
    public const string PurgeTableName = "document_content_purges";
    public const string TombstoneConstraint = "CK_accounts_deleted_tombstone";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(name: "deleted_utc", schema: "dbo", table: "accounts", type: "datetimeoffset", nullable: true);
        migrationBuilder.AddCheckConstraint(name: TombstoneConstraint, schema: "dbo", table: "accounts",
            sql: "deleted_utc IS NULL OR status=2");

        migrationBuilder.CreateTable(
            name: PurgeTableName,
            schema: "dbo",
            columns: table => new
            {
                vault_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                content_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                requested_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                attempts = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                last_attempt_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_document_content_purges", x => new { x.vault_id, x.content_id });
                table.CheckConstraint("CK_document_content_purges_attempts", "attempts>=0");
            });

        migrationBuilder.CreateIndex(name: "ix_document_content_purges_requested", schema: "dbo", table: PurgeTableName, column: "requested_utc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: PurgeTableName, schema: "dbo");
        migrationBuilder.DropCheckConstraint(name: TombstoneConstraint, schema: "dbo", table: "accounts");
        migrationBuilder.DropColumn(name: "deleted_utc", schema: "dbo", table: "accounts");
    }
}
