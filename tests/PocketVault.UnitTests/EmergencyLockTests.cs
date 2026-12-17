// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// The revocation invariants that any lock path — manual, by inactivity, or a failed write —
/// depends on: the key is zeroed before anything else and nothing revives it, in-flight work
/// cannot delay the zeroing, and nothing derived from a revoked key ever reaches the database.
/// </summary>
public sealed class EmergencyLockTests
{
    [Fact]
    public void RevocationZeroesTheVaultKeyAndRefusesFurtherUse()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var access = CreateAccess(key);
        Assert.False(access.IsRevoked);

        access.Revoke();

        Assert.True(access.IsRevoked);
        Assert.True(key.All(b => b == 0));
        Assert.Throws<VaultLockedException>(() => access.ThrowIfRevoked());
        Assert.Throws<VaultLockedException>(() => { _ = access.VaultKey.Length; });
    }

    [Fact]
    public void RevocationIsIdempotentFromManyThreadsAtOnce()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var access = CreateAccess(key);

        Parallel.For(0, 128, _ => access.Revoke());

        Assert.True(access.IsRevoked);
        Assert.True(key.All(b => b == 0));
    }

    [Fact]
    public async Task RevokeDoesNotWaitForAnOperationHoldingTheSessionGate()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var access = CreateAccess(key);
        await using var manager = new VaultSessionManager(new StubVaultService(access));
        var session = await manager.UnlockAsync("synthetic-only"u8.ToArray());

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = session.RunAsync(async _ => { started.SetResult(); await release.Task; return 1; });
        await started.Task;

        // The gate is held by an operation that will not return. Under the old lock path this
        // is exactly where the key stayed alive; revocation must not observe the gate at all.
        var stopwatch = Stopwatch.StartNew();
        manager.RevokeCurrent();
        stopwatch.Stop();

        Assert.True(key.All(b => b == 0));
        Assert.False(session.IsUnlocked);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), "revocation blocked for " + stopwatch.Elapsed);

        release.SetResult();
        await Assert.ThrowsAsync<VaultLockedException>(() => blocked);
    }

    [Fact]
    public async Task NormalLockStillWaitsForTheSessionToBecomeQuiescent()
    {
        // The counterpart of the test above: the emergency path skips the gate, the ordinary
        // lock must not, or teardown could race work that is still running.
        await using var manager = new VaultSessionManager(new StubVaultService(CreateAccess(RandomNumberGenerator.GetBytes(32))));
        var session = await manager.UnlockAsync("synthetic-only"u8.ToArray());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = session.RunAsync(async _ => { started.SetResult(); await release.Task; return 1; });
        await started.Task;

        var locking = session.LockAsync();
        var completed = await Task.WhenAny(locking, Task.Delay(200));
        Assert.NotSame(locking, completed);

        release.SetResult();
        await Assert.ThrowsAsync<VaultLockedException>(() => blocked);
        await locking;
    }

    [Fact]
    public async Task AWriteThatRacesRevocationNeverReachesTheRepository()
    {
        // The race: the operation already holds a span over the key buffer and silently starts reading zeros;
        // without the barrier it would store an envelope nobody could decrypt.
        var repository = new RecordingRepository();
        VaultAccess? access = null;
        var crypto = new RevokingCryptoService(() => access!.Revoke());
        var service = new VaultService(repository, new StubKeyDerivation(), crypto);
        access = CreateAccess(RandomNumberGenerator.GetBytes(32));

        await Assert.ThrowsAsync<VaultLockedException>(() => service.CreateEntryAsync(access, SyntheticEntry()));

        Assert.Equal(0, repository.Writes);
    }

    [Fact]
    public async Task AnImportBatchIsNotWrittenAfterRevocation()
    {
        // Import commits with CancellationToken.None by design, so cancellation cannot be what
        // stops it. This proves the explicit barrier covers that path too.
        var repository = new RecordingRepository();
        VaultAccess? access = null;
        var crypto = new RevokingCryptoService(() => access!.Revoke());
        var service = new VaultService(repository, new StubKeyDerivation(), crypto);
        access = CreateAccess(RandomNumberGenerator.GetBytes(32));

        await Assert.ThrowsAsync<VaultLockedException>(() =>
            service.ImportEntriesAsync(access, OneEntry(), batchSize: 1, written: null));

        Assert.Equal(0, repository.Writes);
    }

    /// <summary>
    /// Nenhum caminho de escrita de entradas aceita uma sessão revogada — e recusa cedo.
    /// </summary>
    /// <remarks>
    /// O <c>ValidateAccess</c> lança primeiro, pelo que a barreira imediatamente antes de persistir
    /// não é exercida aqui: isso cobrem os testes de corrida, que revogam <b>depois</b> de a operação começar.
    /// </remarks>
    [Fact]
    public async Task EveryEntryWritePathRefusesARevokedAccessAtTheDoor()
    {
        var repository = new RecordingRepository();
        var service = new VaultService(repository, new StubKeyDerivation(), new AesGcmCryptoService());
        var access = CreateAccess(RandomNumberGenerator.GetBytes(32));
        access.Revoke();

        await Assert.ThrowsAsync<VaultLockedException>(() => service.CreateEntryAsync(access, SyntheticEntry()));
        await Assert.ThrowsAsync<VaultLockedException>(() => service.UpdateEntryAsync(access, SyntheticEntry() with { Revision = 1 }));
        await Assert.ThrowsAsync<VaultLockedException>(() => service.DeleteEntryAsync(access, Guid.NewGuid(), 1));
        Assert.Equal(0, repository.Writes);
    }

    [Fact]
    public async Task AnEmergencyDrainReleasesTheSessionEvenWhenAnOperationNeverReturns()
    {
        using var operations = new ApplicationOperationCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stuck = operations.ExecuteAsync(ApplicationOperationCatalog.VaultWrite, async _ =>
        {
            started.SetResult();
            await release.Task;
        });
        await started.Task;

        var released = false;
        await operations.ShutdownAsync(
            () => { released = true; return Task.CompletedTask; },
            () => Task.CompletedTask,
            TimeSpan.FromMilliseconds(100)).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(released);

        release.SetResult();
        await stuck;
    }

    [Fact]
    public async Task AUserRequestedShutdownStillWaitsForAdmittedWork()
    {
        using var operations = new ApplicationOperationCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = operations.ExecuteAsync(ApplicationOperationCatalog.VaultWrite, async _ =>
        {
            started.SetResult();
            await release.Task;
        });
        await started.Task;

        var shutdown = operations.ShutdownAsync(() => Task.CompletedTask, () => Task.CompletedTask);
        var completed = await Task.WhenAny(shutdown, Task.Delay(200));
        Assert.NotSame(shutdown, completed);

        release.SetResult();
        await work;
        await shutdown.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static VaultAccess CreateAccess(byte[] key) =>
        new(new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            new byte[16], Guid.NewGuid(), [1]), new SensitiveBuffer(key));

    private static LoginEntry SyntheticEntry() =>
        new(Guid.NewGuid(), "Synthetic", "synthetic.user", "synthetic-only", "", "", null, [], false, 0);

    private static async IAsyncEnumerable<LoginEntry> OneEntry()
    {
        yield return SyntheticEntry();
        await Task.CompletedTask;
    }

    /// <summary>Revokes the key at the exact moment a caller is holding a span over it.</summary>
    private sealed class RevokingCryptoService(Action onEncrypt) : ICryptoService
    {
        private readonly AesGcmCryptoService _inner = new();
        public CryptoEnvelope Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, EnvelopeContext context, ReadOnlySpan<byte> additionalAuthenticatedData = default)
        {
            var envelope = _inner.Encrypt(plaintext, key, context, additionalAuthenticatedData);
            onEncrypt();
            return envelope;
        }
        public byte[] Decrypt(CryptoEnvelope envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> additionalAuthenticatedData = default) =>
            _inner.Decrypt(envelope, key, additionalAuthenticatedData);
    }

    private sealed class StubKeyDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength) =>
            new byte[outputLength];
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

    private sealed class RecordingRepository : IVaultRepository
    {
        public int Writes;
        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) { Writes++; return Task.FromResult(true); }
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) { Writes++; return Task.FromResult(true); }
    }
}
