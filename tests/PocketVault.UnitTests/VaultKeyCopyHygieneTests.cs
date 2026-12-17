// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// `VaultSecurityService` still takes raw key material rather than the `VaultAccess` that owns
/// it, so `VaultSecuritySettingsStore` has to copy the vault key into a plain array. Emergency
/// revocation cannot reach a copy: zeroing the session's `SensitiveBuffer` does nothing to an
/// array carved out of it. These tests pin the two properties that copy must have.
/// </summary>
/// <remarks>
/// The copy's own bytes after the call are not asserted: that needs an interface over the sealed
/// `VaultSecurityService` (future work in ADR-0016). Covered: the copy stays valid for the whole
/// operation and the source buffer is never the one cleared.
/// </remarks>
[Collection("Argon2id resource budget")]
public sealed class VaultKeyCopyHygieneTests
{
    [Fact]
    public async Task ASettingsSaveKeepsTheKeyUsableForEveryStepOfTheOperation()
    {
        // One copy serves both halves of a save: read the existing private metadata, then write
        // it back. A copy cleared between them would be invisible — the write would simply
        // encrypt under zeros — so the recording service checks every use saw the real key.
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        var crypto = new RecordingCryptoService();
        var context = await VaultContextAsync(vaultKey, crypto, new MemoryRepository());

        // The first save creates the private envelope; without it the read half short-circuits
        // before it ever touches the key, and this test would prove nothing about the copy.
        await context.Store.SaveAsync(new AutoLockSettings(5));
        crypto.KeysSeen.Clear();
        await context.Store.SaveAsync(new AutoLockSettings(15));

        Assert.Equal(2, crypto.KeysSeen.Count); // one decrypt to read, one encrypt to write
        Assert.All(crypto.KeysSeen, key => Assert.True(key.SequenceEqual(vaultKey)));
    }

    [Fact]
    public async Task ASettingsSaveNeverClearsTheSessionsOwnKey()
    {
        // The store must zero its copy, never the buffer it copied from. Aliasing the source
        // instead of copying it would pass every functional test and lock the vault at random.
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        var context = await VaultContextAsync(vaultKey, new AesGcmCryptoService(), new MemoryRepository());

        await context.Store.SaveAsync(new AutoLockSettings(5));

        Assert.True(context.Access.VaultKey.SequenceEqual(vaultKey));
        Assert.False(context.Access.IsRevoked);
    }

    [Fact]
    public async Task AFailedSettingsSaveStillLeavesTheSessionKeyIntact()
    {
        // The failure path is the one that regresses silently: a copy zeroed only on success
        // leaks on every error, and a `finally` that clears the wrong array breaks the session.
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        var repository = new MemoryRepository();
        var context = await VaultContextAsync(vaultKey, new AesGcmCryptoService(), repository);
        repository.FailReplace = true;

        await Assert.ThrowsAsync<IOException>(() => context.Store.SaveAsync(new AutoLockSettings(5)));

        Assert.True(context.Access.VaultKey.SequenceEqual(vaultKey));
        Assert.False(context.Access.IsRevoked);
    }

    private sealed record VaultContext(VaultSecuritySettingsStore Store, VaultAccess Access);

    private static async Task<VaultContext> VaultContextAsync(byte[] vaultKey, ICryptoService crypto, MemoryRepository repository)
    {
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
            KdfParameters.Recommended, RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        repository.Header = header;
        var security = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), crypto,
            new MfaKeyDerivationService(), new RecoveryKeyService());
        var created = await security.CreateAsync(header, RandomNumberGenerator.GetBytes(32), vaultKey);
        CryptographicOperations.ZeroMemory(created.RecoveryKey);

        // The store's own copy is what is under test, so the session owns a separate array.
        var access = new VaultAccess(header, new SensitiveBuffer(vaultKey.ToArray()));
        var manager = new VaultSessionManager(new StubVaultService(access));
        var session = await manager.UnlockAsync("synthetic-only"u8.ToArray());

        // A path that cannot exist, so the legacy migration branch never reads or deletes.
        var legacy = Path.Combine(Path.GetTempPath(), "pocketvault-tests", $"{Guid.NewGuid():N}.json");
        return new VaultContext(new VaultSecuritySettingsStore(repository, security, () => session, new PocketVault.Infrastructure.Security.JsonLegacySecuritySettingsFile(legacy)), access);
    }

    private sealed class RecordingCryptoService : ICryptoService
    {
        private readonly AesGcmCryptoService _inner = new();
        public List<byte[]> KeysSeen { get; } = [];

        public CryptoEnvelope Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, EnvelopeContext context, ReadOnlySpan<byte> additionalAuthenticatedData = default)
        {
            KeysSeen.Add(key.ToArray());
            return _inner.Encrypt(plaintext, key, context, additionalAuthenticatedData);
        }

        public byte[] Decrypt(CryptoEnvelope envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> additionalAuthenticatedData = default)
        {
            KeysSeen.Add(key.ToArray());
            return _inner.Decrypt(envelope, key, additionalAuthenticatedData);
        }
    }

    private sealed class MemoryRepository : IVaultRepository
    {
        private VaultSecurityMetadata? _metadata;
        public VaultHeader? Header;
        public bool FailReplace;

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Header ?? throw new InvalidOperationException("The test repository has no header."));
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) { Header = header; return Task.CompletedTask; }
        public Task<VaultSecurityMetadata?> ReadSecurityMetadataAsync(Guid vaultId, CancellationToken cancellationToken = default) => Task.FromResult(_metadata);
        public Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken = default)
        {
            if (FailReplace) throw new IOException("synthetic storage failure");
            _metadata = metadata;
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubVaultService(VaultAccess opened) : IVaultService
    {
        public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.FromResult(opened);
        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
