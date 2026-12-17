// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;

namespace PocketVault.ClipboardGuard;

/// <summary>
/// Read once at startup from a plain JSON file next to the executable. There is nothing secret in
/// it — only a port and a list of page origins allowed to call this app — so it is never under
/// AppContext.BaseDirectory's vault-data rules; it holds no vault data at all.
/// </summary>
public sealed record GuardSettings(int Port, IReadOnlyList<string> AllowedOrigins)
{
    public const int DefaultPort = 51823;
    private const string FileName = "clipboardguard.settings.json";

    private static readonly JsonSerializerOptions DeserializeOptions = new() { PropertyNameCaseInsensitive = true };

    public static string DefaultPath() => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// Deliberately fails closed: a missing or broken settings file yields an empty allowlist, so
    /// nobody can reach /clear-recent-clipboard-history until the owner deliberately adds their
    /// Web site's origin. It never throws — a bad file must not crash the tray app.
    /// </summary>
    public static GuardSettings LoadOrDefault(string path)
    {
        if (!File.Exists(path)) return new GuardSettings(DefaultPort, []);
        try
        {
            var stored = JsonSerializer.Deserialize<StoredSettings>(File.ReadAllText(path), DeserializeOptions);
            return new GuardSettings(
                stored?.Port is > 0 ? stored.Port.Value : DefaultPort,
                stored?.AllowedOrigins ?? []);
        }
        catch (Exception)
        {
            return new GuardSettings(DefaultPort, []);
        }
    }

    private sealed class StoredSettings
    {
        public int? Port { get; set; }
        public string[]? AllowedOrigins { get; set; }
    }
}
