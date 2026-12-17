// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Core.Cryptography;

public sealed record PasswordGeneratorOptions(
    int Length = 20,
    bool Uppercase = true,
    bool Lowercase = true,
    bool Digits = true,
    bool Symbols = true,
    bool ExcludeAmbiguous = true);

public static class PasswordGenerator
{
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";
    private const string Symbols = "!@#$%^&*()-_=+[]{}:,.?";
    private const string Ambiguous = "Il1O0o";

    public static char[] Generate(PasswordGeneratorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Length is < 4 or > 256)
            throw new ArgumentOutOfRangeException(nameof(options.Length));

        var sets = new List<string>();
        if (options.Uppercase) sets.Add(Filter(Upper, options.ExcludeAmbiguous));
        if (options.Lowercase) sets.Add(Filter(Lower, options.ExcludeAmbiguous));
        if (options.Digits) sets.Add(Filter(Digits, options.ExcludeAmbiguous));
        if (options.Symbols) sets.Add(Symbols);
        if (sets.Count == 0)
            throw new ArgumentException("At least one character set must be selected.", nameof(options));
        if (options.Length < sets.Count)
            throw new ArgumentException("Password length is too short for the selected character sets.", nameof(options));

        var alphabet = string.Concat(sets);
        var result = new char[options.Length];
        var index = 0;
        foreach (var set in sets)
            result[index++] = set[RandomNumberGenerator.GetInt32(set.Length)];
        while (index < result.Length)
            result[index++] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];

        for (var i = result.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }
        return result;
    }

    private static string Filter(string source, bool excludeAmbiguous) =>
        excludeAmbiguous ? new string(source.Where(c => !Ambiguous.Contains(c)).ToArray()) : source;
}
