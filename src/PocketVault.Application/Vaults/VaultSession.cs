// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Owns the decrypted VEK for one unlock period. Lock cancels work before waiting
/// for the single operation gate and disposing the owned buffer.
/// </summary>
public sealed class VaultSession : IVaultSession
{
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly CancellationTokenSource _locked = new();
    private VaultAccess? _access;
    private int _state; // 0 unlocked, 1 locking/locked
    private int _drained;
    private int _disposed;

    internal VaultSession(VaultAccess access)
    {
        _access = access ?? throw new ArgumentNullException(nameof(access));
        SessionId = Guid.NewGuid();
    }

    public Guid SessionId { get; }
    public bool IsUnlocked => Volatile.Read(ref _state) == 0;
    public CancellationToken CancellationToken => _locked.Token;

    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) =>
        RunWithAccessAsync((_, token) => operation(token), cancellationToken);

    public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
        RunWithAccessAsync(async (_, token) => { await operation(token); return true; }, cancellationToken);

    internal async Task<T> RunWithAccessAsync<T>(Func<VaultAccess, CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ThrowIfLocked();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _locked.Token);
        await _operationGate.WaitAsync(linked.Token);
        try
        {
            ThrowIfLocked();
            var access = _access ?? throw new VaultLockedException();
            var result = await Task.Run(() => operation(access, linked.Token), linked.Token).ConfigureAwait(false);
            ThrowIfLocked(); // A result from a revoked session must never reach a caller.
            return result;
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>
    /// Revocation, in the only order that is safe.
    /// </summary>
    /// <remarks>
    /// The state flag first (nothing admitted afterwards believes the session is usable), the key
    /// zeroed second, before any await, gate or callback. Cancellation comes last on purpose:
    /// <see cref="CancellationTokenSource.Cancel()"/> runs callbacks inline, so a slow or throwing
    /// callback would otherwise delay the zeroing.
    ///
    /// The operation gate is deliberately not taken: swapping the buffer is atomic and idempotent,
    /// and an operation holding the gate must never keep the key alive.
    /// </remarks>
    public void Revoke()
    {
        Volatile.Write(ref _state, 1);
        Interlocked.Exchange(ref _access, null)?.Revoke();
        try { _locked.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (AggregateException) { }
    }

    /// <summary>
    /// Revoga e espera que o que já estava a correr acabe.
    /// </summary>
    /// <remarks>
    /// A revogação é imediata; este método garante que, ao devolver, nenhuma operação está a meio.
    /// <b>Idempotente</b>: depois de drenado, o portão não volta a ser tocado (evita corrida entre
    /// <c>LockAsync</c> e <c>DisposeAsync</c> sobre o semáforo).
    /// </remarks>
    public async Task LockAsync()
    {
        Revoke();
        if (Volatile.Read(ref _drained) != 0) return;
        try
        {
            await _operationGate.WaitAsync();
            try { Volatile.Write(ref _drained, 1); }
            finally { _operationGate.Release(); }
        }
        // O `Dispose` ganhou a corrida: já não há nada para drenar.
        catch (ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await LockAsync();
        _locked.Dispose();
        _operationGate.Dispose();
    }

    private void ThrowIfLocked()
    {
        if (!IsUnlocked || _locked.IsCancellationRequested)
            throw new VaultLockedException();
    }
}
