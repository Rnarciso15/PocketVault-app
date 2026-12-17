// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

namespace PocketVault.Web.Application.Auth;

/// <summary>Valida o código temporário que autoriza apenas o primeiro Owner.</summary>
public static class OwnerBootstrapCodeValidator
{
    public static bool Matches(string? configuredCode, string? submittedCode, string? expiresUtc, DateTimeOffset now)
    {
        if (!IsCanonical(configuredCode) || !IsCanonical(submittedCode)
            || !DateTimeOffset.TryParseExact(expiresUtc, "O", CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var expiry)
            || expiry.Offset != TimeSpan.Zero || expiry <= now) return false;
        var expected = Encoding.ASCII.GetBytes(configuredCode!);
        var submitted = Encoding.ASCII.GetBytes(submittedCode!);
        try { return CryptographicOperations.FixedTimeEquals(expected, submitted); }
        finally
        {
            CryptographicOperations.ZeroMemory(expected);
            CryptographicOperations.ZeroMemory(submitted);
        }
    }

    private static bool IsCanonical(string? value) => value is { Length: 43 }
        && value.All(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
}
