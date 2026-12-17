// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.BrowserIntegration;

/// <summary>Filtra origens de browser; não autentica processos locais.</summary>
public static class BrowserExtensionOrigin
{
    private const string Prefix = "chrome-extension://";

    public static bool IsAllowed(string? origin, IReadOnlyCollection<string> allowedExtensionIds)
    {
        ArgumentNullException.ThrowIfNull(allowedExtensionIds);
        if (origin is null || !origin.StartsWith(Prefix, StringComparison.Ordinal) ||
            origin.Length != Prefix.Length + 32)
            return false;

        var id = origin.AsSpan(Prefix.Length);
        foreach (var character in id)
            if (character is < 'a' or > 'p') return false;

        foreach (var allowed in allowedExtensionIds)
            if (id.SequenceEqual(allowed.AsSpan())) return true;
        return false;
    }
}
