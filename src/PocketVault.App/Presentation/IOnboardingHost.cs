// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;

namespace PocketVault.App.Presentation;

/// <summary>
/// O que o tutorial inicial precisa da aplicação: os tempos de segurança atuais e como os guardar, e abrir os fluxos
/// que já existem (Segurança, Cópias de segurança, ajuda da extensão). Nada aqui toca no cofre.
/// </summary>
public interface IOnboardingHost
{
    int AutoLockMinutes { get; }
    int ClipboardSeconds { get; }
    IReadOnlyList<int> AllowedMinutes { get; }
    IReadOnlyList<int> AllowedClipboardSeconds { get; }

    /// <summary>Guarda os dois tempos como em Definições › Segurança. Devolve falso se não ficaram guardados.</summary>
    Task<bool> ApplyTimingsAsync(int minutes, int clipboardSeconds, CancellationToken cancellationToken);

    /// <summary>Abre uma página da aplicação («Segurança», «Backups»).</summary>
    void Navigate(string page);

    /// <summary>Abre o guia público com a instalação da extensão, no endereço do servidor configurado.</summary>
    void OpenExtensionHelp();
}

/// <summary>O anfitrião real: as definições de Segurança do shell, a navegação e o lançador de endereços.</summary>
public sealed class ShellOnboardingHost(SecurityViewModel security, Action<string> navigate, Action openExtensionHelp) : IOnboardingHost
{
    public int AutoLockMinutes => security.Minutes;
    public int ClipboardSeconds => security.ClipboardClearAfterSeconds;
    public IReadOnlyList<int> AllowedMinutes => security.AllowedMinutes;
    public IReadOnlyList<int> AllowedClipboardSeconds => security.AllowedClipboardSeconds;

    public async Task<bool> ApplyTimingsAsync(int minutes, int clipboardSeconds, CancellationToken cancellationToken)
    {
        // O mesmo caminho das Definições: valida, guarda no cofre e só depois configura o bloqueio. Se falhar, os
        // controlos regressam aos últimos valores guardados, e é isso que se compara no fim.
        security.SelectedMinutes = minutes;
        security.SelectedClipboardSeconds = clipboardSeconds;
        await security.WhenSettingsSavedAsync().WaitAsync(cancellationToken).ConfigureAwait(true);
        return security.Minutes == minutes && security.ClipboardClearAfterSeconds == clipboardSeconds;
    }

    public void Navigate(string page) => navigate(page);
    public void OpenExtensionHelp() => openExtensionHelp();
}
