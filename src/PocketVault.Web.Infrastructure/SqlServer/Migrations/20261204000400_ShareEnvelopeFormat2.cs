// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Formato 2 da envolvente de partilha (ADR-0100, §12.6): a expiração e as versões de chave passam a ser assinadas. Aditiva:
/// só o formato aceite pela restrição de forma muda (1 e 2; o serviço só aceita 2, por isso não há degradação). Sem alterações a dados.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class ShareEnvelopeFormat2 : Migration
{
    public const string Id = "20261204000400_ShareEnvelopeFormat2";
    private const string Rest = "item_type IN (1,2) AND item_version>=1 AND format{0} AND owner_key_version>=1 AND recipient_key_version>=1 AND DATALENGTH(enc)=65 AND DATALENGTH(wrapped_item_key)=48 AND DATALENGTH(nonce)=12 AND DATALENGTH(signature)=64 AND DATALENGTH(payload)>=16 AND DATALENGTH(payload)<=1048576";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_account_shares_shape", schema: "dbo", table: "account_shares");
        migrationBuilder.AddCheckConstraint(name: "CK_account_shares_shape", schema: "dbo", table: "account_shares", sql: string.Format(Rest, " IN (1,2)"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_account_shares_shape", schema: "dbo", table: "account_shares");
        migrationBuilder.AddCheckConstraint(name: "CK_account_shares_shape", schema: "dbo", table: "account_shares", sql: string.Format(Rest, "=1"));
    }
}
