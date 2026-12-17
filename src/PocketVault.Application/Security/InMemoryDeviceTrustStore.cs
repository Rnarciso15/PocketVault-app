// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Security;

public sealed class InMemoryDeviceTrustStore
{
    private readonly object _sync = new();
    private readonly Guid _processNonce = Guid.NewGuid();
    private DeviceTrustGrant? _grant;

    public bool IsTrusted(Guid vaultId, DateTimeOffset now)
    {
        lock (_sync)
        {
            if (_grant is null || !_grant.IsValid(vaultId, _processNonce, now))
            {
                _grant = null;
                return false;
            }
            return true;
        }
    }

    public void Grant(Guid vaultId, DateTimeOffset now, TimeSpan lifetime)
    {
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromHours(5)) throw new ArgumentOutOfRangeException(nameof(lifetime));
        lock (_sync) _grant = new DeviceTrustGrant(vaultId, now, now + lifetime, _processNonce);
    }

    public void Revoke()
    {
        lock (_sync) _grant = null;
    }
}
