// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Blob das chaves privadas de partilha, já cifrado no cliente (ADR-0100, adenda de 2026-12-04). Aditiva: uma coluna anulável em
/// <c>account_sharing_identities</c>. Contém exclusivamente <c>nonce(12) || AES-256-GCM(privada de assinatura 32 || privada de
/// encapsulamento 32) || etiqueta(16)</c> = 92 bytes, protegido com uma chave derivada do cofre que o servidor nunca tem. Serve a
/// recuperação em novo dispositivo ou após reinstalação; só a própria conta o lê.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class SharingIdentityWrappedPrivate : Migration
{
    public const string Id = "20261204000300_SharingIdentityWrappedPrivate";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte[]>(name: "wrapped_private", schema: "dbo", table: "account_sharing_identities", type: "varbinary(92)", maxLength: 92, nullable: true);
        migrationBuilder.AddCheckConstraint(name: "CK_account_sharing_identities_wrapped", schema: "dbo", table: "account_sharing_identities", sql: "wrapped_private IS NULL OR DATALENGTH(wrapped_private)=92");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_account_sharing_identities_wrapped", schema: "dbo", table: "account_sharing_identities");
        migrationBuilder.DropColumn(name: "wrapped_private", schema: "dbo", table: "account_sharing_identities");
    }
}
