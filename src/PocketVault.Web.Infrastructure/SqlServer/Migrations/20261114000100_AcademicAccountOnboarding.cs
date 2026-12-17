// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AcademicAccountOnboarding : Migration
{
    public const string Id = "20261114000100_AcademicAccountOnboarding";
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "academic_plan", schema: "dbo", table: "pending_account_registrations", type: "int", nullable: true);
        migrationBuilder.AddCheckConstraint(name: "CK_pending_academic_plan", schema: "dbo", table: "pending_account_registrations", sql: "academic_plan IS NULL OR (academic_plan IN (0,1,2,3) AND invite_id IS NULL)");
        migrationBuilder.CreateTable(name: "academic_account_onboarding", schema: "dbo", columns: table => new
        {
            account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
            plan = table.Column<int>(type: "int", nullable: false),
            mfa_confirmed = table.Column<bool>(type: "bit", nullable: false),
            email_confirmed = table.Column<bool>(type: "bit", nullable: false),
            checkout_attempt_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
            provider_session_id = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
            payment_confirmed = table.Column<bool>(type: "bit", nullable: false),
            activated_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            revision = table.Column<long>(type: "bigint", nullable: false),
            checkout_generation = table.Column<long>(type: "bigint", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_academic_account_onboarding", x => x.account_id);
            table.ForeignKey("FK_academic_onboarding_account", x => x.account_id, principalSchema: "dbo", principalTable: "accounts", principalColumn: "account_id");
            table.CheckConstraint("CK_academic_onboarding_plan", "[plan] IN (0,1,2,3)");
            table.CheckConstraint("CK_academic_onboarding_revision", "revision>=0 AND checkout_generation>=0");
            table.CheckConstraint("CK_academic_onboarding_checkout", "(checkout_attempt_id IS NULL AND provider_session_id IS NULL) OR (checkout_attempt_id IS NOT NULL AND checkout_attempt_id<>'00000000-0000-0000-0000-000000000000' AND provider_session_id IS NOT NULL AND LEFT(provider_session_id,8) COLLATE Latin1_General_100_BIN2=N'cs_test_' AND LEN(provider_session_id)>8)");
            table.CheckConstraint("CK_academic_onboarding_payment", "([plan]<>0 OR (checkout_attempt_id IS NULL AND payment_confirmed=0)) AND (payment_confirmed=0 OR checkout_attempt_id IS NOT NULL)");
            table.CheckConstraint("CK_academic_onboarding_activation", "activated_utc IS NULL OR (mfa_confirmed=1 AND email_confirmed=1 AND ([plan]=0 OR payment_confirmed=1))");
        });
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "academic_account_onboarding", schema: "dbo");
        migrationBuilder.DropCheckConstraint(name: "CK_pending_academic_plan", schema: "dbo", table: "pending_account_registrations");
        migrationBuilder.DropColumn(name: "academic_plan", schema: "dbo", table: "pending_account_registrations");
    }
}
