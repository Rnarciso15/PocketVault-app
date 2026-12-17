// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration("20261212000100_FeedbackQuestionnaireOptions")]
public sealed class FeedbackQuestionnaireOptions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DECLARE @constraint sysname;
            SELECT @constraint = checks.name
            FROM sys.check_constraints AS checks
            INNER JOIN sys.columns AS columns
                ON columns.object_id = checks.parent_object_id AND columns.column_id = checks.parent_column_id
            WHERE checks.parent_object_id = OBJECT_ID(N'dbo.feedback_submissions')
                AND columns.name = N'comment' AND checks.definition LIKE N'%len%';
            IF @constraint IS NULL THROW 51000, 'Missing feedback comment constraint.', 1;
            DECLARE @statement nvarchar(300) = N'ALTER TABLE dbo.feedback_submissions DROP CONSTRAINT ' + QUOTENAME(@constraint);
            EXEC sys.sp_executesql @statement;
            """);
        migrationBuilder.AddCheckConstraint("CK_feedback_submissions_comment", "feedback_submissions",
            "LEN(comment) BETWEEN 1 AND 4000 OR (kind = 'feedback' AND LEN(comment) = 0)", "dbo");

        migrationBuilder.AddColumn<string>("usage_context", "feedback_submissions", "varchar(24)", unicode: false, maxLength: 24, schema: "dbo", nullable: true);
        migrationBuilder.AddColumn<string>("guidance_needed", "feedback_submissions", "varchar(24)", unicode: false, maxLength: 24, schema: "dbo", nullable: true);
        migrationBuilder.AddColumn<string>("improvement_priority", "feedback_submissions", "varchar(24)", unicode: false, maxLength: 24, schema: "dbo", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_feedback_submissions_comment", "feedback_submissions", "dbo");
        migrationBuilder.Sql("ALTER TABLE dbo.feedback_submissions ADD CHECK (LEN(comment) BETWEEN 1 AND 4000);");
        migrationBuilder.DropColumn("usage_context", "feedback_submissions", "dbo");
        migrationBuilder.DropColumn("guidance_needed", "feedback_submissions", "dbo");
        migrationBuilder.DropColumn("improvement_priority", "feedback_submissions", "dbo");
    }
}
