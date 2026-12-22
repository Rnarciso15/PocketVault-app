// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>One keyboard shortcut, as the window dispatches it and as the page shows it.</summary>
public sealed record ApplicationShortcut(ModifierKeys Modifiers, Key Key, string Gesture, string Action, string Availability)
{
    /// <summary>As teclas uma a uma, para desenhar cada uma na sua tecla.</summary>
    public IReadOnlyList<string> Keys => Gesture.Split(" + ");
}

/// <summary>
/// The shortcuts the window accepts, in one place.
/// </summary>
/// <remarks>
/// This list is both the dispatch table and the page's content on purpose. A shortcuts page
/// built from a second, hand-written list is a page that drifts: the day someone adds a key
/// and forgets the documentation, the page starts lying, and a page that lies about the
/// keyboard is worse than no page. <see cref="MainWindow.IsShortcut"/> reads this list, so a
/// shortcut cannot exist without appearing here.
///
/// It does not describe what each key does — that stays in
/// <see cref="MainWindow.ExecuteShortcutAsync"/>, which is the only place that should know.
/// </remarks>
public static class ShortcutCatalog
{
    public static IReadOnlyList<ApplicationShortcut> All { get; } =
    [
        new(ModifierKeys.Control, Key.L, "Ctrl + L",
            Loc.Get("Main_BloquearOCofre"),
            Loc.Get("ShortcutCatalog_SempreMesmoAMeioDe")),
        new(ModifierKeys.Control, Key.K, "Ctrl + K",
            Loc.Get("ShortcutCatalog_AbrirAPaletaDeComandos"),
            Loc.Get("ShortcutCatalog_PesquisaPalavrasPasseEExecuta")),
        new(ModifierKeys.Control, Key.F, "Ctrl + F",
            Loc.Get("ShortcutCatalog_SaltarParaAPesquisaO"),
            Loc.Get("ShortcutCatalog_NasPalavrasPasseNosFavoritos")),
        new(ModifierKeys.Control, Key.N, "Ctrl + N",
            Loc.Get("ShortcutCatalog_CriarUmaPalavraPasseNova"),
            Loc.Get("ShortcutCatalog_ComOCofreDesbloqueadoE")),
        new(ModifierKeys.Control, Key.Enter, "Ctrl + Enter",
            Loc.Get("ShortcutCatalog_GuardarAPalavraPasseEm"),
            Loc.Get("ShortcutCatalog_ComOEditorAberto")),
        new(ModifierKeys.Control, Key.S, "Ctrl + S",
            Loc.Get("ShortcutCatalog_GuardarOQueEstaEm"),
            Loc.Get("ShortcutCatalog_ComOEditorUmaNota")),
        new(ModifierKeys.Control, Key.G, "Ctrl + G",
            Loc.Get("ShortcutCatalog_AbrirOGeradorDePalavras"),
            Loc.Get("ShortcutCatalog_ComOCofreDesbloqueadoNao")),
        new(ModifierKeys.Control | ModifierKeys.Shift, Key.N, "Ctrl + Shift + N",
            Loc.Get("ShortcutCatalog_CriarUmaNotaNova"),
            Loc.Get("ShortcutCatalog_ComOCofreDesbloqueadoNao")),
        new(ModifierKeys.Control | ModifierKeys.Shift, Key.A, "Ctrl + Shift + A",
            Loc.Get("ShortcutCatalog_AdicionarUmDocumento"),
            Loc.Get("ShortcutCatalog_ComOCofreDesbloqueadoNao")),
        new(ModifierKeys.Control | ModifierKeys.Shift, Key.C, "Ctrl + Shift + C",
            Loc.Get("ShortcutCatalog_CopiarAPalavraPasseSelecionada"),
            Loc.Get("ShortcutCatalog_NoEditorENasLinhas")),
        new(ModifierKeys.None, Key.Escape, "Esc",
            Loc.Get("ShortcutCatalog_FecharOQueEstaAberto"),
            Loc.Get("ShortcutCatalog_FechaUmaListaPendenteDepois"))
    ];

    public static bool Matches(Key key, ModifierKeys modifiers)
    {
        foreach (var shortcut in All)
            if (shortcut.Key == key && shortcut.Modifiers == modifiers) return true;
        return false;
    }
}
