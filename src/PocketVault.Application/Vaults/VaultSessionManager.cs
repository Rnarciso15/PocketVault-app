// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public sealed class VaultSessionManager : IVaultSessionManager
{
    private readonly IVaultService _vaultService;
    private readonly SyncSchemaMigrationService? _syncMigration;
    private readonly SemaphoreSlim _transitionGate = new(1, 1);
    private IVaultSession? _current;
    private VaultAccess? _pendingAccess;
    private long _revocationVersion;

    public VaultSessionManager(IVaultService vaultService, SyncSchemaMigrationService? syncMigration = null)
    {
        _vaultService = vaultService ?? throw new ArgumentNullException(nameof(vaultService));
        _syncMigration = syncMigration;
    }

    public IVaultSession? Current => Volatile.Read(ref _current);

    public async Task<IVaultSession> UnlockAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default)
    {
        var revocationVersion = Volatile.Read(ref _revocationVersion);
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            ThrowIfRevocationRequested(revocationVersion);
            if (_current is not null) await LockCurrentAsync();
            var access = await _vaultService.OpenAsync(masterPassword, cancellationToken);
            Volatile.Write(ref _pendingAccess, access);
            VaultSession? session = null;
            try
            {
                ThrowIfRevocationRequested(revocationVersion);
                if (_syncMigration is not null)
                    await _syncMigration.EnsureAsync(cancellationToken).ConfigureAwait(false);
                ThrowIfRevocationRequested(revocationVersion);
                session = new VaultSession(access);
                Volatile.Write(ref _current, session);
                ThrowIfRevocationRequested(revocationVersion);
                return session;
            }
            catch
            {
                if (session is not null)
                    Interlocked.CompareExchange(ref _current, null, session);
                access.Dispose();
                throw;
            }
            finally { Interlocked.CompareExchange(ref _pendingAccess, null, access); }
        }
        finally { _transitionGate.Release(); }
    }

    public async Task LockAsync()
    {
        await _transitionGate.WaitAsync();
        try { await LockCurrentAsync(); }
        finally { _transitionGate.Release(); }
    }

    public async Task LockAsync(IVaultSession expectedSession)
    {
        ArgumentNullException.ThrowIfNull(expectedSession);
        await _transitionGate.WaitAsync();
        try
        {
            if (ReferenceEquals(Volatile.Read(ref _current), expectedSession))
                await LockCurrentAsync();
        }
        finally { _transitionGate.Release(); }
    }

    /// <summary>
    /// The emergency entry point. It does not take the transition gate: it revokes both the
    /// published session and an access opened by an unlock still running its migration. The
    /// version also makes that unlock discard its result if publication races this request.
    /// It does not clear <see cref="Current"/>, so the ordinary lock/dispose path still runs
    /// later and tears the session down properly.
    /// </summary>
    public void RevokeCurrent()
    {
        Interlocked.Increment(ref _revocationVersion);
        Volatile.Read(ref _current)?.Revoke();
        Volatile.Read(ref _pendingAccess)?.Revoke();
    }

    public async ValueTask DisposeAsync()
    {
        await LockAsync();
        _transitionGate.Dispose();
    }

    private async Task LockCurrentAsync()
    {
        var current = Interlocked.Exchange(ref _current, null);
        if (current is not null) await current.DisposeAsync();
    }

    private void ThrowIfRevocationRequested(long version)
    {
        if (Volatile.Read(ref _revocationVersion) != version)
            throw new VaultLockedException();
    }
}
