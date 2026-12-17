// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Licensing;

/// <summary>Período autorizado pelo licenciamento: início inclusivo e fim exclusivo, em UTC.</summary>
public sealed record CloudSubscriptionPeriod
{
    public CloudSubscriptionPeriod(DateTimeOffset startsAtUtc, DateTimeOffset endsAtUtc)
    {
        if (endsAtUtc <= startsAtUtc)
            throw new ArgumentOutOfRangeException(nameof(endsAtUtc), "The subscription period must have a positive duration.");

        StartsAtUtc = startsAtUtc.ToUniversalTime();
        EndsAtUtc = endsAtUtc.ToUniversalTime();
    }

    public DateTimeOffset StartsAtUtc { get; }
    public DateTimeOffset EndsAtUtc { get; }
}
