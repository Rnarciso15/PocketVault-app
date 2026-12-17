// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

/// <summary>
/// Reads the website an entry points at. It lives in Core because both the session
/// projection, which picks a service icon offline, and CSV import, which uses the host
/// as half of its duplicate key, have to agree on what "the same site" means. Two
/// copies of this rule could drift apart and silently change which entries are treated
/// as duplicates.
/// </summary>
public static class WebsiteAddress
{
    /// <summary>The host alone, never the path or query, and only for http(s) addresses.</summary>
    public static string? Host(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host
            : null;
}
