// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Onboarding;

namespace PocketVault.Infrastructure.Onboarding;

/// <summary>
/// O estado do assistente num JSON mínimo em <c>%LOCALAPPDATA%\PocketVault\config</c> (caminho vindo de
/// <c>AppDataVaultPaths</c> na raiz de composição). Local ao dispositivo; nunca no Registry nem no cofre.
/// </summary>
public sealed class JsonOnboardingStateFile(string path) : IOnboardingStateStore
{
    private const long MaximumBytes = 1024;
    private readonly string _path = string.IsNullOrWhiteSpace(path) ? throw new ArgumentException("Caminho em falta.", nameof(path)) : path;

    public OnboardingOutcome Load()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length > MaximumBytes) return OnboardingOutcome.Pending;
            var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path));
            return stored?.Outcome is "completed" ? OnboardingOutcome.Completed
                : stored?.Outcome is "skipped" ? OnboardingOutcome.Skipped
                : OnboardingOutcome.Pending;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return OnboardingOutcome.Pending;
        }
    }

    public void Save(OnboardingOutcome outcome)
    {
        var text = outcome switch { OnboardingOutcome.Completed => "completed", OnboardingOutcome.Skipped => "skipped", _ => "pending" };
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Stored { Outcome = text }));
        File.Move(temporary, _path, overwrite: true);
    }

    private sealed class Stored
    {
        public string? Outcome { get; set; }
    }
}
