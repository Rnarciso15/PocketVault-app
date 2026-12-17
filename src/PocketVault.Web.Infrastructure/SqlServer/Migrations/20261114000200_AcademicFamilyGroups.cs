// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AcademicFamilyGroups : Migration
{
    public const string Id = "20261114000200_AcademicFamilyGroups";
    protected override void Up(MigrationBuilder migration)
    {
        migration.CreateTable("family_groups", schema: "dbo", columns: t => new
        {
            group_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            holder_account_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            seats = t.Column<int>("int", nullable: false),
            pool_quota_bytes = t.Column<long>("bigint", nullable: false),
            dissolved = t.Column<bool>("bit", nullable: false),
            dissolved_reason = t.Column<int>("int", nullable: true),
            revision = t.Column<long>("bigint", nullable: false)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_family_groups", x => x.group_id);
            t.ForeignKey("FK_family_groups_holder", x => x.holder_account_id, "accounts", "account_id", principalSchema: "dbo");
            t.CheckConstraint("CK_family_groups_limits", "seats>0 AND pool_quota_bytes>0 AND revision>=0");
            t.CheckConstraint("CK_family_groups_dissolution_reason", "(dissolved=0 AND dissolved_reason IS NULL) OR (dissolved=1 AND dissolved_reason IN (1,2,3))");
        });
        migration.CreateIndex("ux_family_groups_active_holder", "family_groups", "holder_account_id", schema: "dbo", unique: true, filter: "dissolved=0");
        migration.CreateTable("family_memberships", schema: "dbo", columns: t => new
        {
            membership_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            group_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            account_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            role = t.Column<int>("int", nullable: false),
            is_active = t.Column<bool>("bit", nullable: false),
            ended_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: true),
            ended_reason = t.Column<int>("int", nullable: true)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_family_memberships", x => x.membership_id);
            t.ForeignKey("FK_family_memberships_group", x => x.group_id, "family_groups", "group_id", principalSchema: "dbo");
            t.ForeignKey("FK_family_memberships_account", x => x.account_id, "accounts", "account_id", principalSchema: "dbo");
            t.CheckConstraint("CK_family_memberships_role", "role IN (1,2)");
            t.CheckConstraint("CK_family_memberships_end", "(is_active=1 AND ended_utc IS NULL AND ended_reason IS NULL) OR (is_active=0 AND ended_utc IS NOT NULL AND ended_reason IN (1,2,3,4))");
        });
        migration.CreateIndex("ux_family_memberships_active_account", "family_memberships", "account_id", schema: "dbo", unique: true, filter: "is_active=1");
        migration.CreateIndex("ux_family_memberships_active_holder", "family_memberships", "group_id", schema: "dbo", unique: true, filter: "is_active=1 AND role=2");
        migration.CreateTable("family_invites", schema: "dbo", columns: t => new
        {
            invite_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            group_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            code_hash = t.Column<byte[]>("varbinary(32)", maxLength: 32, nullable: false),
            created_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: false),
            expires_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: false),
            accepted_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: true),
            revoked_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: true)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_family_invites", x => x.invite_id);
            t.ForeignKey("FK_family_invites_group", x => x.group_id, "family_groups", "group_id", principalSchema: "dbo");
            t.CheckConstraint("CK_family_invites_hash", "DATALENGTH(code_hash)=32");
            t.CheckConstraint("CK_family_invites_window", "expires_utc>created_utc AND expires_utc<=DATEADD(day,14,created_utc)");
            t.CheckConstraint("CK_family_invites_terminal", "(accepted_utc IS NULL OR revoked_utc IS NULL) AND (accepted_utc IS NULL OR (accepted_utc>=created_utc AND accepted_utc<expires_utc)) AND (revoked_utc IS NULL OR revoked_utc>=created_utc)");
        });
        migration.CreateIndex("ux_family_invites_hash", "family_invites", "code_hash", schema: "dbo", unique: true);
        migration.CreateTable("family_quota_locks", schema: "dbo", columns: t => new
        {
            group_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            touched_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: true)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_family_quota_locks", x => x.group_id);
            t.ForeignKey("FK_family_quota_locks_group", x => x.group_id, "family_groups", "group_id", principalSchema: "dbo");
        });
        migration.CreateTable("family_member_caps", schema: "dbo", columns: t => new
        {
            group_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            account_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            cap_bytes = t.Column<long>("bigint", nullable: false)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_family_member_caps", x => new { x.group_id, x.account_id });
            t.ForeignKey("FK_family_member_caps_group", x => x.group_id, "family_groups", "group_id", principalSchema: "dbo");
            t.ForeignKey("FK_family_member_caps_account", x => x.account_id, "accounts", "account_id", principalSchema: "dbo");
            t.CheckConstraint("CK_family_member_caps_positive", "cap_bytes>0");
        });
        migration.CreateTable("family_audit", schema: "dbo", columns: t => new
        {
            audit_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            group_id = t.Column<Guid>("uniqueidentifier", nullable: false),
            action = t.Column<string>("nvarchar(32)", maxLength: 32, nullable: false),
            actor_account_id = t.Column<Guid>("uniqueidentifier", nullable: true),
            created_utc = t.Column<DateTimeOffset>("datetimeoffset", nullable: false)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_family_audit", x => x.audit_id);
            t.ForeignKey("FK_family_audit_group", x => x.group_id, "family_groups", "group_id", principalSchema: "dbo");
            t.CheckConstraint("CK_family_audit_action", "action IN (N'group-created',N'group-dissolved',N'invite-created',N'invite-revoked',N'invite-accepted',N'member-removed',N'member-left',N'member-account-deleted',N'cap-set',N'avatar-shared',N'avatar-removed',N'right-ended-by-operator')");
        });
        // A imutabilidade da auditoria é uma invariante SQL, como nas auditorias existentes.
        migration.Sql("CREATE TRIGGER dbo.trg_family_audit_immutable ON dbo.family_audit AFTER UPDATE, DELETE AS BEGIN SET NOCOUNT ON; RAISERROR ('Immutable audit.',16,1); ROLLBACK TRANSACTION; END;");
    }
    protected override void Down(MigrationBuilder migration)
    {
        foreach (var table in new[] { "family_audit", "family_member_caps", "family_quota_locks", "family_invites", "family_memberships", "family_groups" })
            migration.DropTable(table, "dbo");
    }
}
