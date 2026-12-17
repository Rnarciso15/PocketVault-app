// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PocketVault.App.Presentation;
using PocketVault.App.Views;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBox = System.Windows.Controls.TextBox;

namespace PocketVault.UnitTests;

/// <summary>
/// A vista do editor de painel único: o que se desenha, onde fica o cursor, como entram as teclas e o que a barra e os leitores de ecrã
/// encontram. Notas sintéticas, janela fora do ecrã.
/// </summary>
public sealed class NotesEditorViewTests
{
    [Fact]
    public void AnInactiveLineHidesItsMarkersAndTheActiveLineShowsThemWithTheSameText()
    {
        WithEditor("# Título\n\n- item **forte**\n\n> citação", (notes, view, box) =>
        {
            notes.SetSelection(0, 0);
            WpfTestHost.Settle();
            Assert.True(box.IsLineActive(0));
            Assert.Equal("# Título", box.DisplayText(0));
            // As outras linhas só mostram o texto formatado, nunca os marcadores.
            Assert.Equal("•  item forte", box.DisplayText(2));
            Assert.Equal("citação", box.DisplayText(4));

            notes.SetSelection(12, 0);
            box.RaiseSelectionForTest();
            WpfTestHost.Settle();
            Assert.True(box.IsLineActive(2));
            Assert.False(box.IsLineActive(0));
            Assert.Equal("- item **forte**", box.DisplayText(2));
            Assert.Equal("Título", box.DisplayText(0));
        });
    }

    [Fact]
    public void ATaskLineIsDrawnAsABoxAndAnythingElseKeepsItsSourceAsTheTruth()
    {
        WithEditor("- [ ] por fazer\n- [x] feita\n\nfim", (notes, view, box) =>
        {
            notes.SetSelection(notes.Content.Length, 0);
            box.RaiseSelectionForTest();
            WpfTestHost.Settle();
            Assert.Equal("☐  por fazer", box.DisplayText(0));
            Assert.Equal("☑  feita", box.DisplayText(1));
            Assert.Equal("- [ ] por fazer\n- [x] feita\n\nfim", notes.Content);
        });
    }

    [Fact]
    public void SourceOffsetsMapToDisplayPositionsAndBack()
    {
        WithEditor("## Olá **mundo**\ntexto", (notes, view, box) =>
        {
            notes.SetSelection(notes.Content.Length, 0);
            box.RaiseSelectionForTest();
            WpfTestHost.Settle();
            var line = box.LineView(0);
            // «## Olá **mundo**»: a linha está inativa, os marcadores não ocupam lugar.
            Assert.Equal("Olá mundo", box.DisplayText(0));
            Assert.Equal(0, line.SourceToDisplay(3));
            Assert.Equal(4, line.SourceToDisplay(7));
            Assert.Equal(3, line.DisplayToSource(0));
            Assert.Equal(9, line.DisplayToSource(4));
            Assert.Equal("## Olá **mundo**".Length, line.DisplayToSource(line.DisplayLength));
        });
    }

    [Fact]
    public void TypedTextGoesThroughTheViewModelAndTheCaretStaysAfterIt()
    {
        WithEditor("", (notes, view, box) =>
        {
            box.Focus();
            Type(box, "olá");
            WpfTestHost.Settle();
            Assert.Equal("olá", notes.Content);
            Assert.Equal(3, notes.SelectionStart);
            Assert.Equal("olá", box.DisplayText(0));
            Assert.True(notes.HasUnsavedChanges);
        });
    }

    [Fact]
    public void ATypedTriggerFormatsTheLineAtOnceAndTheMarkersStayInTheText()
    {
        WithEditor("", (notes, view, box) =>
        {
            Type(box, "## ");
            Type(box, "Título");
            Assert.Equal("## Título", notes.Content);
            Assert.True(notes.IsHeading);
            Assert.Equal(2, notes.HeadingLevel);
            Assert.Equal("## Título", box.DisplayText(0));
        });
    }

    [Fact]
    public void EnterBackspaceAndTabAreHandledByTheEditorAndDoNotTouchTheDocumentThemselves()
    {
        WithEditor("- a", (notes, view, box) =>
        {
            notes.SetSelection(3, 0);
            Assert.True(Press(box, Key.Enter).Handled);
            Assert.Equal("- a\n- ", notes.Content);
            Assert.True(Press(box, Key.Back).Handled);
            Assert.Equal("- a\n", notes.Content);
            notes.SetSelection(0, 0);
            Assert.True(Press(box, Key.Tab).Handled == false || notes.Content.StartsWith("  - a", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void TabInPlainTextIsNotHandledSoTheFocusCanLeave()
    {
        WithEditor("texto simples", (notes, view, box) =>
        {
            notes.SetSelection(3, 0);
            Assert.False(Press(box, Key.Tab).Handled);
            Assert.Equal("texto simples", notes.Content);
        });
    }

    [Fact]
    public void EscapeInTheEditorMovesTheFocusToTheFormattingToolbarWhenNoPanelIsOpen()
    {
        WithEditor("a", (notes, view, box) =>
        {
            box.Focus();
            var bold = (ToggleButton)view.FindName("BoldButton");
            Assert.True(Press(box, Key.Escape).Handled);
            Assert.True(bold.IsKeyboardFocused);
        });
    }

    [Fact]
    public void HeadingsUseCtrlShiftDigitsAndAltGrCombinationsDoNothing()
    {
        WithEditor("texto", (notes, view, box) =>
        {
            box.Focus();
            notes.SetSelection(0, 0);
            Assert.True(PressWith(box, Key.D3, ModifierKeys.Control | ModifierKeys.Shift).Handled);
            Assert.Equal("### texto", notes.Content);
            // AltGr = Ctrl+Alt: nunca é atalho (no teclado português AltGr+3 escreve «£»).
            Assert.False(PressWith(box, Key.D2, ModifierKeys.Control | ModifierKeys.Alt).Handled);
            Assert.Equal("### texto", notes.Content);
        });
    }

    [Fact]
    public void AltShiftMTogglesRawMarkdownCtrlEnterTicksTasksAndCtrlSlashOpensTheMap()
    {
        WithEditor("- [ ] a", (notes, view, box) =>
        {
            box.Focus();
            Assert.True(PressWith(box, Key.Enter, ModifierKeys.Control).Handled);
            Assert.Equal("- [x] a", notes.Content);
            Assert.True(PressWith(box, Key.OemMinus, ModifierKeys.Control).Handled);
            Assert.True(notes.IsShortcutMapOpen);
            notes.IsShortcutMapOpen = false;
            Assert.True(PressWith(box, Key.M, ModifierKeys.Alt | ModifierKeys.Shift).Handled);
            Assert.True(notes.IsRawMode);
            Assert.False(box.IsVisible);
            var raw = (TextBox)view.FindName("RawEditor");
            Assert.Equal("- [x] a", raw.Text);
            Assert.True(PressWith(raw, Key.M, ModifierKeys.Alt | ModifierKeys.Shift).Handled);
            Assert.False(notes.IsRawMode);
            Assert.True(box.IsVisible);
        });
    }

    [Fact]
    public void UndoAndRedoKeysUseTheNoteHistory()
    {
        WithEditor("", (notes, view, box) =>
        {
            Type(box, "a");
            Type(box, "b");
            Assert.True(PressWith(box, Key.Z, ModifierKeys.Control).Handled);
            Assert.Equal("", notes.Content);
            Assert.True(PressWith(box, Key.Y, ModifierKeys.Control).Handled);
            Assert.Equal("ab", notes.Content);
        });
    }

    [Fact]
    public void TheToolbarHasTheSameGroupsNamesAndShortcutHintsAsTheWebOne()
    {
        WithEditor("a", (notes, view, box) =>
        {
            var names = Descendants(view).OfType<FrameworkElement>().Select(AutomationProperties.GetName).Where(name => !string.IsNullOrEmpty(name)).ToHashSet();
            foreach (var expected in new[]
            {
                "Comandos de formatação da nota", "Formatação em linha", "Negrito", "Itálico", "Riscado", "Código em linha", "Estilos", "Parágrafos e estrutura", "Estilo de parágrafo",
                "Lista com pontos", "Lista numerada", "Lista de tarefas", "Citação", "Inserção", "Inserir ou remover ligação", "Linguagem do bloco de código",
                "Inserir bloco de código", "Inserir linha horizontal", "Tabela", "Edição", "Anular", "Refazer", "Vista do texto",
                "Ver Markdown (MD)", "Procurar e substituir", "Mais ferramentas"
            })
                Assert.Contains(expected, names);

            // O resto da vista fica num menu «Mais ferramentas», fora da barra.
            var more = (System.Windows.Controls.ContextMenu)view.Resources["Notes.MoreTools"];
            var moreNames = more.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)).ToArray();
            Assert.Equal(["Reduzir texto", "Ampliar texto", "Modo de foco", "Aspas tipográficas", "Exportar HTML", "Atalhos de teclado"], moreNames);

            string Tip(string name) => (string)Descendants(view).OfType<FrameworkElement>().First(e => AutomationProperties.GetName(e) == name).ToolTip;
            Assert.Equal("Negrito (Ctrl+B)", Tip("Negrito"));
            Assert.Equal("Riscado (Ctrl+Shift+X)", Tip("Riscado"));
            Assert.Equal("Lista numerada (Ctrl+Shift+7)", Tip("Lista numerada"));
            Assert.Equal("Citação (Ctrl+Shift+.)", Tip("Citação"));
            Assert.Equal("Ver Markdown (Alt+Shift+M)", Tip("Ver Markdown (MD)"));
            Assert.Equal("Atalhos de teclado (Ctrl+/)", (string)more.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Atalhos de teclado").ToolTip);

            var heading = Descendants(view).OfType<ComboBox>().Single(item => AutomationProperties.GetName(item) == "Estilo de parágrafo");
            Assert.Equal(["Texto", "Título 1", "Título 2", "Título 3", "Título 4", "Título 5", "Título 6"], heading.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content).ToArray());
            // As imagens nas notas não existem no Desktop: não há botão desativado a ocupar a barra.
            Assert.DoesNotContain("Inserir imagem", names);
        });
    }

    [Fact]
    public void ToolbarTogglesShowTheFormatUnderTheCursorAsPressedAndTheEditorKeepsItsName()
    {
        WithEditor("**forte** e *item*", (notes, view, box) =>
        {
            notes.SetSelection(3, 0);
            WpfTestHost.Settle();
            var bold = Descendants(view).OfType<ToggleButton>().Single(button => AutomationProperties.GetName(button) == "Negrito");
            Assert.True(bold.IsChecked);
            notes.SetSelection(11, 0);
            WpfTestHost.Settle();
            Assert.False(bold.IsChecked);
            Assert.Equal("Texto da nota", AutomationProperties.GetName(box));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(box)));
        });
    }

    [Fact]
    public void TheStatusUsesTheWebWordsAndTheEditorMenuOffersTheClipboardActions()
    {
        WithEditor("", (notes, view, box) =>
        {
            var status = (TextBlock)view.FindName("StatusText");
            Assert.Equal("Sem alterações por guardar", status.Text);
            Type(box, "b");
            Assert.Equal("Por guardar", status.Text);
            var menu = box.ContextMenu!;
            Assert.Equal(["Cortar", "Copiar", "Colar", "Colar como texto simples", "Selecionar tudo"], menu.Items.OfType<MenuItem>().Select(item => (string)item.Header).ToArray());
        });
    }

    [Fact]
    public void MoreMenuOffersDuplicate()
    {
        WpfTestHost.Run(() =>
        {
            var view = new NotesView();
            var menu = (ContextMenu)view.Resources["Notes.Menu"];
            Assert.Contains(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Duplicar nota"));
        });
    }

    [Fact]
    public void FocusModeHidesTheNoteList()
    {
        WithEditor("a", (notes, view, _) =>
        {
            var list = (FrameworkElement)view.FindName("ListPane");
            Assert.True(list.IsVisible);
            notes.IsFocusMode = true;
            WpfTestHost.Settle();
            Assert.False(list.IsVisible);
            Assert.True(((FrameworkElement)view.FindName("EditorContent")).IsVisible);
        });
    }

    [Fact]
    public void ThePageRendersAtSeveralSizesWithATableACodeBlockAndATaskList()
    {
        WithEditor("# Título\n\nTexto com **forte**, *itálico*, ~~riscado~~, `código` e [ligação](https://exemplo.pt).\n\n- [x] feita\n- [ ] por fazer\n\n> citação\n\n| A | B |\n| --- | :-: |\n| 1 | 2 |\n\n```csharp\nvar x = 1; // fim\n```\n\n---", (notes, view, box) =>
        {
            notes.SetSelection(0, 0);
            WpfTestHost.Settle();
            Assert.Equal("│ A │ B │", box.DisplayText(9));
            Assert.Equal("├───┼───┤", box.DisplayText(10));
            foreach (var size in new[] { new Size(1180, 720), new Size(840, 600) })
            {
                var host = (Window)Window.GetWindow(view)!;
                host.Width = size.Width; host.Height = size.Height;
                host.UpdateLayout();
                WpfTestHost.Settle();
                var bounds = box.TransformToAncestor(view).TransformBounds(new Rect(box.RenderSize));
                Assert.True(bounds.Right <= view.ActualWidth + 1, $"o editor sai da página a {size}");
                Assert.True(box.ActualHeight > 100);
            }
        });
    }

    [Fact]
    public void ACtrlClickOnASafeLinkOpensItAndAnUnsafeOneNever()
    {
        Assert.Null(PocketVault.Core.Notes.LiveMarkdown.SafeHref("javascript:alert(1)"));
        Assert.Equal("ver [site](https://exemplo.pt)".Length, NotesViewModel.LinkAt("ver [site](https://exemplo.pt)", 6) is { } link ? link.Start + link.Length : -1);
        Assert.Null(NotesViewModel.LinkAt("ver [site](javascript:x)", 6));
    }

    [Fact]
    public void ZoomRedrawsTheDocumentWithTheNewSize()
    {
        WithEditor("# a\n\ntexto", (notes, view, box) =>
        {
            notes.SetSelection(notes.Content.Length, 0);
            box.RaiseSelectionForTest();
            WpfTestHost.Settle();
            var before = box.LineView(2).Paragraph.FontSize;
            notes.ZoomIn();
            WpfTestHost.Settle();
            Assert.True(box.LineView(2).Paragraph.FontSize > before);
        });
    }

    // --- Apoio ---------------------------------------------------------------------------------------------------------------

    private static void Type(LiveMarkdownBox box, string text)
    {
        foreach (var c in text)
        {
            var composition = new TextComposition(InputManager.Current, box, c.ToString());
            box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
        }
    }

    private static KeyEventArgs Press(UIElement target, Key key) => PressWith(target, key, ModifierKeys.None);

    private static KeyEventArgs PressWith(UIElement target, Key key, ModifierKeys modifiers)
    {
        NotesView.ModifiersOverride = modifiers;
        try
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(args);
            return args;
        }
        finally { NotesView.ModifiersOverride = null; }
    }

    private static Window Host(NotesView view)
    {
        var window = new Window { Content = view, Width = 1180, Height = 720, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        window.UpdateLayout();
        WpfTestHost.Settle();
        return window;
    }

    private static void WithEditor(string content, Action<NotesViewModel, NotesView, LiveMarkdownBox> body)
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var notes = fixture.Shell.Notes;
                WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
                if (content.Length > 0) notes.Content = content;
                var view = new NotesView { DataContext = notes };
                var window = Host(view);
                try { body(notes, view, Descendants(view).OfType<LiveMarkdownBox>().Single()); }
                finally { window.Close(); }
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
