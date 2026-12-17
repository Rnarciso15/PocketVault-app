// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Bloqueio de remetentes na partilha direta (ADR-0100): quem recebe pode impedir que uma conta lhe envie novas partilhas.
/// Aditiva: uma tabela nova, sem tocar nas existentes. O servidor não revela ao remetente que foi bloqueado.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class ShareSenderBlocks : Migration
{
    public const string Id = "20261204000500_ShareSenderBlocks";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_share_blocks",
            schema: "dbo",
            columns: table => new
            {
                blocker_account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                blocked_account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                created_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_share_blocks", x => new { x.blocker_account_id, x.blocked_account_id });
                table.CheckConstraint("CK_account_share_blocks_parties", "blocker_account_id<>blocked_account_id");
                table.ForeignKey("FK_account_share_blocks_blocker", x => x.blocker_account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_account_share_blocks_blocked", x => x.blocked_account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex(name: "ix_account_share_blocks_blocked", schema: "dbo", table: "account_share_blocks", column: "blocked_account_id");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "account_share_blocks", schema: "dbo");
}
