// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace PocketVault.Core.Cryptography;

public enum TotpAlgorithm { Sha1 = 1, Sha256 = 2, Sha512 = 3 }

/// <summary>
/// Shape of a TOTP code, as RFC 6238 allows it to vary.
/// </summary>
/// <remarks>
/// The defaults are what authenticator apps assume when a URI omits them: SHA-1, six digits, thirty seconds.
/// </remarks>
public sealed record TotpParameters(TotpAlgorithm Algorithm = TotpAlgorithm.Sha1, int Digits = 6, int PeriodSeconds = 30)
{
    public static TotpParameters Default { get; } = new();

    public void Validate()
    {
        if (!Enum.IsDefined(Algorithm)) throw new ArgumentOutOfRangeException(nameof(Algorithm));
        // Six or eight: what every authenticator agrees on and the RFC vectors cover.
        if (Digits is not (6 or 8)) throw new ArgumentOutOfRangeException(nameof(Digits));
        if (PeriodSeconds is < 15 or > 300) throw new ArgumentOutOfRangeException(nameof(PeriodSeconds));
    }
}

/// <summary>
/// RFC 6238 time-based one-time passwords, implemented over the platform HMAC.
/// </summary>
/// <remarks>
/// An <b>application control</b>, not vault protection: the secret is read only after the master
/// password has opened the vault, so it does nothing against an offline attack on the files (ADR-0011).
/// </remarks>
public static class Totp
{
    private static readonly int[] Modulo = [0, 0, 0, 0, 0, 0, 1_000_000, 0, 100_000_000];

    public static string Compute(ReadOnlySpan<byte> secret, long unixSeconds, TotpParameters? parameters = null)
    {
        var shape = parameters ?? TotpParameters.Default;
        shape.Validate();
        if (secret.Length == 0) throw new ArgumentException("A TOTP secret is required.", nameof(secret));

        // Floor (not truncate) so a negative time does not round the wrong way.
        var counter = (long)Math.Floor(unixSeconds / (double)shape.PeriodSeconds);
        Span<byte> message = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(message, counter);

        Span<byte> hash = stackalloc byte[64];
        var written = shape.Algorithm switch
        {
            TotpAlgorithm.Sha256 => HMACSHA256.HashData(secret, message, hash),
            TotpAlgorithm.Sha512 => HMACSHA512.HashData(secret, message, hash),
            _ => HMACSHA1.HashData(secret, message, hash)
        };

        // Dynamic truncation, RFC 4226 section 5.3.
        var offset = hash[written - 1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % Modulo[shape.Digits]).ToString().PadLeft(shape.Digits, '0');
    }

    /// <summary>
    /// Accepts a code for the current step and one step either side.
    /// </summary>
    /// <remarks>
    /// One step each way absorbs clock drift; widening it widens the attacker's window.
    /// The comparison is fixed-time so timing cannot leak which prefix matched.
    /// </remarks>
    public static bool Verify(ReadOnlySpan<byte> secret, string? code, long unixSeconds, TotpParameters? parameters = null, int stepTolerance = 1)
    {
        var shape = parameters ?? TotpParameters.Default;
        shape.Validate();
        if (stepTolerance is < 0 or > 10) throw new ArgumentOutOfRangeException(nameof(stepTolerance));
        if (string.IsNullOrWhiteSpace(code)) return false;

        var typed = code.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (typed.Length != shape.Digits) return false;
        foreach (var character in typed) if (character is < '0' or > '9') return false;

        var accepted = false;
        for (var step = -stepTolerance; step <= stepTolerance; step++)
        {
            var candidate = Compute(secret, unixSeconds + (long)step * shape.PeriodSeconds, shape);
            // No early exit: every step costs the same whether or not an earlier one matched.
            accepted |= CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(candidate), System.Text.Encoding.ASCII.GetBytes(typed));
        }
        return accepted;
    }
}
