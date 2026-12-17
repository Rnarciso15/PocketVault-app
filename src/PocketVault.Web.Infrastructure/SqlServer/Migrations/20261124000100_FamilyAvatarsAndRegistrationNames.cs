// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Avatar de família e nome no registo (ADR-0086, adenda de 2026-11-24). <b>Escrita à mão e nunca executada contra uma base
/// persistente ou de produção por este trabalho</b>; só a fixture LocalDB descartável a aplica.
/// <list type="bullet">
/// <item><c>family_member_avatars</c>: uma linha por pertença Ativa de um membro (a chave é a pertença), imagem JPEG
/// re-codificada no servidor até 128x128 e 16 384 bytes, SHA-256 e um identificador aleatório por envio (a «versão» opaca
/// do URL). Em claro para o servidor, fora do cofre cifrado e separada da fotografia privada. A quota própria é estrutural:
/// uma linha por pertença, 16 KiB cada, só membros (no máximo lugares - 1 por grupo).</item>
/// <item><c>pending_account_registrations.display_name</c>: «Nome Apelido» validado, para a conta nascer já com nome
/// quando o registo for confirmado. Anulável: as linhas pendentes anteriores continuam válidas (e expiram em 10 minutos).</item>
/// </list>
/// Sem DDL em tempo de execução: o papel de runtime só ganha SELECT/INSERT/DELETE e UPDATE por colunas na tabela nova.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class FamilyAvatarsAndRegistrationNames : Migration
{
    public const string Id = "20261124000100_FamilyAvatarsAndRegistrationNames";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "display_name", schema: "dbo", table: "pending_account_registrations",
            type: "nvarchar(128)", maxLength: 128, nullable: true);
        migrationBuilder.CreateTable(
            name: "family_member_avatars",
            schema: "dbo",
            columns: table => new
            {
                membership_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                avatar_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                // varbinary(16384) não existe no SQL Server (o máximo explícito é 8000): a restrição abaixo é o limite real.
                image = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                image_sha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                updated_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_family_member_avatars", x => x.membership_id);
                table.ForeignKey("FK_family_member_avatars_membership", x => x.membership_id, "family_memberships", "membership_id",
                    principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_family_member_avatars_size", "DATALENGTH(image)>=1 AND DATALENGTH(image)<=16384");
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "family_member_avatars", schema: "dbo");
        migrationBuilder.DropColumn(name: "display_name", schema: "dbo", table: "pending_account_registrations");
    }
}
