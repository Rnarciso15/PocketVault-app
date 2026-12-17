// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;

namespace PocketVault.App.Presentation;

/// <summary>
/// Lembra, neste dispositivo, que um cofre NOVO ainda não concluiu o kit de recuperação, para que o
/// passo obrigatório regresse se a aplicação for fechada a meio. Não contém nenhum segredo nem
/// identifica o cofre: é só uma marca. Perdê-la nunca bloqueia o acesso (a marca só existe para
/// insistir), e o kit continua configurável em Definições → Segurança.
/// </summary>
public interface IRecoveryKitRequirementStore
{
    bool IsPending();
    void MarkPending();
    void Clear();
}

/// <summary>Marca em ficheiro vazio sob <c>%LOCALAPPDATA%\PocketVault\config</c> (caminho vindo de <c>AppDataVaultPaths</c>).</summary>
public sealed class FileRecoveryKitRequirementStore(string path) : IRecoveryKitRequirementStore
{
    private readonly string _path = string.IsNullOrWhiteSpace(path) ? throw new ArgumentException("Caminho em falta.", nameof(path)) : path;

    public bool IsPending()
    {
        try { return File.Exists(_path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void MarkPending()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllBytes(_path, []);
    }

    public void Clear()
    {
        try { File.Delete(_path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
