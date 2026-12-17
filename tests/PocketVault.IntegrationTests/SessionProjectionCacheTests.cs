// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Lifecycle;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// A write folds itself into the cached session projection instead of discarding it. These
/// tests hold the cache to the only standard that matters: it must be indistinguishable from
/// a fresh read, contents and order alike. Every credential here is synthetic.
/// </summary>
public sealed class SessionProjectionCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreatingAnEntryLeavesTheCacheIdenticalToAFreshRead()
    {
        var vault = await OpenAsync(seed: 6);

        await vault.Entries.CreateEntryAsync(vault.Session, Entry("Nova conta"));

        await AssertCacheMatchesFreshReadAsync(vault);
        vault.Dispose();
    }

    [Fact]
    public async Task UpdatingAnEntryLeavesTheCacheIdenticalToAFreshRead()
    {
        var vault = await OpenAsync(seed: 6);
        var stored = await vault.Entries.ReadEntriesAsync(vault.Session);
        var target = stored.OrderBy(entry => entry.Name, StringComparer.Ordinal).First();

        await vault.Entries.UpdateEntryAsync(vault.Session, target with
        {
            Name = "Nome alterado",
            Category = "Outra pasta",
            IsFavorite = !target.IsFavorite,
            Url = "https://alterado.example.invalid/x"
        });

        await AssertCacheMatchesFreshReadAsync(vault);
        vault.Dispose();
    }

    [Fact]
    public async Task DeletingAnEntryLeavesTheCacheIdenticalToAFreshRead()
    {
        var vault = await OpenAsync(seed: 6);
        var stored = await vault.Entries.ReadEntriesAsync(vault.Session);
        var target = stored.First();

        await vault.Entries.DeleteEntryAsync(vault.Session, target.Id, target.Revision);

        await AssertCacheMatchesFreshReadAsync(vault);
        vault.Dispose();
    }

    [Fact]
    public async Task ManyWritesInARowStillLeaveTheCacheIdenticalToAFreshRead()
    {
        var vault = await OpenAsync(seed: 4);

        for (var index = 0; index < 12; index++)
        {
            var created = await vault.Entries.CreateEntryAsync(vault.Session, Entry($"Conta {index}"));
            var current = index % 3 == 0 ? await vault.Entries.UpdateEntryAsync(vault.Session, created with { IsFavorite = true }) : created;
            // Usar a revisão devolvida, em vez de a calcular: já não é sequencial.
            if (index % 4 == 0) await vault.Entries.DeleteEntryAsync(vault.Session, current.Id, current.Revision);
        }

        await AssertCacheMatchesFreshReadAsync(vault);
        vault.Dispose();
    }

    [Fact]
    public async Task StorageOrderIsInsertionOrderAndAnUpdateKeepsItsPlace()
    {
        // Os identificadores são aleatórios, portanto com a ordem antiga (por entry_id) esta
        // sequência só sairia certa por acaso. Com a ordem de armazenamento sai sempre.
        var vault = await OpenAsync(seed: 0);
        foreach (var name in new[] { "zeta", "alfa", "meio", "beta" })
            await vault.Entries.CreateEntryAsync(vault.Session, Entry(name));
        var stored = await vault.Entries.ReadEntriesAsync(vault.Session);
        Assert.Equal(["zeta", "alfa", "meio", "beta"], stored.Select(entry => entry.Name));

        await vault.Entries.UpdateEntryAsync(vault.Session, stored[0] with { Name = "zeta alterada" });
        var after = await vault.Entries.ReadEntriesAsync(vault.Session);
        Assert.Equal(["zeta alterada", "alfa", "meio", "beta"], after.Select(entry => entry.Name));

        await AssertCacheMatchesFreshReadAsync(vault);
        vault.Dispose();
    }

    [Fact]
    public async Task ASaveNoLongerReReadsEveryEntry()
    {
        var vault = await OpenAsync(seed: 20);
        await vault.Entries.ReadSessionProjectionsAsync(vault.Session);
        var before = vault.Repository.FullReads;

        await vault.Entries.CreateEntryAsync(vault.Session, Entry("Depois da medição"));
        var projections = await vault.Entries.ReadSessionProjectionsAsync(vault.Session);

        // Uma gravação não invalida a cache: esta leitura não reabre a ligação nem decifra as vinte e uma entradas.
        Assert.Equal(before, vault.Repository.FullReads);
        Assert.Equal(21, projections.Count);
        vault.Dispose();
    }

    [Fact]
    public async Task LockingDiscardsTheCacheRatherThanUpdatingIt()
    {
        var vault = await OpenAsync(seed: 3);
        await vault.Entries.ReadSessionProjectionsAsync(vault.Session);

        await vault.Sessions.LockAsync();

        // A locked session must never be handed cached names, user names or folders, even
        // though nothing here called ClearSessionProjection: it is refused exactly as an
        // uncached vault would be.
        Assert.False(vault.Session.IsUnlocked);
        await Assert.ThrowsAsync<VaultLockedException>(() => vault.Entries.ReadSessionProjectionsAsync(vault.Session));
        vault.Dispose();
    }

    [Fact]
    public async Task LockWhileWaitingForProjectionGateDoesNotReturnCachedProjection()
    {
        using var vault = await OpenAsync(seed: 1);
        var projection = await vault.Entries.ReadSessionProjectionsAsync(vault.Session);
        vault.Entries.ClearSessionProjection(vault.Session);

        // Controla a sequência da corrida sem atrasos temporais ou acesso a dados reais.
        var type = typeof(SessionVaultService);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var gate = (SemaphoreSlim)type.GetField("_projectionGate", flags)!.GetValue(vault.Entries)!;
        await gate.WaitAsync();
        try
        {
            var pending = vault.Entries.ReadSessionProjectionsAsync(vault.Session);
            Assert.False(pending.IsCompleted);
            type.GetField("_projectionSession", flags)!.SetValue(vault.Entries, vault.Session);
            type.GetField("_projection", flags)!.SetValue(vault.Entries, projection);
            vault.Session.Revoke();
            gate.Release();
            await Assert.ThrowsAsync<VaultLockedException>(() => pending);
        }
        finally
        {
            if (gate.CurrentCount == 0) gate.Release();
        }
    }

    private static async Task AssertCacheMatchesFreshReadAsync(VaultUnderTest vault)
    {
        var cached = await vault.Entries.ReadSessionProjectionsAsync(vault.Session);
        var snapshot = cached.ToArray();

        vault.Entries.ClearSessionProjection(vault.Session);
        var fresh = await vault.Entries.ReadSessionProjectionsAsync(vault.Session);

        Assert.Equal(fresh.Count, snapshot.Length);
        Assert.Equal(fresh, snapshot);   // records compare by value, and order is part of the claim
    }

    private static LoginEntry Entry(string name) => new(
        Guid.Empty, name, $"{name.Replace(' ', '.')}@example.invalid", "synthetic-password",
        $"https://{name.Replace(' ', '-')}.example.invalid", "", "Sintética", [], false, 0);

    private async Task<VaultUnderTest> OpenAsync(int seed)
    {
        Directory.CreateDirectory(_directory);
        var repository = new CountingRepository(new SqliteVaultRepository(Path.Combine(_directory, "vault.db")));
        var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());

        var password = "synthetic master password"u8.ToArray();
        try
        {
            await service.CreateAsync(password);
            var coordinator = new ApplicationOperationCoordinator();
            var sessions = new VaultSessionManager(service);
            var session = await sessions.UnlockAsync(password);
            var entries = new SessionVaultService(service, coordinator);
            for (var index = 0; index < seed; index++) await entries.CreateEntryAsync(session, Entry($"Semente {index}"));
            return new VaultUnderTest(session, entries, sessions, repository, coordinator);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private sealed record VaultUnderTest(
        IVaultSession Session, SessionVaultService Entries, VaultSessionManager Sessions,
        CountingRepository Repository, ApplicationOperationCoordinator Coordinator) : IDisposable
    {
        public void Dispose()
        {
            Sessions.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Coordinator.Dispose();
        }
    }

    /// <summary>Counts the reads that decrypt the whole vault, which is what the change removes.</summary>
    private sealed class CountingRepository(IVaultRepository inner) : IVaultRepository
    {
        public int FullReads { get; private set; }

        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default)
        {
            FullReads++;
            return inner.ReadEntriesAsync(cancellationToken);
        }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => inner.CreateAsync(header, cancellationToken);
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => inner.ReadHeaderAsync(cancellationToken);
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => inner.UpdateHeaderAsync(header, cancellationToken);
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => inner.ReadEntryAsync(entryId, cancellationToken);
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => inner.CreateEntryAsync(entry, cancellationToken);
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => inner.CreateEntriesAsync(entries, cancellationToken);
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => inner.UpdateEntryAsync(entry, expectedRevision, cancellationToken);
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => inner.DeleteEntryAsync(entryId, expectedRevision, cancellationToken);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
