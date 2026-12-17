// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace PocketVault.Infrastructure.Persistence;

internal static class SqliteVaultSchemaCreator
{
    public static async Task CreateTablesAsync(DbContext context, SqliteConnection connection,
        SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        var model = context.GetService<IDesignTimeModel>().Model;
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(source: null, model.GetRelationalModel());
        foreach (var table in operations.OfType<CreateTableOperation>())
        {
            foreach (var column in table.Columns)
            {
                if (IsLegacyNullableIntegerPrimaryKey(table.Name, column.Name)) column.IsNullable = true;
            }
        }

        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, model);
        foreach (var migrationCommand in commands)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = migrationCommand.CommandText;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static bool IsLegacyNullableIntegerPrimaryKey(string table, string column)
        => (table, column) is
            ("vault_header", "singleton") or
            ("vault_security", "singleton") or
            ("vault_recovery_kit", "singleton") or
            ("migrations", "schema_version") or
            ("sync_cursor", "singleton");
}
