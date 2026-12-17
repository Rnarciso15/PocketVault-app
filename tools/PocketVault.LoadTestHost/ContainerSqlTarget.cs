// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.IntegrationTests;

namespace PocketVault.LoadTestHost;

/// <summary>Base de dados descartável de uma execução de carga: LocalDB privada (fixture dos testes) ou SQL Server em contentor.</summary>
internal interface ISqlRunDatabase : IAsyncDisposable
{
    string DatabaseName { get; }
    string ConnectionString { get; }
    int MaxPoolSize { get; }
    Task InitializeAsync();
}

internal sealed class LocalDbRunDatabase(SqlServerDisposableFixture fixture) : ISqlRunDatabase
{
    public string DatabaseName => fixture.DatabaseName;
    public string ConnectionString => fixture.ConnectionString;
    public int MaxPoolSize => 100;
    public Task InitializeAsync() => fixture.InitializeAsync();
    public async ValueTask DisposeAsync() => await fixture.DisposeAsync();
}

/// <summary>
/// Alvo SQL do modo contentor (<c>LOADTEST_CONTAINER=1</c>): o serviço «sqlserver» da rede Docker privada criada por
/// <c>tools/loadtest-containers/docker-compose.loadtest.yml</c>. Recusa qualquer outro servidor (só o nome de serviço
/// <c>sqlserver</c>, autenticação SQL com <c>sa</c>, base <c>master</c>) e cria uma base <c>PocketVaultTest_&lt;guid&gt;</c>
/// própria da execução, que apaga no fim. A palavra-passe do <c>sa</c> é gerada pelo script de corrida e nunca é escrita
/// em ficheiros nem em logs.
/// </summary>
internal sealed class ContainerSqlTarget : ISqlRunDatabase
{
    private readonly string _masterConnection;
    private bool _created;

    private ContainerSqlTarget(string masterConnection, int maxPool)
    {
        _masterConnection = masterConnection;
        MaxPoolSize = maxPool;
        DatabaseName = "PocketVaultTest_" + Guid.NewGuid().ToString("N");
        ConnectionString = new SqlConnectionStringBuilder(masterConnection) { InitialCatalog = DatabaseName, Pooling = true, MaxPoolSize = maxPool }.ConnectionString;
    }

    public string DatabaseName { get; }
    public string ConnectionString { get; }
    public int MaxPoolSize { get; }

    public static bool IsRequested() => Environment.GetEnvironmentVariable("LOADTEST_CONTAINER") == "1";

    public static Task<ISqlRunDatabase> CreateAsync()
    {
        var raw = Environment.GetEnvironmentVariable("LOADTEST_SQL_MASTER_CONNECTION");
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("LOADTEST_SQL_MASTER_CONNECTION é obrigatório no modo contentor.");
        SqlConnectionStringBuilder builder;
        try { builder = new SqlConnectionStringBuilder(raw); }
        catch (ArgumentException) { throw new InvalidOperationException("A connection string do SQL do contentor é inválida."); }
        if (builder.IntegratedSecurity || builder.UserID != "sa" || string.IsNullOrEmpty(builder.Password)
            || !string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase)
            || !(string.Equals(builder.DataSource, "sqlserver", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(builder.DataSource, "sqlserver,1433", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("O alvo SQL do modo contentor tem de ser o serviço «sqlserver» do compose de carga, com sa e master.");
        var maxPool = int.TryParse(Environment.GetEnvironmentVariable("LOADTEST_SQL_MAX_POOL"), out var pool) && pool is >= 10 and <= 2000 ? pool : 100;
        builder.PersistSecurityInfo = false;
        return Task.FromResult<ISqlRunDatabase>(new ContainerSqlTarget(builder.ConnectionString, maxPool));
    }

    public async Task InitializeAsync()
    {
        // O SQL Server do contentor pode demorar a aceitar ligações mesmo depois do healthcheck: repete durante ~60 s.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var master = new SqlConnection(_masterConnection);
                await master.OpenAsync();
                await using var create = master.CreateCommand();
                create.CommandText = $"CREATE DATABASE [{DatabaseName}];";
                await create.ExecuteNonQueryAsync();
                _created = true;
                return;
            }
            catch (SqlException) when (attempt < 30) { await Task.Delay(2000); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_created) return;
        SqlConnection.ClearAllPools();
        try
        {
            await using var master = new SqlConnection(_masterConnection);
            await master.OpenAsync();
            await using var drop = master.CreateCommand();
            drop.CommandText = $"ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}];";
            await drop.ExecuteNonQueryAsync();
        }
        catch (SqlException) { /* o volume do SQL é apagado pelo script de corrida */ }
    }
}
