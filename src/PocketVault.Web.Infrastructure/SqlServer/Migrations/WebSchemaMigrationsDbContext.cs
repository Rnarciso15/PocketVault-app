// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Contexto único das migrations EF do schema Web SQL Server (ADR-0076). Não mapeia entidades: transporta o histórico
/// (<c>dbo.__EFMigrationsHistory</c>) e as migrations escritas à mão (sem snapshot gerado). Só o comando explícito
/// <c>--migrate-schema</c> e a verificação de prontidão o usam; o arranque normal nunca migra.
/// </summary>
public sealed class WebSchemaMigrationsDbContext(DbContextOptions<WebSchemaMigrationsDbContext> options) : DbContext(options)
{
    public const string HistorySchema = "dbo";
    public const string HistoryTable = "__EFMigrationsHistory";

    internal static DbContextOptions<WebSchemaMigrationsDbContext> CreateOptions(string connectionString) =>
        Configure(new DbContextOptionsBuilder<WebSchemaMigrationsDbContext>().UseSqlServer(connectionString, Sql)).Options;

    internal static DbContextOptions<WebSchemaMigrationsDbContext> CreateOptions(SqlConnection connection) =>
        Configure(new DbContextOptionsBuilder<WebSchemaMigrationsDbContext>().UseSqlServer(connection, Sql)).Options;

    private static void Sql(Microsoft.EntityFrameworkCore.Infrastructure.SqlServerDbContextOptionsBuilder sql) =>
        sql.MigrationsHistoryTable(HistoryTable, HistorySchema);

    // Sem SensitiveDataLogging nem LogTo: o DDL não leva dados, mas as falhas continuam sanitizadas pelos chamadores.
    private static DbContextOptionsBuilder<WebSchemaMigrationsDbContext> Configure(DbContextOptionsBuilder<WebSchemaMigrationsDbContext> builder) => builder;
}
