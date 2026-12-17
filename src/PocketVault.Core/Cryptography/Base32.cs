// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Cryptography;

/// <summary>
/// RFC 4648 base32, which is how every authenticator application expects a TOTP secret.
/// </summary>
/// <remarks>
/// Padding is omitted on output and tolerated on input (as `otpauth` URIs do); decoding forgives case and spacing.
/// </remarks>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return string.Empty;
        var result = new System.Text.StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5) { result.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) result.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return result.ToString();
    }

    public static bool TryDecode(string? text, out byte[] data)
    {
        data = [];
        if (string.IsNullOrWhiteSpace(text)) return false;
        var bytes = new List<byte>(text.Length * 5 / 8 + 1);
        int buffer = 0, bits = 0;
        foreach (var character in text)
        {
            if (character is ' ' or '-' or '=') continue;
            var index = Alphabet.IndexOf(char.ToUpperInvariant(character));
            if (index < 0) return false;
            buffer = (buffer << 5) | index;
            bits += 5;
            if (bits < 8) continue;
            bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
            bits -= 8;
        }
        // Os bits que sobram têm de ser zero: de outro modo o texto não veio de um codificador válido e daria um segredo diferente.
        if (bits >= 5 || (buffer & ((1 << bits) - 1)) != 0) return false;
        if (bytes.Count == 0) return false;
        data = [.. bytes];
        return true;
    }
}
