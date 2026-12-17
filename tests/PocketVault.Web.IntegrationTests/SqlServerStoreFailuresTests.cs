// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerStoreFailuresTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture = new();
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task Known_EF_wrappers_preserve_SQL_classification_without_swallowing_cancellation_or_programming_errors()
    {
        var missing = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = "PocketVaultMissingSynthetic_" + Guid.NewGuid().ToString("N"),
            ConnectRetryCount = 0, ConnectTimeout = 1
        };
        await using var connection = new SqlConnection(missing.ConnectionString);
        var sql = await Assert.ThrowsAsync<SqlException>(() => connection.OpenAsync());
        Assert.True(SqlServerStoreFailures.IsUnavailable(sql));
        Assert.True(SqlServerStoreFailures.IsUnavailable(new DbUpdateException("Synthetic wrapper", sql)));
        Assert.True(SqlServerStoreFailures.IsUnavailable(new InvalidOperationException("Synthetic wrapper",
            new DbUpdateException("Synthetic wrapper", sql))));
        Assert.False(SqlServerStoreFailures.IsUnavailable(new OperationCanceledException()));
        Assert.False(SqlServerStoreFailures.IsUnavailable(new DbUpdateConcurrencyException()));
        Assert.False(SqlServerStoreFailures.IsUnavailable(new InvalidOperationException("Synthetic programming failure")));
        Assert.False(SqlServerStoreFailures.IsUnavailable(new InvalidOperationException("Synthetic wrapper", new ArgumentException())));
    }
    [Theory]
    [InlineData(-2)]    // timeout do comando
    [InlineData(-1)]    // ligação
    [InlineData(2)]     // rede
    [InlineData(53)]
    [InlineData(258)]   // timeout de espera
    [InlineData(1205)]  // vítima de deadlock
    [InlineData(1222)]  // timeout de lock
    [InlineData(4060)]  // base de dados inacessível
    [InlineData(18456)] // login recusado
    [InlineData(701)]   // memória
    [InlineData(9002)]  // log cheio
    [InlineData(40613)] // base de dados indisponível (nuvem)
    public void Connection_timeout_deadlock_and_resource_failures_count_as_unavailable(int number)
    {
        var sql = SyntheticSqlException.Create(number);
        Assert.True(SqlServerStoreFailures.IsUnavailable(sql));
        Assert.True(SqlServerStoreFailures.IsUnavailable(new DbUpdateException("Synthetic wrapper", sql)));
        Assert.True(SqlServerStoreFailures.IsUnavailable(new InvalidOperationException("Synthetic wrapper", new DbUpdateException("Synthetic wrapper", sql))));
    }

    [Fact]
    public void Fatal_severity_counts_as_unavailable_whatever_the_number()
    {
        Assert.True(SqlServerStoreFailures.IsUnavailable(SyntheticSqlException.Create(99999, errorClass: 20)));
        Assert.True(SqlServerStoreFailures.IsUnavailable(new TimeoutException("Synthetic timeout")));
    }

    [Theory]
    [InlineData(2601)] // chave única
    [InlineData(2627)] // chave primária/única
    [InlineData(547)]  // FK/CHECK
    [InlineData(515)]  // NULL em coluna obrigatória
    [InlineData(8152)] // truncagem
    [InlineData(245)]  // conversão
    [InlineData(102)]  // sintaxe
    [InlineData(207)]  // coluna inválida
    [InlineData(208)]  // objeto inválido
    [InlineData(50000)] // THROW da aplicação
    public void Constraint_data_and_programming_failures_do_not_count_as_unavailable(int number)
    {
        var sql = SyntheticSqlException.Create(number);
        Assert.False(SqlServerStoreFailures.IsUnavailable(sql));
        Assert.False(SqlServerStoreFailures.IsUnavailable(new DbUpdateException("Synthetic wrapper", sql)));
    }
    [Fact]
    public async Task Deadlock_victims_are_retried_with_a_limit_and_other_failures_are_not()
    {
        var deadlock = new DbUpdateException("Synthetic wrapper", SyntheticSqlException.Create(1205));
        var attempts = 0;
        var result = await SqlServerStoreFailures.RetryOnDeadlockAsync(() =>
            ++attempts < 3 ? throw deadlock : Task.FromResult("done"), CancellationToken.None);
        Assert.Equal(("done", 3), (result, attempts));

        attempts = 0;
        await Assert.ThrowsAsync<DbUpdateException>(() => SqlServerStoreFailures.RetryOnDeadlockAsync<int>(
            () => { attempts++; throw deadlock; }, CancellationToken.None, maximumRetries: 2));
        Assert.Equal(3, attempts);

        attempts = 0;
        await Assert.ThrowsAsync<DbUpdateException>(() => SqlServerStoreFailures.RetryOnDeadlockAsync<int>(
            () => { attempts++; throw new DbUpdateException("Synthetic", SyntheticSqlException.Create(2627)); }, CancellationToken.None));
        Assert.Equal(1, attempts);
    }
    [Fact]
    public void Masking_stores_treat_every_database_failure_as_such_but_not_programming_errors()
    {
        foreach (var number in new[] { 2627, 547, 515, 1205, -2 })
        {
            var sql = SyntheticSqlException.Create(number);
            Assert.True(SqlServerStoreFailures.IsDatabaseFailure(sql));
            Assert.True(SqlServerStoreFailures.IsDatabaseFailure(new DbUpdateException("Synthetic wrapper", sql)));
        }
        Assert.True(SqlServerStoreFailures.IsDatabaseFailure(new TimeoutException()));
        Assert.False(SqlServerStoreFailures.IsDatabaseFailure(new OperationCanceledException()));
        Assert.False(SqlServerStoreFailures.IsDatabaseFailure(new InvalidOperationException("Synthetic programming failure")));
        Assert.False(SqlServerStoreFailures.IsDatabaseFailure(new DbUpdateConcurrencyException()));
    }
}
