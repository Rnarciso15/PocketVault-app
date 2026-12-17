// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Cada transação de quota tem de usar uma só ligação do pool: com uma segunda ligação por transação, N pedidos
/// concorrentes com um pool pequeno seguram todos uma ligação à espera de outra e esgotam-no.
/// </summary>
public sealed class QuotaConnectionPoolTests : IAsyncLifetime
{
    private const int Concurrency = 24;
    private readonly SqlServerDisposableFixture _fixture = new();
    private string _pooled = string.Empty;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _pooled = new SqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            Pooling = true, MaxPoolSize = 5, ConnectTimeout = 5, ApplicationName = "PocketVaultQuotaPoolTest"
        }.ConnectionString;
    }

    public Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        return _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Concurrent_reservations_do_not_exhaust_a_small_connection_pool()
    {
        var accounts = await CustomerAccountTestData.SeedQuotaAccountsAsync(_fixture, Concurrency);
        var store = new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_pooled));

        var results = await Task.WhenAll(accounts.Select(a => store.TryReserveAsync(a.AccountId, a.VaultId, Guid.NewGuid(), 1, 1_000_000,
            TimeSpan.FromMinutes(5), CancellationToken.None)));

        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task Concurrent_record_writes_do_not_exhaust_a_small_connection_pool()
    {
        var accounts = await CustomerAccountTestData.SeedQuotaAccountsAsync(_fixture, Concurrency);
        var records = new SqlServerEncryptedVaultRecordStore(_pooled);

        var results = await Task.WhenAll(accounts.Select(a => records.CreateAsync(a.AccountId, a.VaultId, EncryptedVaultRecordType.VaultEntry,
            Guid.NewGuid(), 1, new byte[8], 1_000_000, CancellationToken.None)));

        Assert.All(results, result => Assert.Equal(EncryptedVaultRecordMutationResult.Applied, result));
    }

    [Fact]
    public async Task Concurrent_account_deletions_do_not_exhaust_a_small_connection_pool()
    {
        var accounts = new List<RichAccount>();
        for (var index = 0; index < Concurrency; index++)
            accounts.Add(await AccountDeletionTestData.SeedRichAccountAsync(_fixture, $"POOL-DELETE-{index}@EXAMPLE.INVALID"));
        var store = new SqlServerAccountDeletionStore(_pooled, new SqlServerEmailOutbox(_pooled, new EphemeralDataProtectionProvider()));

        var results = await Task.WhenAll(accounts.Select(a => store.DeleteAsync(a.AccountId, a.PasswordHash, null,
            DateTimeOffset.UtcNow, CancellationToken.None)));

        // Cada transação usa uma só ligação (nenhuma espera por uma segunda enquanto segura a primeira), mas a eliminação passou a
        // ter várias transações curtas (I7): com 24 pedidos em simultâneo para um pool de 5 ligações e 5 s de espera, parte das
        // fases de limpeza expira a pedir ligação e fica para a retoma. O pedido já foi aceite (irreversível), por isso responde
        // «eliminada»; a retoma sequencial conclui o resto e o contador acaba exato.
        Assert.All(results, result => Assert.Equal(AccountDeletionStoreOutcome.Deleted, result));
        for (var round = 0; round < 30 && await PendingAsync() > 0; round++)
            await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 50, CancellationToken.None);
        Assert.Equal(0, await PendingAsync());
        Assert.Equal(Concurrency, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.accounts WHERE deleted_utc IS NOT NULL;"));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
    }

    private Task<int> PendingAsync() => AccountDeletionTestData.ScalarAsync(_fixture,
        "SELECT COUNT(*) FROM dbo.accounts WHERE status=2 AND deleted_utc IS NULL;");
}
