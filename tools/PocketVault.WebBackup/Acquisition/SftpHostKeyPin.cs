// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.WebBackup.Acquisition;

public static class SftpHostKeyPin
{
    public static string Format(ReadOnlySpan<byte> hostKey) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(hostKey)).TrimEnd('=');

    public static bool Matches(ReadOnlySpan<byte> hostKey, string pinnedFingerprint)
    {
        if (hostKey.IsEmpty || !IsValid(pinnedFingerprint)) return false;
        var expected = pinnedFingerprint.StartsWith("SHA256:", StringComparison.Ordinal)
            ? pinnedFingerprint[7..]
            : string.Empty;
        var actual = Convert.ToBase64String(SHA256.HashData(hostKey)).TrimEnd('=');
        return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(actual),
            System.Text.Encoding.ASCII.GetBytes(expected));
    }

    public static bool IsValid(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("SHA256:", StringComparison.Ordinal)) return false;
        var encoded = value[7..];
        return encoded.Length == 43 && encoded.All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '/');
    }
}
