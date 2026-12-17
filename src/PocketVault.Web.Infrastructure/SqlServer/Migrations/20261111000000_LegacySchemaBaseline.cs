// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Baseline (ADR-0076): reproduz numa base vazia exatamente o schema do migrator histórico, pelos mesmos 20 passos e
/// pela mesma ordem, e regista cada ID em <c>web_schema_migrations</c> (as ferramentas de backup/restauro e o preflight
/// continuam a lê-lo). Exceção justificada à regra «sem SQL manual» (ADR-0068 #2): o EF não modela os triggers de
/// imutabilidade, CHECKs compostos, índices filtrados nem os testes de compatibilidade com THROW; o DDL é o já testado.
/// Numa base existente o baseline nunca corre: o comando explícito reconhece-a e semeia o histórico EF.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration(Id)]
public sealed class LegacySchemaBaseline : Migration
{
    public const string Id = "20261111000000_LegacySchemaBaseline";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var step in LegacySchemaSteps.All)
        {
            migrationBuilder.Sql(step.Script);
            // IDs são constantes do código (sem input externo).
            migrationBuilder.Sql($"INSERT INTO web_schema_migrations(migration_id, applied_utc) VALUES(N'{step.Id}', SYSDATETIMEOFFSET());");
        }
    }

    /// <summary>Não há reversão por DDL: a reversão operacional é o restauro do backup prévio (ADR-0076, rollout).</summary>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The SQL Server schema baseline cannot be reverted; restore the pre-migration backup.");
}
