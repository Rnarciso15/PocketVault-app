// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Security;

/// <summary>UI-independent policy; callers report activity and periodically evaluate it.</summary>
public sealed class AutoLockController
{
    private readonly IVaultSessionManager _sessions;
    private readonly IClock _clock;
    private readonly object _sync = new();
    private AutoLockSettings _settings;
    private DateTimeOffset _lastActivity;

    public AutoLockController(IVaultSessionManager sessions, IClock clock, AutoLockSettings? settings = null)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? new AutoLockSettings();
        _settings.Validate();
        _lastActivity = _clock.UtcNow;
    }

    public AutoLockSettings Settings
    {
        get { lock (_sync) return _settings; }
    }

    public void Configure(AutoLockSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        lock (_sync)
        {
            _settings = settings;
            _lastActivity = _clock.UtcNow;
        }
    }

    public void NotifyActivity()
    {
        if (_sessions.Current is null) return;
        lock (_sync) _lastActivity = _clock.UtcNow;
    }

    public async Task NotifyMinimizedAsync(CancellationToken cancellationToken = default)
    {
        var session = _sessions.Current;
        var lockOnMinimize = Settings.LockOnMinimize;
        cancellationToken.ThrowIfCancellationRequested();
        if (lockOnMinimize && session is not null) await _sessions.LockAsync(session);
    }

    public async Task EvaluateAsync(CancellationToken cancellationToken = default)
    {
        var session = _sessions.Current;
        if (session is null) return;
        DateTimeOffset lastActivity;
        AutoLockSettings settings;
        lock (_sync)
        {
            lastActivity = _lastActivity;
            settings = _settings;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (_clock.UtcNow - lastActivity >= settings.Timeout)
            await _sessions.LockAsync(session);
    }
}
