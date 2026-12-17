// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Aceitação explícita pelo destinatário (ADR-0100, adenda de 2026-12-04). Aditiva: uma coluna anulável em <c>account_shares</c>.
/// Uma partilha ativa sem <c>accepted_utc</c> está <i>pendente</i>; com ele, <i>aceite</i>. A aceitação é só o consentimento do
/// destinatário depois de verificar o remetente: o servidor continua sem ver o conteúdo.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AccountShareAcceptance : Migration
{
    public const string Id = "20261204000200_AccountShareAcceptance";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(name: "accepted_utc", schema: "dbo", table: "account_shares", type: "datetimeoffset", nullable: true);
        migrationBuilder.AddCheckConstraint(name: "CK_account_shares_accepted", schema: "dbo", table: "account_shares", sql: "accepted_utc IS NULL OR accepted_utc>=created_utc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_account_shares_accepted", schema: "dbo", table: "account_shares");
        migrationBuilder.DropColumn(name: "accepted_utc", schema: "dbo", table: "account_shares");
    }
}
