// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PocketVault.Web.Components;

/// <summary>
/// The entry scripts Vite built into wwwroot/dist, read from its manifest.
/// </summary>
/// <remarks>
/// <para>The file names carry a content hash, so a browser never runs a stale module against a new one.</para>
/// <para>Only a plain <c>assets/name-hash.js</c> path is ever emitted: a path that went straight from a file into a
/// script tag would be one edit away from loading something else.</para>
/// <para>Production reads it once and fails closed without it, or when it names a built file that is not on disk: the
/// manifest lives in a hidden folder (<c>dist/.vite</c>) that copy and restore tools tend to skip, so a half-applied
/// deployment could pair one version's manifest with another's files and leave the page stuck on "A verificar a sessão…".
/// Refusing to start turns that into an outage the health check sees. Elsewhere a missing manifest is tolerated and a
/// changed one is read again, because <c>npm run watch</c> rebuilds under a running host.</para>
/// </remarks>
public sealed partial class ClientAssetManifest
{
    private readonly string _path;
    private readonly bool _production;
    private readonly ILogger<ClientAssetManifest> _logger;
    private readonly Lock _gate = new();
    private DateTime _loadedWriteTime;
    private IReadOnlyList<string> _scripts = [];
    private IReadOnlyList<string> _adminScripts = [];

    public ClientAssetManifest(IWebHostEnvironment environment, ILogger<ClientAssetManifest> logger)
    {
        _path = Path.Combine(environment.WebRootPath, "dist", ".vite", "manifest.json");
        _production = environment.IsProduction();
        _logger = logger;

        if (!File.Exists(_path))
        {
            if (_production) throw new InvalidOperationException("The PocketVault Web client has not been built.");
            _logger.LogWarning("The Web client has not been built; pages will render without their scripts. Run npm run build in src/PocketVault.Web.");
            return;
        }

        Load();
    }

    public IReadOnlyList<string> EntryScripts
        => ReadScripts(administrative: false);

    public IReadOnlyList<string> AdminEntryScripts
        => ReadScripts(administrative: true);

    private IReadOnlyList<string> ReadScripts(bool administrative = false)
    {
        if (!_production && File.Exists(_path) && File.GetLastWriteTimeUtc(_path) != _loadedWriteTime)
        {
            lock (_gate)
            {
                // Vite pode estar a escrever: manter o último manifesto completo neste pedido.
                try { if (File.GetLastWriteTimeUtc(_path) != _loadedWriteTime) Load(); }
                catch (Exception exception) when (exception is JsonException or IOException) { }
            }
        }

        return administrative ? _adminScripts : _scripts;
    }

    private void Load()
    {
        var writeTime = File.GetLastWriteTimeUtc(_path);
        using var document = JsonDocument.Parse(File.ReadAllText(_path));
        var scripts = new List<string>();
        var adminScripts = new List<string>();
        var referenced = new List<string>();
        foreach (var chunk in document.RootElement.EnumerateObject().OrderBy(chunk => chunk.Name, StringComparer.Ordinal))
        {
            if (_production) CollectBuiltFiles(chunk.Value, referenced);
            if (!chunk.Value.TryGetProperty("isEntry", out var isEntry) || isEntry.ValueKind != JsonValueKind.True) continue;
            var file = chunk.Value.GetProperty("file").GetString();
            if (file is null || !AssetPath().IsMatch(file))
                throw new InvalidOperationException("The PocketVault Web client manifest names an unexpected file.");
            if (chunk.Name == "entries/admin.js") adminScripts.Add("/dist/" + file);
            else scripts.Add("/dist/" + file);
        }

        if (_production)
        {
            RequireBuiltFilesOnDisk(referenced);
            if (adminScripts.Count != 1)
                throw new InvalidOperationException("The PocketVault administrative client has not been built.");
        }

        _scripts = scripts;
        _adminScripts = adminScripts;
        _loadedWriteTime = writeTime;
    }

    /// <summary>Every built file a chunk names: its own script, its stylesheets and its other assets.</summary>
    private static void CollectBuiltFiles(JsonElement chunk, List<string> into)
    {
        if (chunk.TryGetProperty("file", out var file) && file.GetString() is { } name) into.Add(name);
        foreach (var list in new[] { "css", "assets" })
        {
            if (!chunk.TryGetProperty(list, out var items) || items.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in items.EnumerateArray())
                if (item.GetString() is { } listed) into.Add(listed);
        }
    }

    private void RequireBuiltFilesOnDisk(IReadOnlyCollection<string> files)
    {
        var distribution = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(_path))!));
        var prefix = distribution.EndsWith(Path.DirectorySeparatorChar) ? distribution : distribution + Path.DirectorySeparatorChar;
        var missing = new List<string>();
        foreach (var file in files.Distinct(StringComparer.Ordinal))
        {
            var full = Path.GetFullPath(Path.Combine(distribution, file.Replace('/', Path.DirectorySeparatorChar)));
            if (Path.IsPathRooted(file) || !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The PocketVault Web client manifest names an unexpected file.");
            if (!File.Exists(full)) missing.Add(file);
        }

        if (missing.Count == 0) return;
        _logger.LogError("The Web client is incomplete: {Count} built file(s) named by dist/.vite/manifest.json are missing, e.g. {Examples}. " +
            "The manifest and dist/assets come from different builds; publish the whole client again.",
            missing.Count, string.Join(", ", missing.Take(3)));
        throw new InvalidOperationException("The PocketVault Web client is incomplete: its manifest names files that are not on disk.");
    }

    [GeneratedRegex("^assets/[A-Za-z0-9_-]+-[A-Za-z0-9_-]{8}\\.js$")]
    private static partial Regex AssetPath();
}
