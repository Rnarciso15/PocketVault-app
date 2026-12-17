// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Presentation;

/// <summary>What to draw for one entry: a brand glyph when one exists, otherwise a monogram.</summary>
/// <param name="Initial">One or two characters shown when there is no glyph.</param>
/// <param name="Background">Chip fill, as a hex colour.</param>
/// <param name="Foreground">Initial colour, chosen for contrast against <paramref name="Background"/>.</param>
/// <param name="IsKnownBrand">True when the host matched the registry, for tests and diagnostics.</param>
public sealed record ServiceIconVisual(string Initial, string Background, string Foreground, bool IsKnownBrand, string? ImageResource = null);

/// <summary>
/// Resolve localmente o ícone de uma entrada. O PocketVault não obtém favicons:
/// cada pedido revelaria a terceiros os serviços onde o utilizador tem contas.
/// </summary>
public static partial class ServiceIcon
{
    public static ServiceIconVisual Resolve(string? entryName, string? hostOrUrl)
    {
        var host = NormaliseHost(hostOrUrl);
        var initial = InitialFrom(entryName, host);

        if (host is not null && MatchBrand(host) is { } brand)
            return new ServiceIconVisual(initial, brand.Colour, brand.Foreground, true, brand.Image);

        var seed = host ?? entryName?.Trim().ToLowerInvariant();
        var background = MonogramPalette[(int)(StableHash(seed) % (uint)MonogramPalette.Length)];
        return new ServiceIconVisual(initial, background, MonogramForeground, false);
    }

    /// <summary>Accepts a bare host or a full URL, because the list carries one and the editor the other.</summary>
    public static string? NormaliseHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var candidate = value.Trim();
        if (candidate.Any(char.IsControl)) return null;
        if (!candidate.Contains("://", StringComparison.Ordinal)) candidate = "https://" + candidate;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.UserInfo) || uri.HostNameType == UriHostNameType.Unknown) return null;
        try
        {
            var host = uri.IdnHost.ToLowerInvariant().TrimEnd('.');
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            return host.Contains('.', StringComparison.Ordinal) ? host : null;
        }
        catch (UriFormatException) { return null; }
    }

    /// <summary>Suffix match, so <c>accounts.google.com</c> resolves like <c>google.com</c>.</summary>
    private static (string Colour, string? Image, string Foreground)? MatchBrand(string host)
    {
        (string Colour, string? Image, string Foreground)? best = null;
        var bestLength = 0;
        foreach (var (brandHost, colour, image, foreground, imageHosts) in Brands)
        {
            var matches = host.Equals(brandHost, StringComparison.Ordinal) || host.EndsWith("." + brandHost, StringComparison.Ordinal);
            // Longest match wins so portaldasfinancas.gov.pt beats the generic gov.pt.
            if (matches && brandHost.Length > bestLength) { best = (colour, host == brandHost || imageHosts.Contains(host, StringComparer.Ordinal) ? image : null, foreground); bestLength = brandHost.Length; }
        }
        return best;
    }

    /// <summary>
    /// The initial comes from the name the user typed, not the domain: they recognise
    /// "GitHub", and a domain would also need the public suffix list to avoid taking
    /// "C" from google.co.uk.
    /// </summary>
    private static string InitialFrom(string? entryName, string? host)
    {
        var source = string.IsNullOrWhiteSpace(entryName) ? host : entryName;
        if (string.IsNullOrWhiteSpace(source)) return "?";
        foreach (var character in source.Trim())
            if (char.IsLetterOrDigit(character))
                return char.ToUpperInvariant(character).ToString();
        return "?";
    }

    /// <summary>FNV-1a: string.GetHashCode is randomised per process, so the colour would change every launch.</summary>
    public static uint StableHash(string? value)
    {
        if (value is null) return 0;
        var hash = 2166136261u;
        foreach (var character in value)
        {
            hash ^= character;
            hash *= 16777619u;
        }
        return hash;
    }
}
