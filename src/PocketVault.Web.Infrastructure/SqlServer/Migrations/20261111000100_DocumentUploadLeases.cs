// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Tabela de leases dos uploads de documentos (ADR-0068 #6, ADR-0076): substitui o <c>sp_getapplock</c> de sessão. Uma
/// linha por upload (cofre + conteúdo), com dono, janela temporal no relógio do servidor e versão para CAS. Primeira
/// migration tipada do EF; os CHECKs são as únicas expressões SQL (limite do EF, ADR-0068 #2).
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class DocumentUploadLeases : Migration
{
    public const string Id = "20261111000100_DocumentUploadLeases";
    public const string TableName = "document_upload_leases";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: TableName,
            schema: "dbo",
            columns: table => new
            {
                vault_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                content_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                lease_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                owner_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                acquired_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                renewed_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                expires_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_document_upload_leases", x => new { x.vault_id, x.content_id });
                table.CheckConstraint("CK_document_upload_leases_window", "expires_utc>acquired_utc AND expires_utc>renewed_utc");
                table.CheckConstraint("CK_document_upload_leases_version", "version>=0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_document_upload_leases_expiry",
            schema: "dbo",
            table: TableName,
            column: "expires_utc");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: TableName, schema: "dbo");
}
