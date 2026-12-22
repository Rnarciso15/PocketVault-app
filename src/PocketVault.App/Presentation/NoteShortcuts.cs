// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Um atalho do editor de notas: a tecla, os modificadores, a ação e o texto para a dica.</summary>
public sealed record NoteShortcut(Key Key, ModifierKeys Modifiers, string Action, string Display);

/// <summary>Uma linha do mapa de atalhos (Ctrl+/): a combinação e o que faz.</summary>
public sealed record NoteShortcutEntry(string Gesture, string Description);

/// <summary>
/// Os atalhos de formatação do editor de notas, num sítio só. A página liga-os a <c>FormatCommand</c> em <c>NotesView.xaml</c>
/// e a vista de Markdown cru usa a mesma lista; um teste confirma que não divergem nem colidem com os da janela
/// (<see cref="ShortcutCatalog"/>). Os títulos usam Ctrl+Shift+1, 2 e 3 e não Ctrl+Alt+dígito: num teclado português AltGr
/// é Ctrl+Alt e AltGr+2 escreve «@». Ctrl+K colide com «Saltar para a pesquisa»; a janela deixa-o passar nas notas.
/// </summary>
public static class NoteShortcuts
{
    private const ModifierKeys Ctrl = ModifierKeys.Control;
    private const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

    public static IReadOnlyList<NoteShortcut> All { get; } =
    [
        new(Key.B, Ctrl, "bold", "Ctrl+B"),
        new(Key.I, Ctrl, "italic", "Ctrl+I"),
        new(Key.K, Ctrl, "link", "Ctrl+K"),
        new(Key.E, Ctrl, "inlinecode", "Ctrl+E"),
        new(Key.X, CtrlShift, "strike", "Ctrl+Shift+X"),
        new(Key.D1, CtrlShift, "h1", "Ctrl+Shift+1"),
        new(Key.D2, CtrlShift, "h2", "Ctrl+Shift+2"),
        new(Key.D3, CtrlShift, "h3", "Ctrl+Shift+3"),
        new(Key.D4, CtrlShift, "h4", "Ctrl+Shift+4"),
        new(Key.D5, CtrlShift, "h5", "Ctrl+Shift+5"),
        new(Key.D6, CtrlShift, "h6", "Ctrl+Shift+6"),
        new(Key.D7, CtrlShift, "numbered", "Ctrl+Shift+7"),
        new(Key.D8, CtrlShift, "bullet", "Ctrl+Shift+8"),
        new(Key.D9, CtrlShift, "task", "Ctrl+Shift+9"),
        new(Key.OemPeriod, CtrlShift, "quote", "Ctrl+Shift+."),
        new(Key.Q, CtrlShift, "quote", "Ctrl+Shift+Q"),
        new(Key.E, CtrlShift, "codeblock", "Ctrl+Shift+E"),
    ];

    /// <summary>
    /// Os atalhos de comando do editor, o <b>contrato comum com a Web</b> (<c>docs/markdown-editor-shortcuts-wpf-2026-11-11.md</c>).
    /// Tratam-se em <c>PreviewKeyDown</c> da página, porque dependem de onde está o foco. Alt+Shift é o único uso de Alt
/// (↑/↓ e M; não é AltGr); um teste garante que nenhum atalho usa Ctrl+Alt. Ctrl+/ no teclado português é a tecla «-»
    /// (<c>Key.OemMinus</c>), porque «/» é Shift+7 e Ctrl+Shift+7 é «lista numerada».
    /// </summary>
    public static IReadOnlyList<NoteShortcut> Commands { get; } =
    [
        new(Key.F, Ctrl, "find", "Ctrl+F"),
        new(Key.H, Ctrl, "replace", "Ctrl+H"),
        new(Key.F3, ModifierKeys.None, "find-next", "F3"),
        new(Key.F3, ModifierKeys.Shift, "find-previous", "Shift+F3"),
        new(Key.Up, ModifierKeys.Alt | ModifierKeys.Shift, "move-up", "Alt+Shift+↑"),
        new(Key.Down, ModifierKeys.Alt | ModifierKeys.Shift, "move-down", "Alt+Shift+↓"),
        new(Key.M, ModifierKeys.Alt | ModifierKeys.Shift, "raw", "Alt+Shift+M"),
        new(Key.D, CtrlShift, "duplicate", "Ctrl+Shift+D"),
        new(Key.OemQuestion, Ctrl, "shortcuts", "Ctrl+/"),
        new(Key.OemMinus, Ctrl, "shortcuts", "Ctrl+/"),
        new(Key.Divide, Ctrl, "shortcuts", "Ctrl+/"),
        new(Key.V, CtrlShift, "paste-plain", "Ctrl+Shift+V"),
        new(Key.Enter, Ctrl, "toggle-task", "Ctrl+Enter"),
        new(Key.Z, Ctrl, "undo", "Ctrl+Z"),
        new(Key.Y, Ctrl, "redo", "Ctrl+Y"),
        new(Key.Z, CtrlShift, "redo", "Ctrl+Shift+Z"),
    ];

    /// <summary>A ação de comando para uma tecla, ou <c>null</c>.</summary>
    public static string? CommandFor(Key key, ModifierKeys modifiers)
    {
        foreach (var shortcut in Commands)
            if (shortcut.Key == key && shortcut.Modifiers == modifiers) return shortcut.Action;
        return null;
    }

    /// <summary>
    /// O mapa de atalhos que Ctrl+/ mostra, com as mesmas linhas e palavras que o da Web
    /// (<c>Client/ui/markdown-shortcuts.js</c>); o que é só do Desktop não existe.
    /// </summary>
    public static IReadOnlyList<NoteShortcutEntry> Map { get; } =
    [
        new("Ctrl+B", Loc.Get("Notes_Negrito")),
        new("Ctrl+I", Loc.Get("Notes_Italico")),
        new("Ctrl+Shift+X", Loc.Get("Notes_Riscado")),
        new("Ctrl+E", Loc.Get("Notes_CodigoEmLinha")),
        new("Ctrl+K", Loc.Get("NoteShortcuts_InserirOuEditarLigacao")),
        new("Ctrl+Shift+1 a 6", Loc.Get("NoteShortcuts_Titulo1A6Texto")),
        new("Ctrl+Shift+7", Loc.Get("Notes_ListaNumerada")),
        new("Ctrl+Shift+8", Loc.Get("Notes_ListaComPontos")),
        new("Ctrl+Shift+9", Loc.Get("Notes_ListaDeTarefas")),
        new("Ctrl+Shift+.", Loc.Get("Notes_Citacao")),
        new("Ctrl+Enter", Loc.Get("NoteShortcuts_MarcarOuDesmarcarATarefa")),
        new("Tab / Shift+Tab", Loc.Get("NoteShortcuts_IndentarListaCelulaSeguinteAnterior")),
        new(Loc.Get("NoteShortcuts_EnterNumaTabela"), Loc.Get("NoteShortcuts_MesmaColunaNaLinhaSeguinte")),
        new("Ctrl+F", Loc.Get("Sharing_Procurar")),
        new("Ctrl+H", Loc.Get("Notes_Substituir")),
        new("F3", Loc.Get("Notes_OcorrenciaSeguinte")),
        new("Shift+F3", Loc.Get("Notes_OcorrenciaAnterior")),
        new("Alt+Shift+↑", Loc.Get("NoteShortcuts_MoverLinhaItemOuBloco")),
        new("Alt+Shift+↓", Loc.Get("NoteShortcuts_MoverLinhaItemOuBloco2")),
        new("Ctrl+Shift+D", Loc.Get("NoteShortcuts_DuplicarLinha")),
        new("Ctrl+Shift+V", Loc.Get("NoteShortcuts_ColarComoTextoSimples")),
        new("Ctrl+Z / Ctrl+Y", Loc.Get("NoteShortcuts_AnularRefazer")),
        new("Ctrl+Shift+Z", Loc.Get("Notes_Refazer")),
        new(Loc.Get("NoteShortcuts_CtrlRodaDoRato"), Loc.Get("NoteShortcuts_AmpliarOuReduzirOTexto")),
        new("Alt+Shift+M", Loc.Get("NoteShortcuts_VerMarkdownTextoCru")),
        new("Esc", Loc.Get("NoteShortcuts_VoltarABarraDeFormatacao")),
        new("Ctrl+S", Loc.Get("DraftDecision_Guardar")),
        new("Ctrl+/", Loc.Get("NoteShortcuts_EsteMapaDeAtalhosNo")),
    ];

    /// <summary>A ação para uma tecla com modificadores, ou <c>null</c> se não for um atalho do editor.</summary>
    public static string? ActionFor(Key key, ModifierKeys modifiers)
    {
        foreach (var shortcut in All)
            if (shortcut.Key == key && shortcut.Modifiers == modifiers) return shortcut.Action;
        return null;
    }
}
