// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using PocketVault.App.Presentation;
using PocketVault.Core.Notes;

using Clipboard = System.Windows.Clipboard;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using RichTextBox = System.Windows.Controls.RichTextBox;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

/// <summary>
/// O editor de notas de painel único com formatação ao vivo (o equivalente do editor da Web). É uma <see cref="RichTextBox"/> usada só
/// para desenhar, rolar, mostrar o cursor e a seleção e falar com os leitores de ecrã: uma linha de Markdown = um parágrafo, os
/// marcadores aparecem esmaecidos na linha ativa e desaparecem nas outras.
/// </summary>
/// <remarks>
/// <para><b>O texto é a única fonte de verdade</b> (<see cref="NotesViewModel.Content"/>). Esta caixa nunca edita o documento: tecla,
/// texto, colar e cortar passam por <see cref="NoteEditorEngine"/> (operações puras sobre o texto) através do view model, que avisa
/// (<see cref="NotesViewModel.EditorChanged"/>) para esta classe redesenhar só as linhas que mudaram. Qualquer alteração que o
/// WPF fizesse por conta própria é revertida, redesenhando a partir do texto.</para>
/// <para>Cada parágrafo só tem <see cref="Run"/>s, por isso um índice de caráter do que se vê mapeia-se por troços (<see cref="LiveLineView"/>)
/// para o texto cru. Não há HTML, hiperligações do WPF nem execução de conteúdo da nota; as ligações só abrem com Ctrl+clique e só
/// se forem http, https ou mailto. Composição de IME (chinês, japonês…) não é suportada por esta caixa.</para>
/// </remarks>
public sealed class LiveMarkdownBox : RichTextBox
{
    private NotesViewModel? _vm;
    private LiveDocumentRenderer? _renderer;
    private readonly List<LiveLineView> _views = [];
    private List<string> _lines = [""];
    private List<string> _eols = [];
    private List<LiveLine> _infos = [];
    private TableLine?[] _tables = [];
    private string[] _languages = [];
    private int[] _starts = [0];
    private string _text = "";
    private int _activeFrom = -1, _activeTo = -1;
    private bool _busy, _stale, _resyncQueued, _deferredActivation;
    private double _renderedScale = -1;

    /// <summary>Só para testes: os modificadores a usar em vez do teclado real.</summary>
    public static ModifierKeys? ModifiersOverride { get; set; }

    public LiveMarkdownBox()
    {
        IsUndoEnabled = false;
        AcceptsReturn = true;
        AcceptsTab = false;
        AllowDrop = false;
        IsDocumentEnabled = false;
        IsInactiveSelectionHighlightEnabled = true;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        SpellCheck.IsEnabled = false;
        Document = new FlowDocument { PagePadding = new Thickness(0), LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

        // O WPF não pode formatar nem apagar por conta própria: tudo o que altera o texto passa pelo Markdown. Só ficam as teclas de
        // movimento e de seleção (setas, Home, End, Page, Shift+setas, Ctrl+A), que não mexem no documento.
        foreach (var property in typeof(EditingCommands).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                     .Where(property => property.PropertyType == typeof(RoutedUICommand) && !property.Name.StartsWith("Move", StringComparison.Ordinal) && !property.Name.StartsWith("Select", StringComparison.Ordinal)))
            if (property.GetValue(null) is RoutedUICommand command) CommandBindings.Add(new CommandBinding(command, (_, _) => { }, (_, e) => { e.CanExecute = false; e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopySelection(), (_, e) => { e.CanExecute = !Selection.IsEmpty; e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Cut, (_, _) => CutSelection(), (_, e) => { e.CanExecute = !Selection.IsEmpty && _vm is { CanEdit: true }; e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (_, _) => Paste(plain: false), (_, e) => { e.CanExecute = _vm is { CanEdit: true }; e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, _) => _vm?.Undo(), (_, e) => { e.CanExecute = _vm?.CanUndo == true; e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, _) => _vm?.Redo(), (_, e) => { e.CanExecute = _vm?.CanRedo == true; e.Handled = true; }));

        DataObject.AddPastingHandler(this, (_, e) => e.CancelCommand());
        ContextMenu = BuildMenu();
        DataContextChanged += OnDataContextChanged;
        SelectionChanged += OnSelectionChanged;
        TextChanged += OnTextChanged;
        PreviewTextInput += OnPreviewTextInput;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PreviewMouseLeftButtonUp += (_, _) => ApplyDeferredActivation();
        LostMouseCapture += (_, _) => ApplyDeferredActivation();
        Loaded += (_, _) => { Document.PagePadding = new Thickness(0); if (_stale || _views.Count == 0) Rebuild(); };
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(StyleProperty, "Pv.ContextMenu");
        MenuItem Item(string header, ICommand command)
        {
            var item = new MenuItem { Header = header, Command = command, CommandTarget = this };
            item.SetResourceReference(StyleProperty, "Pv.MenuItem");
            return item;
        }
        menu.Items.Add(Item(Loc.Get("LiveMarkdownBox_Cortar"), ApplicationCommands.Cut));
        menu.Items.Add(Item(Loc.Get("Generator_Copiar"), ApplicationCommands.Copy));
        menu.Items.Add(Item(Loc.Get("LiveMarkdownBox_Colar"), ApplicationCommands.Paste));
        var plain = new MenuItem { Header = Loc.Get("NoteShortcuts_ColarComoTextoSimples"), InputGestureText = "Ctrl+Shift+V" };
        plain.SetResourceReference(StyleProperty, "Pv.MenuItem");
        plain.Click += (_, _) => Paste(plain: true);
        menu.Items.Add(plain);
        menu.Items.Add(Item(Loc.Get("LiveMarkdownBox_SelecionarTudo"), ApplicationCommands.SelectAll));
        return menu;
    }

    // --- Ligação ao view model ------------------------------------------------------------------------------------------

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.EditorChanged -= OnEditorChanged;
            _vm.EditorFocusRequested -= OnFocusRequested;
            _vm.FindRevealRequested -= OnFindReveal;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = e.NewValue as NotesViewModel;
        if (_vm is null) return;
        _vm.EditorChanged += OnEditorChanged;
        _vm.EditorFocusRequested += OnFocusRequested;
        _vm.FindRevealRequested += OnFindReveal;
        _vm.PropertyChanged += OnVmPropertyChanged;
        IsReadOnly = !_vm.CanEdit;
        Rebuild();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(NotesViewModel.CanEdit): IsReadOnly = _vm is null || !_vm.CanEdit; break;
            case nameof(NotesViewModel.IsRawMode) when _vm is { IsRawMode: false } && _stale: Rebuild(); break;
            case nameof(NotesViewModel.EditorZoom): Rebuild(); break;
        }
    }

    private void OnEditorChanged(NoteEditorChange change)
    {
        if (_vm is null) return;
        if (_vm.IsRawMode) { _stale = true; return; }
        Render(change.Content, change.SelectionStart, change.SelectionLength);
        SetSourceSelection(change.SelectionStart, change.SelectionLength);
        EnsureCaretVisible();
    }

    private void OnFocusRequested()
    {
        if (_vm is null || _vm.IsRawMode) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusEditor));
    }

    /// <summary>Põe o foco do teclado no texto, com o cursor onde o view model diz.</summary>
    public void FocusEditor()
    {
        if (_vm is null || _vm.IsRawMode) return;
        if (_stale || _views.Count == 0) Rebuild();
        Focus();
        SetSourceSelection(_vm.SelectionStart, _vm.SelectionLength);
        EnsureCaretVisible();
    }

    private void OnFindReveal(int start, int length)
    {
        if (_vm is null || _vm.IsRawMode) return;
        SetSourceSelection(start, length);
        EnsureCaretVisible();
    }

    /// <summary>Redesenha tudo a partir do texto do view model (abertura, zoom, regresso do Markdown cru).</summary>
    private void Rebuild()
    {
        if (_vm is null) return;
        _stale = false;
        if (_vm.IsRawMode) { _stale = true; return; }
        _renderedScale = -1;
        Render(_vm.Content, _vm.SelectionStart, _vm.SelectionLength);
        SetSourceSelection(_vm.SelectionStart, _vm.SelectionLength);
    }

    // --- Desenho ----------------------------------------------------------------------------------------------------------

    private (int From, int To) ActiveRange(int selectionStart, int selectionLength)
    {
        var a = LineOf(selectionStart);
        var b = LineOf(selectionStart + selectionLength);
        return b - a > 50 ? (b, b) : (a, b);
    }

    private int LineOf(int offset)
    {
        var low = 0;
        var high = Math.Max(0, _lines.Count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) >> 1;
            if (_starts[middle] <= offset) low = middle; else high = middle - 1;
        }
        return low;
    }

    private static string ExtraOf(TableLine? table, string language) =>
        table is not null ? $"{table.Role}:{string.Join(",", table.Widths)}" : language;

    private void Render(string content, int selectionStart, int selectionLength)
    {
        var scale = _vm?.EditorZoom ?? 1.0;
        var full = _renderer is null || Math.Abs(scale - _renderedScale) > 0.0001;
        if (full) { _renderer = new LiveDocumentRenderer(this, scale); _renderedScale = scale; }

        var (lines, eols) = LiveMarkdown.SplitLines(content);
        var infos = LiveMarkdown.ClassifyAll(lines);
        var tables = LiveDocumentRenderer.DetectTables(lines, infos);
        var languages = new string[lines.Count];
        var current = "";
        for (var i = 0; i < lines.Count; i++)
        {
            if (infos[i].Kind == LiveLineKind.Fence) current = infos[i].Language;
            languages[i] = infos[i].Kind == LiveLineKind.Code ? current : "";
        }
        var starts = new int[lines.Count + 1];
        for (var i = 0; i < lines.Count; i++) starts[i + 1] = starts[i] + lines[i].Length + (i < eols.Count ? eols[i].Length : 0);

        _lines = lines; _eols = eols; _starts = starts; _text = content; _infos = infos; _tables = tables; _languages = languages;
        var (activeFrom, activeTo) = ActiveRange(selectionStart, selectionLength);

        _busy = true;
        try
        {
            var blocks = Document.Blocks;
            if (full) { blocks.Clear(); _views.Clear(); }
            var oldCount = _views.Count;
            var newCount = lines.Count;
            var prefix = 0;
            while (prefix < Math.Min(oldCount, newCount) && string.Equals(_views[prefix].Raw, lines[prefix], StringComparison.Ordinal)) prefix++;
            var suffix = 0;
            while (suffix < Math.Min(oldCount, newCount) - prefix && string.Equals(_views[oldCount - 1 - suffix].Raw, lines[newCount - 1 - suffix], StringComparison.Ordinal)) suffix++;

            for (var i = prefix; i < oldCount - suffix; i++) blocks.Remove(_views[i].Paragraph);
            var next = new List<LiveLineView>(newCount);
            next.AddRange(_views.Take(prefix));
            Block? anchor = suffix > 0 ? _views[oldCount - suffix].Paragraph : null;
            for (var i = prefix; i < newCount - suffix; i++)
            {
                var view = new LiveLineView { Paragraph = new Paragraph() };
                next.Add(view);
                if (anchor is not null) blocks.InsertBefore(anchor, view.Paragraph); else blocks.Add(view.Paragraph);
            }
            next.AddRange(_views.Skip(oldCount - suffix));
            _views.Clear();
            _views.AddRange(next);

            for (var i = 0; i < newCount; i++)
            {
                var view = _views[i];
                view.Index = i;
                var active = i >= activeFrom && i <= activeTo;
                var key = new LineKey(infos[i], active, ExtraOf(tables[i], languages[i]), scale);
                if (i >= prefix && i < newCount - suffix || !view.Key.Equals(key) || !string.Equals(view.Raw, lines[i], StringComparison.Ordinal))
                {
                    _renderer!.Build(view, lines[i], infos[i], active, tables[i], languages[i]);
                    view.Key = key;
                }
            }
            _activeFrom = activeFrom;
            _activeTo = activeTo;
        }
        finally { _busy = false; }
    }

    // --- Cursor e seleção -------------------------------------------------------------------------------------------------

    private TextPointer PositionAt(int offset)
    {
        offset = Math.Clamp(offset, 0, _text.Length);
        var line = LineOf(offset);
        var view = _views[line];
        var column = Math.Min(offset - _starts[line], view.Raw.Length);
        var display = view.SourceToDisplay(column);
        var accumulated = 0;
        foreach (var run in view.Paragraph.Inlines.OfType<Run>())
        {
            var length = run.Text.Length;
            if (display <= accumulated + length)
                return (run.ContentStart.GetPositionAtOffset(display - accumulated, LogicalDirection.Forward) ?? run.ContentEnd).GetInsertionPosition(LogicalDirection.Forward);
            accumulated += length;
        }
        return view.Paragraph.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
    }

    private int OffsetOf(TextPointer pointer)
    {
        if (pointer.Paragraph is not { Tag: LiveLineView view })
            return pointer.CompareTo(Document.ContentEnd) >= 0 ? _text.Length : 0;
        var display = new TextRange(view.Paragraph.ContentStart, pointer).Text.Length;
        return _starts[view.Index] + view.DisplayToSource(Math.Min(display, view.DisplayLength));
    }

    private void SetSourceSelection(int start, int length)
    {
        if (_views.Count == 0) return;
        var wasBusy = _busy;
        _busy = true;
        try { Selection.Select(PositionAt(start), PositionAt(start + length)); }
        finally { _busy = wasBusy; }
    }

    private void EnsureCaretVisible()
    {
        if (!IsLoaded || _views.Count == 0) return;
        UpdateLayout();
        var rect = Selection.End.GetCharacterRect(LogicalDirection.Backward);
        if (rect.IsEmpty || double.IsInfinity(rect.Top)) return;
        if (rect.Top < 0) ScrollToVerticalOffset(Math.Max(0, VerticalOffset + rect.Top - 24));
        else if (rect.Bottom > ViewportHeight) ScrollToVerticalOffset(VerticalOffset + rect.Bottom - ViewportHeight + 24);
    }

    private void OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_busy || _vm is null || _views.Count == 0) return;
        var start = OffsetOf(Selection.Start);
        var end = OffsetOf(Selection.End);
        _vm.SetSelection(start, end - start);
        if (end != start) return;
        if (Mouse.LeftButton == MouseButtonState.Pressed) { _deferredActivation = true; return; }
        RefreshActive();
    }

    private void ApplyDeferredActivation()
    {
        if (!_deferredActivation) return;
        _deferredActivation = false;
        RefreshActive();
    }

    /// <summary>Com o cursor em repouso (sem seleção) a linha dele mostra os marcadores; as outras escondem-nos.</summary>
    private void RefreshActive()
    {
        if (_vm is null || _vm.IsRawMode || _views.Count == 0) return;
        var offset = _vm.SelectionStart;
        var line = Math.Min(LineOf(offset), _views.Count - 1);
        if (_activeFrom == line && _activeTo == line) return;
        _busy = true;
        try
        {
            foreach (var index in new[] { _activeFrom, _activeTo, line }.Distinct())
            {
                if (index < 0 || index >= _views.Count) continue;
                var view = _views[index];
                var active = index == line;
                if (view.Active == active) continue;
                _renderer!.Build(view, _lines[index], _infos[index], active, _tables[index], _languages[index]);
                view.Key = new LineKey(_infos[index], active, ExtraOf(_tables[index], _languages[index]), _renderedScale);
            }
            _activeFrom = _activeTo = line;
        }
        finally { _busy = false; }
        SetSourceSelection(_vm.SelectionStart, _vm.SelectionLength);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_busy || _resyncQueued || _vm is null || _vm.IsRawMode) return;
        // O WPF mexeu no documento por conta própria (corretor ortográfico, arrastar, um comando que escapou): reverte-se.
        _resyncQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _resyncQueued = false;
            _renderedScale = -1;
            if (_vm is not null && !_vm.IsRawMode) { Rebuild(); }
        }));
    }

    // --- Entrada ---------------------------------------------------------------------------------------------------------------

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (_vm is null) return;
        e.Handled = true;
        if (!_vm.CanEdit || string.IsNullOrEmpty(e.Text) || e.Text.Any(c => char.IsControl(c))) return;
        _vm.TryType(e.Text);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = ModifiersOverride ?? Keyboard.Modifiers;
        var editable = _vm.CanEdit;
        switch (key)
        {
            case Key.Back when modifiers is ModifierKeys.None or ModifierKeys.Shift or ModifierKeys.Control:
                e.Handled = true;
                if (editable) _vm.TryBackspace(word: modifiers == ModifierKeys.Control);
                break;
            case Key.Delete when modifiers is ModifierKeys.None or ModifierKeys.Control:
                e.Handled = true;
                if (editable) _vm.TryDelete(word: modifiers == ModifierKeys.Control);
                break;
            case Key.Enter when modifiers is ModifierKeys.None or ModifierKeys.Shift:
                e.Handled = true;
                if (editable) _vm.TryEnter();
                break;
            case Key.Tab when modifiers is ModifierKeys.None or ModifierKeys.Shift:
                // Só se captura o Tab onde faz alguma coisa (lista, tabela); fora disso o foco sai (WCAG 2.1.2).
                e.Handled = editable && _vm.TryTab(modifiers == ModifierKeys.Shift);
                break;
        }
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || _views.Count == 0) return;
        var pointer = GetPositionFromPoint(e.GetPosition(this), snapToText: false);
        if (pointer?.Paragraph is not { Tag: LiveLineView view }) return;
        // Ctrl+clique abre uma ligação segura; o clique na caixa de uma tarefa desenhada marca-a.
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var offset = OffsetOf(pointer);
            if (NotesViewModel.LinkAt(_text, offset) is { } link && MarkdownEditing.IsSafeLinkTarget(link.Url) && Uri.TryCreate(link.Url, UriKind.Absolute, out var uri))
            {
                try { InlineMarkdown.Launcher.Open(uri); }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or PlatformNotSupportedException) { }
                e.Handled = true;
            }
            return;
        }
        if (view.Info.Kind == LiveLineKind.Task && !view.Active && _vm.CanEdit)
        {
            var display = new TextRange(view.Paragraph.ContentStart, pointer).Text.Length;
            if (display <= 1 && e.ClickCount == 1)
            {
                e.Handled = true;
                _vm.TryToggleTask(view.Index);
                Focus();
            }
        }
    }

    // --- Área de transferência ----------------------------------------------------------------------------------------------

    private static void SetClipboard(string text)
    {
        try { Clipboard.SetDataObject(text, copy: true); }
        catch (Exception exception) when (exception is COMException or ExternalException) { }
    }

    private string SelectedSource() => _vm is null ? "" : _text.Substring(_vm.SelectionStart, _vm.SelectionLength);

    private void CopySelection()
    {
        if (_vm is { SelectionLength: > 0 }) SetClipboard(SelectedSource());
    }

    private void CutSelection()
    {
        if (_vm?.Cut() is { } text) SetClipboard(text);
    }

    /// <summary>Cola. Sempre texto simples; HTML e RTF viram Markdown pela lista de permissão de <c>RichPaste</c> (nunca se executa nada).</summary>
    public void Paste(bool plain)
    {
        if (_vm is not { CanEdit: true }) return;
        System.Windows.IDataObject? data;
        try { data = Clipboard.GetDataObject(); }
        catch (Exception exception) when (exception is COMException or ExternalException) { return; }
        if (data is null) return;
        var text = data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string
            : data.GetDataPresent(DataFormats.Text) ? data.GetData(DataFormats.Text) as string : null;
        if (!plain && NotesView.RichMarkdownOf(data, text) is { } markdown && _vm.TryPasteMarkdown(markdown)) return;
        if (!string.IsNullOrEmpty(text)) _vm.TryPaste(text);
    }

    // --- Para os testes -----------------------------------------------------------------------------------------------------

    /// <summary>Como se o utilizador tivesse posto o cursor onde o view model diz: passa pelo mesmo caminho que o rato e o teclado.</summary>
    internal void RaiseSelectionForTest()
    {
        if (_vm is null) return;
        Selection.Select(PositionAt(_vm.SelectionStart), PositionAt(_vm.SelectionStart + _vm.SelectionLength));
        RefreshActive();
    }

    internal string DisplayText(int line) => new TextRange(_views[line].Paragraph.ContentStart, _views[line].Paragraph.ContentEnd).Text;
    internal int DisplayLineCount => _views.Count;
    internal bool IsLineActive(int line) => _views[line].Active;
    internal LiveLineView LineView(int line) => _views[line];
    internal string DocumentText() => string.Join("\n", Enumerable.Range(0, _views.Count).Select(DisplayText));
}
