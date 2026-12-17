// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

// O aquecimento corre sobre uma base em memória e dados sintéticos: nunca toca no cofre do utilizador.
public sealed class SqliteWarmUpTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PocketVault-sqlite-warmup-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }

    [Fact]
    public async Task Warm_up_completes_creates_no_file_and_can_run_concurrently_with_real_reads()
    {
        var path = Path.Combine(_root, "vault.db");
        var repository = new SqliteVaultRepository(path);
        await repository.CreateAsync(SqliteLegacySchemaCompatibilityTests.SyntheticHeader());
        var before = Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order().ToArray();

        var tasks = Enumerable.Range(0, 3).Select(_ => SqliteVaultRepository.WarmUpAsync())
            .Append(repository.ReadHeaderAsync()).Append(repository.ReadEntriesAsync()).ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(before, Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Empty(await repository.ReadEntriesAsync());
    }

    [Fact]
    public async Task Warm_up_honours_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SqliteVaultRepository.WarmUpAsync(cancellation.Token));
    }
}
