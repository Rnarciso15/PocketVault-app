// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Caracterização do cofre local com várias ligações ao mesmo ficheiro (dois processos usam ligações independentes,
/// sem pool): serve de critério de equivalência para qualquer troca do acesso SQLite. Dados exclusivamente sintéticos.
/// </summary>
public sealed class VaultMultiClientTests : IDisposable
{
    private const int Clients = 4;
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Independent_clients_updating_the_same_revision_let_exactly_one_win()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var path = Path.Combine(_directory, "same-revision.db");
            var (_, creator) = Client(path);
            await creator.CreateAsync(password);
            using var creatorAccess = await creator.OpenAsync(password);
            var created = await creator.CreateEntryAsync(creatorAccess, Entry("Synthetic shared"));

            var clients = Enumerable.Range(0, Clients).Select(_ => Client(path).Service).ToArray();
            var accesses = new List<IDisposable>();
            try
            {
                foreach (var client in clients) accesses.Add(await client.OpenAsync(password));
                // Task.Run garante concorrência real mesmo que o repositório complete de forma síncrona.
                var outcomes = await Task.WhenAll(clients.Select((client, index) => Task.Run(async () =>
                {
                    try { await client.UpdateEntryAsync((VaultAccess)accesses[index], created with { Name = $"Synthetic edit {index}" }); return "updated"; }
                    catch (VaultConcurrencyException) { return "conflict"; }
                })));

                Assert.Single(outcomes, outcome => outcome == "updated");
                Assert.Equal(Clients - 1, outcomes.Count(outcome => outcome == "conflict"));
                var winner = Array.IndexOf(outcomes, "updated");
                var final = Assert.IsType<LoginEntry>(await creator.ReadEntryAsync(creatorAccess, created.Id));
                Assert.NotEqual(created.Revision, final.Revision);
                Assert.Equal($"Synthetic edit {winner}", final.Name);
            }
            finally { foreach (var access in accesses) access.Dispose(); }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task Independent_clients_creating_different_entries_never_surface_a_lock_error_and_lose_nothing()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var path = Path.Combine(_directory, "distinct-entries.db");
            var (_, creator) = Client(path);
            await creator.CreateAsync(password);

            var clients = Enumerable.Range(0, Clients).Select(_ => Client(path).Service).ToArray();
            var accesses = new List<VaultAccess>();
            try
            {
                foreach (var client in clients) accesses.Add(await client.OpenAsync(password));
                await Task.WhenAll(clients.Select((client, index) =>
                    Task.Run(async () =>
                    {
                        for (var item = 0; item < 3; item++)
                            await client.CreateEntryAsync(accesses[index], Entry($"Synthetic {index}-{item}"));
                    })));

                using var reader = await creator.OpenAsync(password);
                var all = await creator.ReadEntriesAsync(reader);
                Assert.Equal(Clients * 3, all.Count);
                Assert.Equal(Clients * 3, all.Select(entry => entry.Name).Distinct().Count());
            }
            finally { foreach (var access in accesses) access.Dispose(); }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task A_delete_and_updates_racing_on_one_revision_leave_one_consistent_outcome()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var path = Path.Combine(_directory, "delete-race.db");
            var (_, creator) = Client(path);
            await creator.CreateAsync(password);
            using var creatorAccess = await creator.OpenAsync(password);
            var created = await creator.CreateEntryAsync(creatorAccess, Entry("Synthetic contested"));

            var clients = Enumerable.Range(0, Clients).Select(_ => Client(path).Service).ToArray();
            var accesses = new List<VaultAccess>();
            try
            {
                foreach (var client in clients) accesses.Add(await client.OpenAsync(password));
                var outcomes = await Task.WhenAll(clients.Select((client, index) => Task.Run(async () =>
                {
                    try
                    {
                        if (index == 0) await client.DeleteEntryAsync(accesses[index], created.Id, created.Revision);
                        else await client.UpdateEntryAsync(accesses[index], created with { Name = $"Synthetic edit {index}" });
                        return "applied";
                    }
                    catch (VaultConcurrencyException) { return "conflict"; }
                })));

                Assert.Single(outcomes, outcome => outcome == "applied");
                var winner = Array.IndexOf(outcomes, "applied");
                var remaining = await creator.ReadEntriesAsync(creatorAccess);
                if (winner == 0) Assert.Empty(remaining);   // o delete venceu: o registo desapareceu e nenhuma edição o ressuscitou
                else Assert.Equal($"Synthetic edit {winner}", Assert.Single(remaining).Name);   // uma edição venceu: o registo mantém-se
            }
            finally { foreach (var access in accesses) access.Dispose(); }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private (SqliteVaultRepository Repository, VaultService Service) Client(string path)
    {
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(path);
        return (repository, new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService()));
    }

    private static LoginEntry Entry(string name) =>
        new(Guid.Empty, name, "synthetic@example.test", "synthetic-password", "https://example.test", "Synthetic notes", null, [], false, 0);

    public void Dispose()
    {
        // As ligações são sem pool; mesmo assim limpa o pool e repete a remoção, porque no Windows um ficheiro SQLite
        // ainda aberto por um cliente do teste faria falhar um teste verde.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        for (var attempt = 0; attempt < 5 && Directory.Exists(_directory); attempt++)
        {
            try { TestDirectory.Delete(_directory); }
            catch (IOException) { Thread.Sleep(100 * (attempt + 1)); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100 * (attempt + 1)); }
        }
    }
}
