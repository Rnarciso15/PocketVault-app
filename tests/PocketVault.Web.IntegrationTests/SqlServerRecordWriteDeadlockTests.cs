// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics.Metrics;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Escritas simultâneas de contas sem relação não se bloqueiam em ciclo. Os grafos XE do teste de carga mostraram
/// <c>INSERT encrypted_vault_records</c> contra <c>INSERT encrypted_vault_records</c> (e contra a ligação de conteúdo em
/// <c>document_contents</c>) em <c>RangeS-S</c> / <c>RangeI-N</c> da chave primária: as leituras SERIALIZABLE de existência e de
/// soma da quota seguram o intervalo até à primeira chave do cofre seguinte, que pertence a outra conta. O lock por conta já
/// exclui os escritores do mesmo cofre, por isso esses intervalos não acrescentam exclusão e só criam ciclos entre contas.
/// Cada repetição por deadlock (<c>pocketvault.sql.deadlock_retries</c>) é um deadlock real que o utilizador não vê.
/// </summary>
public sealed class SqlServerRecordWriteDeadlockTests : IAsyncLifetime
{
    private const long Quota = 1_000_000_000;
    private readonly SqlServerDisposableFixture _fixture = new();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Concurrent_record_writes_of_unrelated_accounts_do_not_deadlock()
    {
        const int accountCount = 80;
        const int waves = 8;
        var accounts = await CustomerAccountTestData.SeedQuotaAccountsAsync(_fixture, accountCount);
        var store = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
        var deadlocks = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == SqlServerTelemetry.MeterName) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref deadlocks, value));
        listener.Start();

        for (var wave = 0; wave < waves; wave++)
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var attempts = accounts.Select(async account =>
            {
                await start.Task;
                var outcomes = new List<EncryptedVaultRecordMutationResult>();
                var id = Guid.NewGuid();
                outcomes.Add(await store.CreateAsync(account.AccountId, account.VaultId, EncryptedVaultRecordType.VaultEntry, id, 1, new byte[64], Quota, default));
                outcomes.Add(await store.UpdateAsync(account.AccountId, account.VaultId, EncryptedVaultRecordType.VaultEntry, id, 1, 2, new byte[80], Quota, default));
                outcomes.Add(await store.CreateAsync(account.AccountId, account.VaultId, EncryptedVaultRecordType.VaultNote, Guid.NewGuid(), 1, new byte[32], Quota, default));
                return outcomes;
            }).ToArray();

            start.TrySetResult();
            var results = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(90));
            Assert.All(results, outcomes => Assert.All(outcomes, outcome => Assert.Equal(EncryptedVaultRecordMutationResult.Applied, outcome)));
        }

        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture);
        Assert.Equal(0, Interlocked.Read(ref deadlocks));
    }
}
