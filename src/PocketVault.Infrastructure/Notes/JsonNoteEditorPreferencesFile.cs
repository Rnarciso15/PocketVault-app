// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Notes;
using PocketVault.Core.Notes;

namespace PocketVault.Infrastructure.Notes;

/// <summary>
/// As preferências do editor num ficheiro JSON pequeno em <c>%LOCALAPPDATA%\PocketVault\config</c>
/// (o caminho vem de <c>AppDataVaultPaths</c> na raiz de composição). Nada sensível; nunca no Registry.
/// </summary>
public sealed class JsonNoteEditorPreferencesFile(string path) : INoteEditorPreferencesStore
{
    private const long MaximumBytes = 4 * 1024;
    private readonly string _path = string.IsNullOrWhiteSpace(path) ? throw new ArgumentException("Caminho em falta.", nameof(path)) : path;

    public NoteEditorPreferences Load()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length > MaximumBytes) return new NoteEditorPreferences();
            var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path));
            return stored is null ? new NoteEditorPreferences() : new NoteEditorPreferences(stored.Zoom ?? 1.0, stored.SmartTypography ?? false).Normalized();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new NoteEditorPreferences();
        }
    }

    public void Save(NoteEditorPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var normalized = preferences.Normalized();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Stored { Zoom = normalized.Zoom, SmartTypography = normalized.SmartTypography }));
        File.Move(temporary, _path, overwrite: true);
    }

    private sealed class Stored
    {
        public double? Zoom { get; set; }
        public bool? SmartTypography { get; set; }
    }
}
