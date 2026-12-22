// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Presentation;

/// <summary>
/// Proteção contra partilhas e gravações de ecrã: está sempre ativa (quem vê a partilha só vê uma janela preta) e já não
/// é uma opção das Definições. Aplica-se às janelas já abertas e às futuras.
/// </summary>
public sealed class ScreenShareViewModel : ObservableViewModel
{
    /// <summary>Sempre verdadeiro: não há opção para desligar a proteção.</summary>
    public bool IsHidden => true;

    /// <summary>Ativa a proteção no arranque. Única exceção: um perfil de teste descartável (POCKETVAULT_TEST_PROFILE_ROOT, que só aceita pastas GUID no diretório temporário), para as capturas de documentação.</summary>
    public void ApplyStored() => ScreenCaptureProtection.SetEnabled(string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TestProfileVariable)));

    internal const string TestProfileVariable = "POCKETVAULT_TEST_PROFILE_ROOT";
}
