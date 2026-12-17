// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

public interface IVaultSession : IAsyncDisposable
{
    Guid SessionId { get; }
    bool IsUnlocked { get; }
    CancellationToken CancellationToken { get; }
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default);
    Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default);
    Task LockAsync();

    /// <summary>
    /// Invalidates the session and zeroes its key without waiting for anything. Unlike
    /// <see cref="LockAsync"/> it does not take the operation gate, so work already running
    /// cannot delay it; that work fails at the next revocation barrier instead.
    /// </summary>
    void Revoke();
}

public interface IVaultSessionManager : IAsyncDisposable
{
    IVaultSession? Current { get; }
    Task<IVaultSession> UnlockAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default);
    Task LockAsync();
    Task LockAsync(IVaultSession expectedSession);

    /// <summary>Revokes the current session, if any, without waiting on the transition gate.</summary>
    void RevokeCurrent();
}

public sealed class VaultLockedException : InvalidOperationException
{
    public VaultLockedException() : base("The vault is locked or the session has expired.") { }
}
