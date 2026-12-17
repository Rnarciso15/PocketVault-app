// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Konscious.Security.Cryptography;
using PocketVault.Core.Cryptography;

namespace PocketVault.Infrastructure.Cryptography;

/// <summary>
/// Argon2id through Konscious, with the library's working memory handed back to the operating
/// system as soon as the derivation is over.
/// </summary>
/// <remarks>
/// Konscious allocates one never-cleared <c>ulong[]</c> per lane (4 × 64 MiB at the recommended
/// parameters); afterwards they hold the final block of every lane, one hash away from the master
/// key, and an ordinary collection keeps the pages committed. A single
/// <see cref="GCCollectionMode.Aggressive"/> collection per derivation decommits them (about a
/// dozen milliseconds; see <c>docs/performance-optimization-20260915.md</c>).
///
/// The derived key is written into a pinned array so no compaction can leave an unzeroed copy;
/// the caller still owns and zeroes it.
/// </remarks>
public sealed class Argon2idKeyDerivationService : IKeyDerivationService
{
    private const int MaximumQueuedDerivations = 2;
    private static readonly TimeSpan MaximumQueueWait = TimeSpan.FromSeconds(30);
    private static readonly SemaphoreSlim DerivationSlot = new(1, 1);
    private static int _queuedDerivations;
    private readonly Action _releaseWorkingMemory;
    private readonly Action _afterSlotAcquired;

    public Argon2idKeyDerivationService() : this(ReleaseWorkingMemory, static () => { }) { }

    /// <summary>Lets a test observe the release; production always uses the parameterless constructor.</summary>
    public Argon2idKeyDerivationService(Action releaseWorkingMemory) : this(releaseWorkingMemory, static () => { }) { }

    internal Argon2idKeyDerivationService(Action releaseWorkingMemory, Action afterSlotAcquired)
    {
        _releaseWorkingMemory = releaseWorkingMemory ?? throw new ArgumentNullException(nameof(releaseWorkingMemory));
        _afterSlotAcquired = afterSlotAcquired ?? throw new ArgumentNullException(nameof(afterSlotAcquired));
    }

    public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
    {
        parameters.Validate();
        if (salt.Length != 16)
            throw new ArgumentException("Argon2id salt must contain exactly 16 bytes.", nameof(salt));
        if (outputLength is < 16 or > 64)
            throw new ArgumentOutOfRangeException(nameof(outputLength));

        if (Interlocked.Increment(ref _queuedDerivations) > MaximumQueuedDerivations)
        {
            Interlocked.Decrement(ref _queuedDerivations);
            throw new InvalidOperationException("KDF_CAPACITY_EXCEEDED");
        }
        bool acquired;
        try { acquired = DerivationSlot.Wait(MaximumQueueWait); }
        finally { Interlocked.Decrement(ref _queuedDerivations); }
        if (!acquired) throw new InvalidOperationException("KDF_QUEUE_TIMEOUT");
        try
        {
            _afterSlotAcquired();
            var key = GC.AllocateArray<byte>(outputLength, pinned: true);
            try
            {
                Derive(password, salt, parameters, key);
                return key;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(key);
                throw;
            }
        }
        finally
        {
            // After Derive has returned, so nothing on this stack still reaches the lanes.
            try { _releaseWorkingMemory(); }
            finally { DerivationSlot.Release(); }
        }
    }

    /// <summary>
    /// Kept out of line so the library's objects are unreachable once it returns: the
    /// collection that follows can only release memory nothing refers to.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Derive(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, byte[] destination)
    {
        var passwordCopy = password.ToArray();
        var saltCopy = salt.ToArray();
        byte[]? derived = null;
        try
        {
            using var argon2 = new Argon2id(passwordCopy)
            {
                Salt = saltCopy,
                MemorySize = parameters.MemoryKiB,
                Iterations = parameters.Iterations,
                DegreeOfParallelism = parameters.Parallelism
            };
            derived = argon2.GetBytes(destination.Length);
            derived.CopyTo(destination, 0);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordCopy);
            CryptographicOperations.ZeroMemory(saltCopy);
            if (derived is not null) CryptographicOperations.ZeroMemory(derived);
        }
    }

    private static void ReleaseWorkingMemory() =>
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    internal static int QueuedDerivations => Volatile.Read(ref _queuedDerivations);
}
