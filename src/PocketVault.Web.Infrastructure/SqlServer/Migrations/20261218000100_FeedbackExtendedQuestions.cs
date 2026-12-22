// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>Três respostas de escolha no questionário: facilidade por área, o que falta ou incomoda e há quanto tempo usa. Só colunas novas e anuláveis.</summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration("20261218000100_FeedbackExtendedQuestions")]
public sealed class FeedbackExtendedQuestions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("area_ease", "feedback_submissions", "varchar(64)", unicode: false, maxLength: 64, schema: "dbo", nullable: true);
        migrationBuilder.AddColumn<string>("pain_points", "feedback_submissions", "varchar(64)", unicode: false, maxLength: 64, schema: "dbo", nullable: true);
        migrationBuilder.AddColumn<string>("usage_duration", "feedback_submissions", "varchar(16)", unicode: false, maxLength: 16, schema: "dbo", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("area_ease", "feedback_submissions", "dbo");
        migrationBuilder.DropColumn("pain_points", "feedback_submissions", "dbo");
        migrationBuilder.DropColumn("usage_duration", "feedback_submissions", "dbo");
    }
}
