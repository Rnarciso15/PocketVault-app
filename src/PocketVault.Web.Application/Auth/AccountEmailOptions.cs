// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public sealed class AccountEmailOptions
{
    public const int DefaultResetTokenLifetimeMinutes = 30;

    public AccountEmailOptions(int resetTokenLifetimeMinutes = DefaultResetTokenLifetimeMinutes)
    {
        if (resetTokenLifetimeMinutes is < 5 or > 30)
            throw new ArgumentOutOfRangeException(nameof(resetTokenLifetimeMinutes), "Password reset links must be valid for 5 to 30 minutes.");
        ResetTokenLifetime = TimeSpan.FromMinutes(resetTokenLifetimeMinutes);
    }

    public TimeSpan ResetTokenLifetime { get; }
}
