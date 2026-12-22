// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Localization;

namespace PocketVault.Infrastructure.Localization;

/// <summary>
/// O idioma da interface num JSON mínimo em <c>config\language.json</c>, sob a raiz de dados resolvida por
/// <c>AppDataVaultPaths</c> na raiz de composição. Local ao dispositivo; nunca no Registry nem no cofre, e sem dados do
/// utilizador: só um código da lista fechada.
/// </summary>
public sealed class JsonLanguagePreferenceFile(string path) : ILanguagePreferenceStore
{
    private const long MaximumBytes = 1024;
    private readonly string _path = string.IsNullOrWhiteSpace(path) ? throw new ArgumentException("Caminho em falta.", nameof(path)) : path;

    public string? Load()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length > MaximumBytes) return null;
            var code = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path))?.Language;
            return LanguageCodes.IsSupported(code) ? code : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(string languageCode)
    {
        if (!LanguageCodes.IsSupported(languageCode)) throw new ArgumentException("Idioma não suportado.", nameof(languageCode));
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Stored { Language = languageCode }));
        File.Move(temporary, _path, overwrite: true);
    }

    private sealed class Stored
    {
        public string? Language { get; set; }
    }
}
