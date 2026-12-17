// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PocketVault.App.Presentation;
using PocketVault.Core.Notes;
using PocketVault.Core.Notes.Paste;

using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace PocketVault.App.Views;

/// <summary>
/// A página das notas. O código aqui trata do que só a árvore visual sabe: onde está o foco, que linha foi escolhida, onde abrir o
/// menu e os atalhos da página. A edição do texto é do <see cref="LiveMarkdownBox"/> e das operações puras de
/// <see cref="NoteEditorEngine"/>, ligadas pelo view model; aqui só se traduzem teclas em comandos.
/// </summary>
/// <remarks>
/// Os atalhos são os do contrato comum com a Web (<c>NoteShortcuts</c>): títulos em Ctrl+Shift+1 a 6 (nunca Ctrl+Alt, que é AltGr
/// no teclado português), Alt+Shift+M para o Markdown cru, Ctrl+Enter nas tarefas e Ctrl+/ para a ajuda. O Tab só é capturado
/// numa lista ou tabela; Esc leva o foco à barra de formatação, para nunca se ficar preso no texto (WCAG 2.1.2).
/// </remarks>
public partial class NotesView : System.Windows.Controls.UserControl
{
    public NotesView()
    {
        InitializeComponent();
        PreviewKeyDown += OnEditorPreviewKeyDown;
        DataObject.AddPastingHandler(RawEditor, OnRawPasting);
        RawEditor.SelectionChanged += (_, _) => { if (Page is { IsRawMode: true } page) page.SetSelection(RawEditor.SelectionStart, RawEditor.SelectionLength); };
        DataContextChanged += OnDataContextChanged;
        EditorPane.PreviewMouseWheel += OnEditorWheel;
        DependencyPropertyDescriptor.FromProperty(WindowLayout.IsCompactProperty, typeof(NotesView)).AddValueChanged(this, (_, _) => UpdateLayoutMode());
        UpdateLayoutMode();
    }

    private void UpdateLayoutMode()
    {
        var focus = Page?.IsFocusMode == true;
        ListColumn.Width = new GridLength(focus ? 0 : WindowLayout.GetIsCompact(this) ? 232 : 280);
        ListPane.Visibility = focus ? Visibility.Collapsed : Visibility.Visible;
    }

    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }

    private NotesViewModel? Page => DataContext as NotesViewModel;
    private bool _syncing;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.OldValue is NotesViewModel old) old.PropertyChanged -= OnPagePropertyChanged;
        if (args.NewValue is NotesViewModel page) page.PropertyChanged += OnPagePropertyChanged;
        UpdateLayoutMode();
    }

    /// <summary>Verdadeiro quando o Esc é da página: fecha a procura, o diálogo da ligação ou o mapa de atalhos.</summary>
    public bool WantsEscape => Page is { IsFindOpen: true } or { IsLinkEditorOpen: true } or { IsShortcutMapOpen: true };

    private IInputElement? _overlayReturnFocus;

    private void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(NotesViewModel.IsFocusMode):
                UpdateLayoutMode();
                break;
            case nameof(NotesViewModel.IsRawMode) when Page is { } raw:
                // O foco acompanha a troca de vista, com a mesma seleção (como a Web).
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (!raw.IsOpen) return;
                    var hadFocus = Editor.IsKeyboardFocusWithin || RawEditor.IsKeyboardFocusWithin || RawToggle.IsKeyboardFocusWithin;
                    if (raw.IsRawMode)
                    {
                        RawEditor.Select(Math.Min(raw.SelectionStart, RawEditor.Text.Length), Math.Min(raw.SelectionLength, Math.Max(0, RawEditor.Text.Length - raw.SelectionStart)));
                        if (hadFocus && !RawToggle.IsKeyboardFocusWithin) RawEditor.Focus();
                    }
                    else if (hadFocus && !RawToggle.IsKeyboardFocusWithin) Editor.FocusEditor();
                }));
                break;
            case nameof(NotesViewModel.IsLinkEditorOpen) when Page is { IsLinkEditorOpen: true } page:
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    var target = page.LinkText.Length > 0 ? LinkUrlBox : LinkTextBox;
                    target.Focus();
                    target.SelectAll();
                }));
                break;
            case nameof(NotesViewModel.IsShortcutMapOpen) when Page is { IsShortcutMapOpen: true }:
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ShortcutMapClose.Focus()));
                break;
        }
    }

    private bool IsInLiveEditor(object? source) => source is DependencyObject element && (ReferenceEquals(element, Editor) || IsDescendant(element, Editor));

    private static bool IsDescendant(DependencyObject? element, DependencyObject ancestor)
    {
        for (var current = element; current is not null;
             current = current is ContentElement content ? LogicalTreeHelper.GetParent(content) ?? ContentOperations.GetParent(content) : VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    // --- Atalhos ---------------------------------------------------------------------------------------------------------------

    /// <summary>Só para testes: os modificadores a usar em vez do teclado real (que um teste não consegue premir).</summary>
    public static ModifierKeys? ModifiersOverride
    {
        get => LiveMarkdownBox.ModifiersOverride;
        set => LiveMarkdownBox.ModifiersOverride = value;
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (Page is not { } page) return;
        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        var modifiers = ModifiersOverride ?? Keyboard.Modifiers;
        var source = args.OriginalSource;
        var live = IsInLiveEditor(source);
        var raw = ReferenceEquals(source, RawEditor);

        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            args.Handled = HandleEscape(page);
            // No texto, Esc leva o foco à barra de formatação (a saída do editor sem rato nem Tab).
            if (!args.Handled && (live || raw) && BoldButton.IsEnabled) { BoldButton.Focus(); args.Handled = true; }
            return;
        }
        if (NoteShortcuts.CommandFor(key, modifiers) is { } command && HandleCommand(page, command, live, raw))
        {
            args.Handled = true;
            return;
        }
        if (live && NoteShortcuts.ActionFor(key, modifiers) is { } action && page.FormatCommand.CanExecute(action))
        {
            page.FormatCommand.Execute(action);
            args.Handled = true;
        }
    }

    /// <summary>Esc fecha, por esta ordem, o diálogo da ligação, o mapa de atalhos e a procura; o foco volta ao texto.</summary>
    private bool HandleEscape(NotesViewModel page)
    {
        if (page.IsLinkEditorOpen) { page.CancelLinkEditor(); return true; }
        if (page.IsShortcutMapOpen) { CloseShortcutMap(page); return true; }
        if (page.IsFindOpen) { page.CloseFind(); return true; }
        return false;
    }

    private void CloseShortcutMap(NotesViewModel page)
    {
        page.IsShortcutMapOpen = false;
        var target = _overlayReturnFocus;
        _overlayReturnFocus = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (target is UIElement { IsVisible: true } element) element.Focus(); }));
    }

    private bool HandleCommand(NotesViewModel page, string command, bool live, bool raw)
    {
        switch (command)
        {
            case "find" or "replace":
                if (!page.IsOpen) return false;
                page.OpenFind(replace: command == "replace");
                if (!page.IsFindOpen) return false;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    var target = command == "replace" && page.FindQuery.Length > 0 ? ReplaceBox : FindBox;
                    target.Focus();
                    target.SelectAll();
                }));
                return true;
            case "find-next" or "find-previous":
                if (!page.IsFindOpen) return false;
                page.FindNext(backwards: command == "find-previous");
                return true;
            case "raw":
                if (!page.IsOpen || page.HasRawFallbackNotice) return false;
                page.ShowsRawMarkdown = !page.ShowsRawMarkdown;
                return true;
            case "move-up" or "move-down":
                if (!live) return false;
                page.TryMove(up: command == "move-up");
                return true;
            case "duplicate":
                if (!live) return false;
                page.TryDuplicate();
                return true;
            case "toggle-task":
                return live && page.TryToggleTask();
            case "undo" or "redo":
                if (!live) return false;
                if (command == "undo") page.Undo(); else page.Redo();
                return true;
            case "shortcuts":
                if (!page.IsOpen) return false;
                _overlayReturnFocus = Keyboard.FocusedElement;
                page.IsShortcutMapOpen = true;
                return true;
            case "paste-plain":
                if (live) { Editor.Paste(plain: true); return true; }
                if (!raw || RawEditor.IsReadOnly) return false;
                _plainPaste = true;
                try { ApplicationCommands.Paste.Execute(null, RawEditor); }
                finally { _plainPaste = false; }
                return true;
        }
        return false;
    }

    private bool _plainPaste;

    private static string? TextOf(System.Windows.IDataObject data) =>
        data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string
        : data.GetDataPresent(DataFormats.Text) ? data.GetData(DataFormats.Text) as string : null;

    /// <summary>
    /// O Markdown do HTML ou RTF colado, se trouxer formatação que o texto simples não tem. Nunca executa
    /// nem descarrega nada: só lê texto (ver <see cref="RichPaste"/>).
    /// </summary>
    public static string? RichMarkdownOf(System.Windows.IDataObject data, string? plain)
    {
        string? Read(string format)
        {
            try { return data.GetDataPresent(format) ? data.GetData(format) as string : null; }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or OutOfMemoryException or InvalidOperationException) { return null; }
        }
        var markdown = RichPaste.ToMarkdown(Read(DataFormats.Html), Read(DataFormats.Rtf));
        if (markdown is null) return null;
        return plain is not null && string.Equals(markdown.Trim(), plain.Trim(), StringComparison.Ordinal) ? null : markdown;
    }

    /// <summary>Aplica uma edição pura à caixa de Markdown cru num só passo (o Ctrl+Z nativo desfaz o gesto inteiro).</summary>
    private static void ApplyRawEdit(TextBox raw, MarkdownEdit edit)
    {
        var before = raw.Text;
        if (edit.Text != before)
        {
            var prefix = 0;
            var limit = Math.Min(before.Length, edit.Text.Length);
            while (prefix < limit && before[prefix] == edit.Text[prefix]) prefix++;
            var suffix = 0;
            while (suffix < limit - prefix && before[before.Length - 1 - suffix] == edit.Text[edit.Text.Length - 1 - suffix]) suffix++;

            raw.BeginChange();
            try
            {
                raw.Select(prefix, before.Length - prefix - suffix);
                raw.SelectedText = edit.Text.Substring(prefix, edit.Text.Length - prefix - suffix);
            }
            finally { raw.EndChange(); }
        }
        raw.Select(Math.Clamp(edit.SelectionStart, 0, raw.Text.Length), Math.Clamp(edit.SelectionLength, 0, raw.Text.Length - Math.Clamp(edit.SelectionStart, 0, raw.Text.Length)));
    }

    private void OnRawPasting(object sender, DataObjectPastingEventArgs args)
    {
        if (sender is not TextBox { IsReadOnly: false } raw) return;
        if (_plainPaste) { args.FormatToApply = DataFormats.UnicodeText; return; }
        var text = TextOf(args.DataObject);
        if (text is not null && MarkdownEditing.PasteUrl(raw.Text, raw.SelectionStart, raw.SelectionLength, text) is { } edit)
        {
            args.CancelCommand();
            ApplyRawEdit(raw, edit);
            return;
        }
        if (RichMarkdownOf(args.DataObject, text) is { } markdown)
        {
            args.CancelCommand();
            var start = raw.SelectionStart;
            ApplyRawEdit(raw, new MarkdownEdit(raw.Text[..start] + markdown + raw.Text[(start + raw.SelectionLength)..], start + markdown.Length, 0));
            return;
        }
        if (text is null) { args.CancelCommand(); return; }
        args.FormatToApply = DataFormats.UnicodeText;
    }

    // --- Lista, menu, título ---------------------------------------------------------------------------------------------

    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || sender is not ListBoxItem { DataContext: NoteListItem item }) return;
        Open(item);
    }

    private void Row_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is ButtonBase) return;
        if (sender is not ListBoxItem { DataContext: NoteListItem item }) return;
        e.Handled = true;
        Open(item);
    }

    private void Open(NoteListItem item) => ((ICommand?)Page?.OpenCommand)?.Execute(item);

    private void MoreTools_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || (ContextMenu)Resources["Notes.MoreTools"] is not { } menu) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || (ContextMenu)Resources["Notes.Menu"] is not { } menu) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, _) => [new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 4), PopupPrimaryAxis.Horizontal)];
        menu.IsOpen = true;
    }

    /// <summary>Enter (ou seta para baixo) no título leva o cursor ao corpo da nota, como no editor da Web.</summary>
    private void TitleBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down) || Keyboard.Modifiers != ModifierKeys.None || Page is not { } page) return;
        page.StartWriting();
        e.Handled = true;
    }

    // --- Barra: seletores ----------------------------------------------------------------------------------------------------

    /// <summary>O seletor «Estilo de parágrafo» só age quando é o utilizador a escolher (não quando acompanha o cursor).</summary>
    private void HeadingBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || sender is not ComboBox box || Page is not { } page || box.SelectedIndex < 0) return;
        if (!(box.IsDropDownOpen || box.IsKeyboardFocused)) return;
        var level = box.SelectedIndex;
        if (level == page.HeadingLevel) return;
        page.FormatCommand.Execute(level == 0 ? "paragraph" : $"h{level}");
    }

    private void TableButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || (ContextMenu)Resources["Notes.TableMenu"] is not { } menu) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void TableItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: string action } || Page is not { } page) return;
        page.TableAction(action);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(Editor.FocusEditor));
    }

    private void OnEditorWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || Page is not { IsOpen: true } page) return;
        e.Handled = true;
        if (e.Delta > 0) page.ZoomIn(); else page.ZoomOut();
    }

    // --- Procura, ligação, mapa de atalhos ----------------------------------------------------------------------------------

    private void MenuFind_Click(object sender, RoutedEventArgs e)
    {
        if (Page is not { } page) return;
        page.OpenFind(replace: false);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { FindBox.Focus(); FindBox.SelectAll(); }));
    }

    private void MenuShortcuts_Click(object sender, RoutedEventArgs e)
    {
        if (Page is not { } page) return;
        _overlayReturnFocus = Keyboard.FocusedElement;
        page.IsShortcutMapOpen = true;
    }

    private void FindBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Page is not { } page) return;
        e.Handled = true;
        page.FindNext(backwards: Keyboard.Modifiers == ModifierKeys.Shift);
    }

    private void ReplaceBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Page is not { } page) return;
        e.Handled = true;
        page.ReplaceCurrent();
    }

    private void FindPrevious_Click(object sender, RoutedEventArgs e) => Page?.FindNext(backwards: true);
    private void FindNext_Click(object sender, RoutedEventArgs e) => Page?.FindNext();
    private void FindClose_Click(object sender, RoutedEventArgs e) => Page?.CloseFind();
    private void ReplaceOne_Click(object sender, RoutedEventArgs e) => Page?.ReplaceCurrent();
    private void ReplaceAll_Click(object sender, RoutedEventArgs e) => Page?.ReplaceAll();

    private void LinkEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is ButtonBase || Page is not { } page) return;
        e.Handled = true;
        if (!page.ApplyLinkEditor()) LinkUrlBox.Focus();
    }

    private void LinkApply_Click(object sender, RoutedEventArgs e) { if (Page is { } page && !page.ApplyLinkEditor()) LinkUrlBox.Focus(); }
    private void LinkRemove_Click(object sender, RoutedEventArgs e) => Page?.RemoveLink();
    private void LinkCancel_Click(object sender, RoutedEventArgs e) => Page?.CancelLinkEditor();

    private void ShortcutMap_KeyDown(object sender, KeyEventArgs e)
    {
        // A tecla Tab fica dentro do mapa (só tem o botão Fechar e a lista).
        if (e.Key == Key.Tab) { ShortcutMapClose.Focus(); e.Handled = true; }
    }

    private void ShortcutMapClose_Click(object sender, RoutedEventArgs e) { if (Page is { } page) CloseShortcutMap(page); }

    private void MenuDuplicate_Click(object sender, RoutedEventArgs e) => ((ICommand?)Page?.DuplicateCommand)?.Execute(null);

    private void MenuDelete_Click(object sender, RoutedEventArgs e) => ((ICommand?)Page?.DeleteCommand)?.Execute(null);
}
