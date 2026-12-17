// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;

namespace PocketVault.Web.Application.Auth;

/// <summary>
/// RFC 6238 verification that also says which time step matched. The Core's Totp.Verify answers only
/// yes or no, and a server has to know the step to refuse a code it has already accepted.
/// </summary>
public static class TotpVerification
{
    public const int Digits = 6;
    public const int PeriodSeconds = 30;

    /// <summary>The counter of the time step, as RFC 6238 defines it.</summary>
    public static long StepOf(long unixSeconds) => (long)Math.Floor(unixSeconds / (double)PeriodSeconds);

    /// <summary>
    /// The step whose code equals <paramref name="code"/>, looking one step either side of now, or null.
    /// Every candidate is compared, in fixed time, whether or not an earlier one matched.
    /// </summary>
    public static long? FindMatchingStep(ReadOnlySpan<byte> secret, string? code, long unixSeconds)
    {
        var typed = Normalize(code);
        var expected = Encoding.ASCII.GetBytes(typed ?? new string('0', Digits));
        var now = StepOf(unixSeconds);
        long? matched = null;
        for (var offset = -1; offset <= 1; offset++)
        {
            var candidate = Totp.Compute(secret, (now + offset) * PeriodSeconds, TotpParameters.Default);
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), expected) && typed is not null)
                matched = now + offset;
        }
        return matched;
    }

    /// <summary>Six ASCII digits once spaces are dropped, otherwise null.</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 16) return null;
        var typed = code.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        return typed.Length == Digits && typed.All(character => character is >= '0' and <= '9') ? typed : null;
    }
}
