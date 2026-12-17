// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PocketVault.Web.Infrastructure.SqlServer.Migrations;

namespace PocketVault.Web.IntegrationTests.Rehearsal;

/// <summary>
/// Constrói uma base no esquema de uma versão anterior aplicando as migrations EF só até um alvo (ensaio de migração em
/// produção, <c>docs/operations/plano-migrations-producao-2026-11-24.md</c>). Só usa API pública para poder ser ligado
/// também à ferramenta de ensaio fora do repositório. Nunca toca em bases que não sejam as indicadas pelo chamador.
/// </summary>
public static class BaselineBuilder
{
    /// <summary>Última migration anterior às três pendentes de 2026-11-17/24 (esquema «atualmente em produção»).</summary>
    public const string ProductionBaselineTarget = "20261116010000_AccountProfilePhoto";

    /// <summary>Alternativa mais antiga: produção ainda sem a fotografia de perfil (quatro migrations pendentes).</summary>
    public const string PrePhotoBaselineTarget = "20261116000100_CloudStorageUsage";

    public static async Task BuildAsync(string connectionString, string targetMigrationId, CancellationToken cancellationToken = default)
    {
        var options = new DbContextOptionsBuilder<WebSchemaMigrationsDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(WebSchemaMigrationsDbContext.HistoryTable, WebSchemaMigrationsDbContext.HistorySchema))
            .Options;
        await using var context = new WebSchemaMigrationsDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(targetMigrationId, cancellationToken).ConfigureAwait(false);
    }
}
