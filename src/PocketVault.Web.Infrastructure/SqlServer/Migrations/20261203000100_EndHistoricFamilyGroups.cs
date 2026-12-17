// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Fim da gestão familiar (2026-12-02). Encerra, de forma aditiva e idempotente, as associações familiares históricas:
/// revoga os convites abertos, termina as pertenças ativas e dissolve os grupos ativos, deixando uma linha de auditoria
/// imutável por grupo. Não apaga linhas, não toca em contas, cofres, elementos nem quotas, e nunca transfere a propriedade
/// de dados entre utilizadores: cada conta mantém o seu cofre e passa a ter apenas as quotas técnicas individuais.
/// </summary>
/// <remarks>As tabelas <c>family_*</c> ficam como arquivo histórico; só uma migração futura própria as poderá remover.</remarks>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class EndHistoricFamilyGroups : Migration
{
    public const string Id = "20261203000100_EndHistoricFamilyGroups";

    protected override void Up(MigrationBuilder migration)
    {
        migration.Sql("""
            DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
            DECLARE @ended TABLE(group_id uniqueidentifier PRIMARY KEY);

            INSERT @ended(group_id) SELECT group_id FROM dbo.family_groups WHERE dissolved = 0;

            UPDATE i SET revoked_utc = CASE WHEN @now < i.created_utc THEN i.created_utc ELSE @now END
            FROM dbo.family_invites i JOIN @ended e ON e.group_id = i.group_id
            WHERE i.accepted_utc IS NULL AND i.revoked_utc IS NULL;

            UPDATE m SET is_active = 0, ended_utc = @now, ended_reason = 4
            FROM dbo.family_memberships m JOIN @ended e ON e.group_id = m.group_id
            WHERE m.is_active = 1;

            UPDATE g SET dissolved = 1, dissolved_reason = 3, revision = g.revision + 1
            FROM dbo.family_groups g JOIN @ended e ON e.group_id = g.group_id
            WHERE g.dissolved = 0;

            INSERT dbo.family_audit(audit_id, group_id, action, actor_account_id, created_utc)
            SELECT NEWID(), group_id, N'group-dissolved', NULL, @now FROM @ended;
            """);
    }

    protected override void Down(MigrationBuilder migration)
    {
        // Transição de estado deliberadamente irreversível: reativar um grupo exigiria decidir de novo propriedade e quotas.
    }
}
