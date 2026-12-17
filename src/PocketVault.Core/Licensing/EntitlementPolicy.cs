// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;

namespace PocketVault.Core.Licensing;

/// <summary>Avalia direitos sem I/O, estado mutável ou acesso a dados/chaves do cofre.</summary>
public sealed class EntitlementPolicy
{
    private static readonly TimeSpan RecoveryWindow = TimeSpan.FromDays(30);
    private readonly IClock _clock;

    public EntitlementPolicy(IClock clock) => _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public EntitlementDecision Evaluate(EntitlementState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Evaluate(state, _clock.UtcNow);
    }

    public EntitlementDecision Evaluate(EntitlementState state, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(state);
        var now = nowUtc.ToUniversalTime();
        var period = state.CloudSubscription;
        var active = period is not null && now >= period.StartsAtUtc && now < period.EndsAtUtc;
        // Diferença de instantes evita overflow ao adicionar 30 dias perto de DateTimeOffset.MaxValue.
        var recovery = period is not null && now >= period.EndsAtUtc && now - period.EndsAtUtc < RecoveryWindow;

        return new EntitlementDecision(state.LocalPremiumLifetime, active,
            active ? state.CloudStorageQuota : 0, recovery, now);
    }
}
