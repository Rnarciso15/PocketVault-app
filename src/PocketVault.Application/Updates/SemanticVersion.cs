// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Numerics;
using System.Text.RegularExpressions;

namespace PocketVault.Application.Updates;

/// <summary>Representa uma versão SemVer 2.0.0 sem perder precisão nos componentes numéricos.</summary>
public readonly record struct SemanticVersion : IComparable<SemanticVersion>
{
    private static readonly Regex Pattern = new(
        "^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*))?(?:\\+([0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*))?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private readonly string[] _prerelease;

    private SemanticVersion(BigInteger major, BigInteger minor, BigInteger patch, string[] prerelease, string? build)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        _prerelease = prerelease;
        Build = build;
    }

    public BigInteger Major { get; }
    public BigInteger Minor { get; }
    public BigInteger Patch { get; }
    public string? Build { get; }
    public bool IsPrerelease => _prerelease is { Length: > 0 };

    public static bool TryParse(string? value, out SemanticVersion version)
    {
        version = default;
        if (value is null) return false;
        Match match;
        try { match = Pattern.Match(value); }
        catch (RegexMatchTimeoutException) { return false; }   // entrada patológica de um manifesto: recusa em vez de ocupar o CPU
        if (!match.Success) return false;

        var prerelease = match.Groups[4].Success ? match.Groups[4].Value.Split('.') : [];
        if (prerelease.Any(identifier => IsNumeric(identifier) && identifier.Length > 1 && identifier[0] == '0')) return false;

        version = new SemanticVersion(
            BigInteger.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
            BigInteger.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
            BigInteger.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture),
            prerelease,
            match.Groups[5].Success ? match.Groups[5].Value : null);
        return true;
    }

    public static SemanticVersion Parse(string value) => TryParse(value, out var result)
        ? result
        : throw new FormatException("A versão não respeita SemVer 2.0.0.");

    public int CompareTo(SemanticVersion other)
    {
        var comparison = Major.CompareTo(other.Major);
        if (comparison != 0) return comparison;
        comparison = Minor.CompareTo(other.Minor);
        if (comparison != 0) return comparison;
        comparison = Patch.CompareTo(other.Patch);
        if (comparison != 0) return comparison;

        var left = _prerelease ?? [];
        var right = other._prerelease ?? [];
        if (left.Length == 0 || right.Length == 0)
            return left.Length == right.Length ? 0 : left.Length == 0 ? 1 : -1;

        for (var index = 0; index < Math.Min(left.Length, right.Length); index++)
        {
            var leftNumeric = IsNumeric(left[index]);
            var rightNumeric = IsNumeric(right[index]);
            if (leftNumeric && rightNumeric)
                comparison = BigInteger.Parse(left[index], System.Globalization.CultureInfo.InvariantCulture)
                    .CompareTo(BigInteger.Parse(right[index], System.Globalization.CultureInfo.InvariantCulture));
            else if (leftNumeric != rightNumeric)
                comparison = leftNumeric ? -1 : 1;
            else
                comparison = string.CompareOrdinal(left[index], right[index]);
            if (comparison != 0) return comparison;
        }

        return left.Length.CompareTo(right.Length);
    }

    private static bool IsNumeric(string value) => value.All(char.IsAsciiDigit);
}
