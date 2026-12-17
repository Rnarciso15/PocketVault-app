// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Partilha direta entre contas individuais (ADR-0100). Aditiva: duas tabelas novas, sem tocar nas existentes. O servidor
/// guarda só chaves públicas e envolventes cifradas (bytes opacos); nunca conteúdo em claro nem chaves de elemento.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AccountSharing : Migration
{
    public const string Id = "20261204000100_AccountSharing";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_sharing_identities",
            schema: "dbo",
            columns: table => new
            {
                account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                signing_public = table.Column<byte[]>(type: "varbinary(65)", maxLength: 65, nullable: false),
                encapsulation_public = table.Column<byte[]>(type: "varbinary(65)", maxLength: 65, nullable: false),
                key_version = table.Column<int>(type: "int", nullable: false),
                self_signature = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                created_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_sharing_identities", x => x.account_id);
                table.CheckConstraint("CK_account_sharing_identities_keys", "DATALENGTH(signing_public)=65 AND DATALENGTH(encapsulation_public)=65 AND DATALENGTH(self_signature)=64 AND key_version>=1");
                table.ForeignKey("FK_account_sharing_identities_accounts", x => x.account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateTable(
            name: "account_shares",
            schema: "dbo",
            columns: table => new
            {
                share_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                owner_account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                recipient_account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                item_type = table.Column<byte>(type: "tinyint", nullable: false),
                item_version = table.Column<int>(type: "int", nullable: false),
                format = table.Column<byte>(type: "tinyint", nullable: false),
                owner_key_version = table.Column<int>(type: "int", nullable: false),
                recipient_key_version = table.Column<int>(type: "int", nullable: false),
                enc = table.Column<byte[]>(type: "varbinary(65)", maxLength: 65, nullable: false),
                wrapped_item_key = table.Column<byte[]>(type: "varbinary(48)", maxLength: 48, nullable: false),
                nonce = table.Column<byte[]>(type: "varbinary(12)", maxLength: 12, nullable: false),
                payload = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                signature = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                created_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                expires_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                state = table.Column<byte>(type: "tinyint", nullable: false),
                revoked_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_shares", x => x.share_id);
                table.CheckConstraint("CK_account_shares_parties", "owner_account_id<>recipient_account_id");
                table.CheckConstraint("CK_account_shares_state", "state IN (1,2) AND ((state=1 AND revoked_utc IS NULL) OR (state=2 AND revoked_utc IS NOT NULL))");
                table.CheckConstraint("CK_account_shares_shape", "item_type IN (1,2) AND item_version>=1 AND format=1 AND owner_key_version>=1 AND recipient_key_version>=1 AND DATALENGTH(enc)=65 AND DATALENGTH(wrapped_item_key)=48 AND DATALENGTH(nonce)=12 AND DATALENGTH(signature)=64 AND DATALENGTH(payload)>=16 AND DATALENGTH(payload)<=1048576");
                table.ForeignKey("FK_account_shares_owner", x => x.owner_account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_account_shares_recipient", x => x.recipient_account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex(name: "ix_account_shares_owner", schema: "dbo", table: "account_shares", columns: ["owner_account_id", "state"]);
        migrationBuilder.CreateIndex(name: "ix_account_shares_recipient", schema: "dbo", table: "account_shares", columns: ["recipient_account_id", "state"]);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "account_shares", schema: "dbo");
        migrationBuilder.DropTable(name: "account_sharing_identities", schema: "dbo");
    }
}
