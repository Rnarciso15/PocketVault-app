// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
#if POCKETVAULT_PORTABLE
using PocketVault.Application.Accounts;

namespace PocketVault.Infrastructure.Accounts;

/// <summary>
/// Canal Portable (ADR-0104): sem DPAPI e sem token no disco. A credencial da conta vive só em memória e perde-se ao fechar;
/// o ID de dispositivo é novo em cada execução. Nunca grava nada, nem em claro.
/// </summary>
public sealed class MemoryDesktopAccountCredentialStore : IDesktopAccountCredentialStore
{
    private readonly object _gate = new();
    private Guid _deviceId;
    private DesktopAccountCredential? _credential;

    public Task<Guid> GetOrCreateDeviceIdAsync(CancellationToken cancellationToken)
    {
        lock (_gate) { if (_deviceId == Guid.Empty) _deviceId = Guid.NewGuid(); return Task.FromResult(_deviceId); }
    }

    public Task<DesktopAccountCredential?> LoadAsync(CancellationToken cancellationToken)
    {
        lock (_gate) return Task.FromResult(_credential);
    }

    public Task SaveAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        lock (_gate) _credential = credential;
        return Task.CompletedTask;
    }

    public Task ClearCredentialAsync(CancellationToken cancellationToken)
    {
        lock (_gate) _credential = null;
        return Task.CompletedTask;
    }
}

public sealed class MemoryDesktopActivationStore : IDesktopActivationStore
{
    private readonly object _gate = new();
    private DesktopActivationRecord? _record;

    public Task<DesktopActivationRecord?> LoadAsync(CancellationToken cancellationToken)
    {
        lock (_gate) return Task.FromResult(_record);
    }

    public Task SaveAsync(DesktopActivationRecord record, CancellationToken cancellationToken)
    {
        lock (_gate) _record = record;
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        lock (_gate) _record = null;
        return Task.CompletedTask;
    }
}
#endif
