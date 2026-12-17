// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Formulário de feedback simples e convite único (ADR-0098). <b>Escrita à mão e nunca executada contra uma base persistente ou
/// de produção por este trabalho</b>; só a fixture LocalDB descartável a aplica.
/// <list type="bullet">
/// <item><c>feedback_submissions</c> ganha sete colunas anuláveis ou com valor por omissão (as linhas anteriores continuam
/// válidas): <c>answer_insecure</c> (o que o fez sentir inseguro), <c>answer_twofactor</c> e <c>answer_language</c> (yes/partly/no),
/// <c>answer_twofactor_why</c> e <c>answer_language_why</c> (até 500 caracteres), <c>submission_key_hash</c> (SHA-256 do token de
/// envio; índice único filtrado = idempotência) e <c>forward_state</c> (none/pending/queued: estado do encaminhamento por email).
/// A sugestão livre continua em <c>comment</c> (até 4000). Ajustada em 2026-11-25 (formulário passo a passo, ADR-0098 adenda): como a
/// migration nunca correu em produção, as colunas <c>answer_liked/improve/trust</c> da primeira versão foram substituídas aqui.</item>
/// <item><c>feedback_invitations</c>: no máximo uma linha por conta (a chave é a conta, logo o convite é único por construção).
/// Guarda só o hash do token de recusa, o estado e as datas; nunca o email. Sem chave estrangeira: contas eliminadas são
/// tombstones e a linha é apagada pela retenção (365 dias) do próprio serviço de convites.</item>
/// </list>
/// Sem DDL em tempo de execução; o papel de runtime só ganha SELECT/INSERT/DELETE e UPDATE por colunas.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class FeedbackEvaluationAndInvitations : Migration
{
    public const string Id = "20261124000200_FeedbackEvaluationAndInvitations";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "answer_insecure", schema: "dbo", table: "feedback_submissions", type: "nvarchar(500)", maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<string>(name: "answer_twofactor", schema: "dbo", table: "feedback_submissions", type: "varchar(8)", maxLength: 8, nullable: true);
        migrationBuilder.AddColumn<string>(name: "answer_twofactor_why", schema: "dbo", table: "feedback_submissions", type: "nvarchar(500)", maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<string>(name: "answer_language", schema: "dbo", table: "feedback_submissions", type: "varchar(8)", maxLength: 8, nullable: true);
        migrationBuilder.AddColumn<string>(name: "answer_language_why", schema: "dbo", table: "feedback_submissions", type: "nvarchar(500)", maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<byte[]>(name: "submission_key_hash", schema: "dbo", table: "feedback_submissions", type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true);
        migrationBuilder.AddColumn<string>(name: "forward_state", schema: "dbo", table: "feedback_submissions", type: "varchar(8)", maxLength: 8, nullable: false, defaultValue: "none");
        migrationBuilder.AddCheckConstraint(name: "CK_feedback_submissions_twofactor", table: "feedback_submissions", sql: "answer_twofactor IS NULL OR answer_twofactor IN ('yes','partly','no')", schema: "dbo");
        migrationBuilder.AddCheckConstraint(name: "CK_feedback_submissions_language", table: "feedback_submissions", sql: "answer_language IS NULL OR answer_language IN ('yes','partly','no')", schema: "dbo");
        migrationBuilder.AddCheckConstraint(name: "CK_feedback_submissions_forward", table: "feedback_submissions", sql: "forward_state IN ('none','pending','queued')", schema: "dbo");
        migrationBuilder.CreateIndex(name: "UX_feedback_submissions_key", schema: "dbo", table: "feedback_submissions", column: "submission_key_hash",
            unique: true, filter: "[submission_key_hash] IS NOT NULL");

        migrationBuilder.CreateTable(
            name: "feedback_invitations",
            schema: "dbo",
            columns: table => new
            {
                account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                token_hash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                state = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: false),
                created_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                declined_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_feedback_invitations", x => x.account_id);
                table.CheckConstraint("CK_feedback_invitations_state", "state IN ('queued','declined')");
            });
        migrationBuilder.CreateIndex(name: "UX_feedback_invitations_token", schema: "dbo", table: "feedback_invitations", column: "token_hash", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "feedback_invitations", schema: "dbo");
        migrationBuilder.DropIndex(name: "UX_feedback_submissions_key", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropCheckConstraint(name: "CK_feedback_submissions_forward", table: "feedback_submissions", schema: "dbo");
        migrationBuilder.DropCheckConstraint(name: "CK_feedback_submissions_language", table: "feedback_submissions", schema: "dbo");
        migrationBuilder.DropCheckConstraint(name: "CK_feedback_submissions_twofactor", table: "feedback_submissions", schema: "dbo");
        migrationBuilder.DropColumn(name: "forward_state", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropColumn(name: "submission_key_hash", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropColumn(name: "answer_language_why", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropColumn(name: "answer_language", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropColumn(name: "answer_twofactor_why", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropColumn(name: "answer_twofactor", schema: "dbo", table: "feedback_submissions");
        migrationBuilder.DropColumn(name: "answer_insecure", schema: "dbo", table: "feedback_submissions");
    }
}
