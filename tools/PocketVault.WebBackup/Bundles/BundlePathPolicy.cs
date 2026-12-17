// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.WebBackup.Bundles;

public static class BundlePathPolicy
{
    public static string Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || path.Length > 512
            || path.Contains('\\')
            || path.Contains(':')
            || path.Contains('\0')
            || path.StartsWith("/", StringComparison.Ordinal)
            || path.EndsWith("/", StringComparison.Ordinal))
            throw new InvalidDataException("The bundle contains an unsafe path.");

        var segments = path.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."
            || segment.EndsWith(' ') || segment.EndsWith('.') || IsWindowsDeviceName(segment)))
            throw new InvalidDataException("The bundle contains an unsafe path.");

        return string.Join('/', segments);
    }

    private static bool IsWindowsDeviceName(string segment)
    {
        var name = segment.Split('.')[0];
        return name.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || name.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && name[3] is >= '1' and <= '9';
    }
}
