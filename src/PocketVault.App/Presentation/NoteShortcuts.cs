// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;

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
        new("Ctrl+B", "Negrito"),
        new("Ctrl+I", "Itálico"),
        new("Ctrl+Shift+X", "Riscado"),
        new("Ctrl+E", "Código em linha"),
        new("Ctrl+K", "Inserir ou editar ligação"),
        new("Ctrl+Shift+1 a 6", "Título 1 a 6 («Texto» no menu «Estilo de parágrafo» volta ao parágrafo)"),
        new("Ctrl+Shift+7", "Lista numerada"),
        new("Ctrl+Shift+8", "Lista com pontos"),
        new("Ctrl+Shift+9", "Lista de tarefas"),
        new("Ctrl+Shift+.", "Citação"),
        new("Ctrl+Enter", "Marcar ou desmarcar a tarefa"),
        new("Tab / Shift+Tab", "Indentar lista; célula seguinte/anterior numa tabela"),
        new("Enter (numa tabela)", "Mesma coluna na linha seguinte (na última, sai da tabela)"),
        new("Ctrl+F", "Procurar"),
        new("Ctrl+H", "Substituir"),
        new("F3", "Ocorrência seguinte"),
        new("Shift+F3", "Ocorrência anterior"),
        new("Alt+Shift+↑", "Mover linha, item ou bloco para cima"),
        new("Alt+Shift+↓", "Mover linha, item ou bloco para baixo"),
        new("Ctrl+Shift+D", "Duplicar linha"),
        new("Ctrl+Shift+V", "Colar como texto simples"),
        new("Ctrl+Z / Ctrl+Y", "Anular / refazer"),
        new("Ctrl+Shift+Z", "Refazer"),
        new("Ctrl+roda do rato", "Ampliar ou reduzir o texto"),
        new("Alt+Shift+M", "Ver Markdown (texto cru)"),
        new("Esc", "Voltar à barra de formatação; fechar painéis e diálogos"),
        new("Ctrl+S", "Guardar"),
        new("Ctrl+/", "Este mapa de atalhos (no teclado PT: Ctrl+-, a tecla à esquerda do Shift direito)"),
    ];

    /// <summary>A ação para uma tecla com modificadores, ou <c>null</c> se não for um atalho do editor.</summary>
    public static string? ActionFor(Key key, ModifierKeys modifiers)
    {
        foreach (var shortcut in All)
            if (shortcut.Key == key && shortcut.Modifiers == modifiers) return shortcut.Action;
        return null;
    }
}
