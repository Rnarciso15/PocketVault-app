// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SqliteVaultDbContextTests
{
    [Fact]
    public void Model_matches_the_existing_vault_schema_and_does_not_create_tables()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE entries (entry_id BLOB PRIMARY KEY NOT NULL CHECK (length(entry_id) = 16), revision INTEGER NOT NULL CHECK (revision > 0), envelope BLOB NOT NULL);";
            command.ExecuteNonQuery();
        }
        var originalSchema = ReadSchema(connection);
        var options = new DbContextOptionsBuilder<SqliteVaultDbContext>().UseSqlite(connection).Options;

        using var context = new SqliteVaultDbContext(options);
        var entities = context.Model.GetEntityTypes().ToDictionary(entity => entity.GetTableName()!);

        Assert.Equal(new[] { "documents", "entries", "migrations", "notes", "sync_cursor", "sync_outbox", "sync_tombstones", "vault_header", "vault_recovery_kit", "vault_security" },
            entities.Keys.Order(StringComparer.Ordinal));
        AssertColumns(entities["vault_header"], ("singleton", "INTEGER"), ("format_version", "INTEGER"), ("schema_version", "INTEGER"),
            ("vault_id", "BLOB"), ("kdf_algorithm", "INTEGER"), ("kdf_memory_kib", "INTEGER"), ("kdf_iterations", "INTEGER"),
            ("kdf_parallelism", "INTEGER"), ("salt", "BLOB"), ("vault_key_id", "BLOB"), ("wrapped_vault_key", "BLOB"));
        AssertColumns(entities["entries"], ("entry_id", "BLOB"), ("revision", "INTEGER"), ("envelope", "BLOB"));
        Assert.True(entities["entries"].FindProperty("rowid")!.IsShadowProperty());
        AssertColumns(entities["notes"], ("note_id", "BLOB"), ("revision", "INTEGER"), ("envelope", "BLOB"));
        AssertColumns(entities["documents"], ("document_id", "BLOB"), ("revision", "INTEGER"), ("envelope", "BLOB"));
        AssertColumns(entities["vault_security"], ("singleton", "INTEGER"), ("vault_id", "BLOB"), ("generation", "INTEGER"), ("metadata", "BLOB"));
        AssertColumns(entities["vault_recovery_kit"], ("singleton", "INTEGER"), ("vault_id", "BLOB"), ("recovery_id", "BLOB"), ("generation", "INTEGER"), ("descriptor", "BLOB"));
        AssertColumns(entities["migrations"], ("schema_version", "INTEGER"), ("applied_utc", "TEXT"));
        AssertColumns(entities["sync_cursor"], ("singleton", "INTEGER"), ("store_version", "INTEGER"));
        AssertColumns(entities["sync_tombstones"], ("record_type", "INTEGER"), ("record_id", "BLOB"), ("revision", "INTEGER"));
        AssertColumns(entities["sync_outbox"], ("operation_id", "BLOB"), ("record_type", "INTEGER"), ("operation_kind", "INTEGER"),
            ("record_id", "BLOB"), ("expected_revision", "INTEGER"), ("revision", "INTEGER"), ("envelope", "BLOB"),
            ("idempotency_key", "BLOB"), ("created_utc", "TEXT"), ("state", "INTEGER"));

        Assert.Equal(new[] { "Singleton" }, entities["vault_header"].FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(new[] { "Id" }, entities["entries"].FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(new[] { "RecordType", "RecordId" }, entities["sync_tombstones"].FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(new[] { "OperationId" }, entities["sync_outbox"].FindPrimaryKey()!.Properties.Select(property => property.Name));
        var uniqueOutboxKey = Assert.Single(entities["sync_outbox"].GetKeys(), key => !key.IsPrimaryKey());
        Assert.Equal(new[] { "IdempotencyKey" }, uniqueOutboxKey.Properties.Select(property => property.Name));

        foreach (var entity in entities.Values)
        {
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var nullableColumns = entity.GetProperties()
                .Where(property => property.IsNullable)
                .Select(property => property.GetColumnName(table)!)
                .Order(StringComparer.Ordinal);
            Assert.Equal(entity.GetTableName() == "sync_outbox"
                ? new[] { "envelope", "expected_revision" }
                : [], nullableColumns);
        }

        Assert.Equal(originalSchema, ReadSchema(connection));
    }

    private static void AssertColumns(IEntityType entity, params (string Name, string Type)[] expected)
    {
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var actual = entity.GetProperties()
            .Where(property => property.Name != "rowid")
            .Select(property => (Name: property.GetColumnName(table)!, Type: property.GetColumnType()!))
            .OrderBy(column => column.Name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected.OrderBy(column => column.Name, StringComparer.Ordinal), actual);
    }

    private static string[] ReadSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name || ':' || sql FROM sqlite_master WHERE type='table' ORDER BY name;";
        using var reader = command.ExecuteReader();
        var schema = new List<string>();
        while (reader.Read()) schema.Add(reader.GetString(0));
        return [.. schema];
    }
}
