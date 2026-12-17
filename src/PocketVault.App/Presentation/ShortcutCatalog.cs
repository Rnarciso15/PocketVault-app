// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;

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
            "Bloquear o cofre",
            "Sempre, mesmo a meio de uma edição."),
        new(ModifierKeys.Control, Key.K, "Ctrl + K",
            "Abrir a paleta de comandos",
            "Pesquisa palavras-passe e executa ações só com o teclado; nas Notas, Ctrl + K continua a ser «Ligação»."),
        new(ModifierKeys.Control, Key.F, "Ctrl + F",
            "Saltar para a pesquisa (o atalho de sempre)",
            "Nas Palavras-passe, nos Favoritos e nas Pastas."),
        new(ModifierKeys.Control, Key.N, "Ctrl + N",
            "Criar uma palavra-passe nova",
            "Com o cofre desbloqueado e sem operação a decorrer."),
        new(ModifierKeys.Control, Key.Enter, "Ctrl + Enter",
            "Guardar a palavra-passe em edição",
            "Com o editor aberto."),
        new(ModifierKeys.Control, Key.S, "Ctrl + S",
            "Guardar o que está em edição (palavra-passe, nota ou detalhes de um documento)",
            "Com o editor, uma nota ou a edição de um documento abertos."),
        new(ModifierKeys.Control, Key.G, "Ctrl + G",
            "Abrir o gerador de palavras-passe",
            "Com o cofre desbloqueado; não atua com o foco num campo de texto nem nas notas."),
        new(ModifierKeys.Control | ModifierKeys.Shift, Key.N, "Ctrl + Shift + N",
            "Criar uma nota nova",
            "Com o cofre desbloqueado; não atua com o foco num campo de texto nem nas notas."),
        new(ModifierKeys.Control | ModifierKeys.Shift, Key.A, "Ctrl + Shift + A",
            "Adicionar um documento",
            "Com o cofre desbloqueado; não atua com o foco num campo de texto nem nas notas."),
        new(ModifierKeys.Control | ModifierKeys.Shift, Key.C, "Ctrl + Shift + C",
            "Copiar a palavra-passe selecionada",
            "No editor e nas linhas das Palavras-passe."),
        new(ModifierKeys.None, Key.Escape, "Esc",
            "Fechar o que está aberto",
            "Fecha uma lista pendente, depois o segundo fator, depois o editor ou a edição de um documento.")
    ];

    public static bool Matches(Key key, ModifierKeys modifiers)
    {
        foreach (var shortcut in All)
            if (shortcut.Key == key && shortcut.Modifiers == modifiers) return true;
        return false;
    }
}
