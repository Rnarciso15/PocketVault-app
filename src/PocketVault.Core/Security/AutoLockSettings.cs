// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Security;

/// <summary>
/// The security timings the user controls. Stored inside the vault since ADR-0014.
/// </summary>
/// <remarks>
/// <paramref name="ClipboardSeconds"/> arrived after the first vaults were written, so it is
/// positional-with-a-default on purpose: a vault saved before it existed has no such property
/// in its private metadata, and deserialising one yields the 30 seconds that were hard-coded
/// until now. Old vaults therefore keep behaving exactly as they did, without a migration.
/// </remarks>
public sealed record AutoLockSettings(int Minutes = 5, bool LockOnMinimize = false, int ClipboardSeconds = 30)
{
    private static readonly int[] AllowedMinutes = [1, 5, 15, 30];

    /// <summary>
    /// A closed list rather than a free number. The lower bound keeps the value long enough to
    /// paste into another window; the upper bound keeps a password from lingering because
    /// someone typed an extra zero. `ClipboardOwnershipService` refuses anything over five
    /// minutes anyway, so the two limits agree by construction.
    /// </summary>
    private static readonly int[] AllowedClipboardSeconds = [10, 20, 30, 60, 120];

    public TimeSpan Timeout => TimeSpan.FromMinutes(Minutes);
    public TimeSpan ClipboardLifetime => TimeSpan.FromSeconds(ClipboardSeconds);

    public void Validate()
    {
        if (!AllowedMinutes.Contains(Minutes))
            throw new ArgumentOutOfRangeException(nameof(Minutes), "Auto-lock must use an approved timeout.");
        if (!AllowedClipboardSeconds.Contains(ClipboardSeconds))
            throw new ArgumentOutOfRangeException(nameof(ClipboardSeconds), "The clipboard must use an approved lifetime.");
    }

    public static IReadOnlyList<int> ApprovedClipboardSeconds => AllowedClipboardSeconds;
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Um marcador monotónico para medir durações sem depender de ajustes do relógio civil.</summary>
    long GetTimestamp() => System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Mede a duração desde um marcador devolvido por <see cref="GetTimestamp"/>.</summary>
    TimeSpan GetElapsedTime(long timestamp) => System.Diagnostics.Stopwatch.GetElapsedTime(timestamp);
}
