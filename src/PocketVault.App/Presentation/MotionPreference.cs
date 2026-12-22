// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Text.Json;

namespace PocketVault.App.Presentation;

/// <summary>Onde se guarda a opção «Reduzir animações» (local ao dispositivo; nunca no Registry nem no cofre).</summary>
public interface IMotionPreferenceStore
{
    /// <summary>A opção guardada, ou nulo se não existe ou não se consegue ler.</summary>
    bool? Load();

    void Save(bool reduceAnimations);
}

/// <summary>
/// A opção própria «Reduzir animações» num JSON mínimo em <c>config\motion.json</c>, sob a raiz de dados resolvida por
/// <c>AppDataVaultPaths</c> na raiz de composição (mesmo padrão do idioma). Só um booleano, sem dados do utilizador.
/// </summary>
public sealed class JsonMotionPreferenceFile(string path) : IMotionPreferenceStore
{
    private const long MaximumBytes = 1024;
    private readonly string _path = string.IsNullOrWhiteSpace(path) ? throw new ArgumentException("Caminho em falta.", nameof(path)) : path;

    public bool? Load()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length > MaximumBytes) return null;
            return JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path))?.ReduceAnimations;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(bool reduceAnimations)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Stored { ReduceAnimations = reduceAnimations }));
        File.Move(temporary, _path, overwrite: true);
    }

    private sealed class Stored
    {
        public bool? ReduceAnimations { get; set; }
    }
}
