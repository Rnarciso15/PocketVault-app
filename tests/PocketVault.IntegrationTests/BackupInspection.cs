// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace PocketVault.IntegrationTests;

/// <summary>TEMPORARIO: leitura so-leitura de um .pvbak indicado por variavel de ambiente.</summary>
public sealed class BackupInspection(ITestOutputHelper output)
{
    [Fact]
    public async Task Inspect()
    {
        var path = Environment.GetEnvironmentVariable("PV_INSPECT");
        if (string.IsNullOrWhiteSpace(path)) return;   // ferramenta de diagnostico: inerte sem alvo
        Assert.True(File.Exists(path), $"Nao existe: {path}");

        var connectionString = new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();

        output.WriteLine($"ficheiro   : {new FileInfo(path!).Length} bytes");
        output.WriteLine($"integridade: {await Scalar(connection, "PRAGMA integrity_check;")}");
        output.WriteLine($"page_size  : {await Scalar(connection, "PRAGMA page_size;")}");
        output.WriteLine($"journal    : {await Scalar(connection, "PRAGMA journal_mode;")}");

        var tables = new List<string>();
        var list = connection.CreateCommand();
        list.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;";
        await using (var reader = await list.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        output.WriteLine($"tabelas    : {string.Join(", ", tables)}");

        foreach (var table in tables.Where(t => !t.StartsWith("sqlite_", StringComparison.Ordinal)))
            output.WriteLine($"  {table,-16} {await Scalar(connection, $"SELECT COUNT(*) FROM \"{table}\";")} linha(s)");

        if (tables.Contains("vault_header"))
        {
            output.WriteLine($"formato    : {await Scalar(connection, "SELECT format_version FROM vault_header;")}");
            output.WriteLine($"esquema    : {await Scalar(connection, "SELECT schema_version FROM vault_header;")}");
            output.WriteLine($"vaultId    : {Convert.ToHexString((byte[])(await Object(connection, "SELECT vault_id FROM vault_header;"))!)}");
            output.WriteLine($"kdf        : mem={await Scalar(connection, "SELECT kdf_memory_kib FROM vault_header;")} KiB, " +
                             $"iter={await Scalar(connection, "SELECT kdf_iterations FROM vault_header;")}, " +
                             $"par={await Scalar(connection, "SELECT kdf_parallelism FROM vault_header;")}");
        }
        if (tables.Contains("migrations"))
        {
            var migrations = connection.CreateCommand();
            migrations.CommandText = "SELECT schema_version, applied_utc FROM migrations ORDER BY schema_version;";
            await using var reader = await migrations.ExecuteReaderAsync();
            while (await reader.ReadAsync()) output.WriteLine($"migração   : esquema {reader.GetInt32(0)} em {reader.GetString(1)}");
        }
        if (tables.Contains("vault_security"))
            output.WriteLine($"segurança  : metadata de {await Scalar(connection, "SELECT length(metadata) FROM vault_security;")} bytes");
    }

    private static async Task<string?> Scalar(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync());
    }

    private static async Task<object?> Object(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }
}
