// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Convites do beta público, limites de acesso, auditoria append-only e prazo da demonstração Pro Cloud (ADR-0078).
/// O trigger de imutabilidade é a única expressão SQL fora do modelo do EF (ADR-0068 #2).
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class BetaInvitesAndLimits : Migration
{
    public const string Id = "20261111000200_BetaInvitesAndLimits";
    public const string InvitesTable = "account_invites";
    public const string SettingsTable = "beta_access_settings";
    public const string AuditTable = "beta_access_audit";
    public const string DemoTermsTable = "pro_cloud_demo_terms";
    public const string AuditTrigger = "trg_beta_access_audit_immutable";

    public const int DefaultMaxActiveAccounts = 25;
    public const long DefaultMaxStorageBytes = 50_000_000_000;

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: InvitesTable,
            schema: "dbo",
            columns: table => new
            {
                invite_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                code_hash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                label = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                created_by_admin_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                created_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                expires_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                used_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                used_by_account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                revoked_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                revoked_by_admin_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_invites", x => x.invite_id);
                table.CheckConstraint("CK_account_invites_window", "expires_utc>created_utc");
                table.CheckConstraint("CK_account_invites_terminal", "used_utc IS NULL OR revoked_utc IS NULL");
                table.CheckConstraint("CK_account_invites_used_pair",
                    "(used_utc IS NULL AND used_by_account_id IS NULL) OR (used_utc IS NOT NULL AND used_by_account_id IS NOT NULL)");
                table.CheckConstraint("CK_account_invites_revoked_pair",
                    "(revoked_utc IS NULL AND revoked_by_admin_id IS NULL) OR (revoked_utc IS NOT NULL AND revoked_by_admin_id IS NOT NULL)");
                table.CheckConstraint("CK_account_invites_label", "label IS NULL OR LEN(label) BETWEEN 1 AND 64");
                table.CheckConstraint("CK_account_invites_hash", "DATALENGTH(code_hash)=32");
            });
        migrationBuilder.CreateIndex(name: "ux_account_invites_code_hash", schema: "dbo", table: InvitesTable, column: "code_hash", unique: true);
        migrationBuilder.CreateIndex(name: "ix_account_invites_created", schema: "dbo", table: InvitesTable, column: "created_utc");

        migrationBuilder.AddColumn<Guid>(name: "invite_id", schema: "dbo", table: "pending_account_registrations", type: "uniqueidentifier", nullable: true);
        migrationBuilder.AddForeignKey(name: "FK_pending_account_registrations_invite", schema: "dbo", table: "pending_account_registrations",
            column: "invite_id", principalSchema: "dbo", principalTable: InvitesTable, principalColumn: "invite_id");

        migrationBuilder.CreateTable(
            name: SettingsTable,
            schema: "dbo",
            columns: table => new
            {
                singleton = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                max_active_accounts = table.Column<int>(type: "int", nullable: false),
                max_storage_bytes = table.Column<long>(type: "bigint", nullable: false),
                emergency_stop = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                updated_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                updated_by_admin_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beta_access_settings", x => x.singleton);
                table.CheckConstraint("CK_beta_access_settings_singleton", "singleton=1");
                table.CheckConstraint("CK_beta_access_settings_accounts", "max_active_accounts BETWEEN 1 AND 1000000");
                table.CheckConstraint("CK_beta_access_settings_storage", "max_storage_bytes>0");
            });
        migrationBuilder.InsertData(schema: "dbo", table: SettingsTable,
            columns: ["singleton", "max_active_accounts", "max_storage_bytes", "emergency_stop", "updated_utc"],
            columnTypes: ["bit", "int", "bigint", "bit", "datetimeoffset"],
            values: new object[] { true, DefaultMaxActiveAccounts, DefaultMaxStorageBytes, false, new DateTimeOffset(2026, 11, 11, 0, 0, 0, TimeSpan.Zero) });

        migrationBuilder.CreateTable(
            name: AuditTable,
            schema: "dbo",
            columns: table => new
            {
                audit_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                administrator_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                action = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                invite_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                detail = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                correlation_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beta_access_audit", x => x.audit_id);
                table.CheckConstraint("CK_beta_access_audit_action", "action IN (N'invite-created',N'invite-revoked',N'invite-consumed',N'limits-updated',N'emergency-stop-set',N'emergency-stop-cleared',N'demo-renewed')");
            });
        migrationBuilder.CreateIndex(name: "ix_beta_access_audit_at", schema: "dbo", table: AuditTable, column: "at_utc");
        migrationBuilder.Sql($"EXEC(N'CREATE TRIGGER {AuditTrigger} ON dbo.{AuditTable} AFTER UPDATE, DELETE AS BEGIN RAISERROR(''Beta access audit is immutable'',16,1); ROLLBACK TRANSACTION; END');");

        migrationBuilder.CreateTable(
            name: DemoTermsTable,
            schema: "dbo",
            columns: table => new
            {
                account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                started_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                expires_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                renewals = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                updated_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                updated_by_admin_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_pro_cloud_demo_terms", x => x.account_id);
                table.ForeignKey("FK_pro_cloud_demo_terms_account", x => x.account_id, "accounts", "account_id", principalSchema: "dbo");
                table.CheckConstraint("CK_pro_cloud_demo_terms_window", "expires_utc>started_utc");
                table.CheckConstraint("CK_pro_cloud_demo_terms_renewals", "renewals>=0");
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: DemoTermsTable, schema: "dbo");
        migrationBuilder.DropTable(name: AuditTable, schema: "dbo");
        migrationBuilder.DropTable(name: SettingsTable, schema: "dbo");
        migrationBuilder.DropForeignKey(name: "FK_pending_account_registrations_invite", schema: "dbo", table: "pending_account_registrations");
        migrationBuilder.DropColumn(name: "invite_id", schema: "dbo", table: "pending_account_registrations");
        migrationBuilder.DropTable(name: InvitesTable, schema: "dbo");
    }
}
