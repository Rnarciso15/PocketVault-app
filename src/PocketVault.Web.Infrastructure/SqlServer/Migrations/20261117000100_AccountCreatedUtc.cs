// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Data de criação da conta (ADR-0091 adenda 2026-11-17 (iii), achado I-2): permite que o teto de contas conte só contas com
/// email verificado e que o limpador apague, ao fim de 7 dias, as que nunca o verificaram. As linhas existentes recebem o
/// instante da migração (o prazo de 7 dias começa então); o runtime só precisa de INSERT na tabela, sem novo privilégio.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class AccountCreatedUtc : Migration
{
    public const string Id = "20261117000100_AccountCreatedUtc";
    public const string DefaultConstraint = "DF_accounts_created_utc";

    // SQL explícito só para dar nome à restrição por omissão (o contrato de schema verifica-o); numa tabela existente o SQL Server
    // preenche as linhas anteriores com o valor por omissão.
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            $"ALTER TABLE dbo.accounts ADD created_utc datetimeoffset NOT NULL CONSTRAINT {DefaultConstraint} DEFAULT SYSDATETIMEOFFSET();");

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($"ALTER TABLE dbo.accounts DROP CONSTRAINT {DefaultConstraint};");
        migrationBuilder.DropColumn(name: "created_utc", schema: "dbo", table: "accounts");
    }
}
