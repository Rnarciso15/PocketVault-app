// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Privacy;

namespace PocketVault.Infrastructure.Privacy;

/// <summary>
/// A escolha «esconder em partilhas de ecrã» num JSON mínimo em <c>%LOCALAPPDATA%\PocketVault\config</c> (caminho vindo de
/// <c>AppDataVaultPaths</c> na raiz de composição). Local ao dispositivo; nunca no Registry nem no cofre, e sem dados
/// do utilizador: só um booleano.
/// </summary>
public sealed class JsonScreenShareProtectionFile(string path) : IScreenShareProtectionStore
{
    private const long MaximumBytes = 1024;
    private readonly string _path = string.IsNullOrWhiteSpace(path) ? throw new ArgumentException("Caminho em falta.", nameof(path)) : path;

    public bool Load()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length > MaximumBytes) return false;
            return JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path))?.Enabled == true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public void Save(bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Stored { Enabled = enabled }));
        File.Move(temporary, _path, overwrite: true);
    }

    private sealed class Stored
    {
        public bool Enabled { get; set; }
    }
}
