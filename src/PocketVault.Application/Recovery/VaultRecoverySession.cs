// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Recovery;

/// <summary>VEK temporária para definir uma password nova; não implementa a API de uma sessão desbloqueada.</summary>
public sealed class VaultRecoverySession : IDisposable
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private readonly SensitiveBuffer _vaultKey;
    private int _state;

    internal VaultRecoverySession(RecoveryKitState snapshot, SensitiveBuffer vaultKey, DateTimeOffset expiresUtc)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _vaultKey = vaultKey ?? throw new ArgumentNullException(nameof(vaultKey));
        ExpiresUtc = expiresUtc;
    }

    internal RecoveryKitState Snapshot { get; }
    public DateTimeOffset ExpiresUtc { get; }
    public bool IsRevoked => (Volatile.Read(ref _state) & 1) != 0;

    internal void ThrowIfUnavailable(DateTimeOffset now)
    {
        if (IsRevoked || now >= ExpiresUtc) throw new VaultLockedException();
    }

    internal byte[] CopyVaultKey(DateTimeOffset now)
    {
        ThrowIfUnavailable(now);
        return _vaultKey.Span.ToArray();
    }

    internal async Task<T> CommitAsync<T>(DateTimeOffset now, Func<Task<T>> commit)
    {
        ThrowIfUnavailable(now);
        if (Interlocked.CompareExchange(ref _state, 2, 0) != 0) throw new VaultLockedException();
        try { return await commit().ConfigureAwait(false); }
        finally
        {
            while (true)
            {
                var state = Volatile.Read(ref _state);
                if (Interlocked.CompareExchange(ref _state, state & ~2, state) == state) break;
            }
        }
    }

    public void Dispose()
    {
        Interlocked.Or(ref _state, 1);
        _vaultKey.Dispose();
    }
}
