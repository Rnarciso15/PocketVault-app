// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

public sealed class SessionProjectionTests
{
    [Fact]
    public async Task ProjectionDecryptsOncePerSessionAndNeverExposesPassword()
    {
        var vault = new CountingVault();
        using var operations = new ApplicationOperationCoordinator();
        await using var sessions = new VaultSessionManager(vault);
        var service = new SessionVaultService(vault, operations);
        var session = await sessions.UnlockAsync("synthetic"u8.ToArray());

        var first = await service.ReadSessionProjectionsAsync(session);
        var second = await service.ReadSessionProjectionsAsync(session);

        Assert.Single(first); Assert.Same(first, second); Assert.Equal(1, vault.ReadEntriesCalls);
        Assert.Equal("Synthetic name", first[0].Name);
        Assert.DoesNotContain(typeof(SessionEntryProjection).GetProperties(), property => property.Name.Contains("Palavra-passe", StringComparison.OrdinalIgnoreCase));

        service.ClearSessionProjection(session);
        _ = await service.ReadSessionProjectionsAsync(session);
        Assert.Equal(2, vault.ReadEntriesCalls);
    }

    private sealed class CountingVault : IVaultService
    {
        public int ReadEntriesCalls { get; private set; }
        public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.FromResult(new VaultAccess(new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended, new byte[16], Guid.NewGuid(), [1]), new SensitiveBuffer(new byte[32])));
        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) { ReadEntriesCalls++; return Task.FromResult<IReadOnlyList<LoginEntry>>([new LoginEntry(Guid.NewGuid(), "Synthetic name", "synthetic.user", "synthetic-palavra-passe", "https://example.invalid", "", "Synthetic folder", [], true, 1)]); }
        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) => Task.FromResult<LoginEntry?>(null);
        public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => Task.FromResult(entry);
        public async Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default)
        {
            var count = 0;
            await foreach (var _ in entries.WithCancellation(cancellationToken)) count++;
            return count;
        }
        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => Task.FromResult(entry);
        public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
