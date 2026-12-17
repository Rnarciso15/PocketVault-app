// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.App.Presentation;

/// <summary>Uma mudança do texto ou da seleção que a vista tem de desenhar: o texto inteiro e onde fica o cursor.</summary>
public readonly record struct NoteEditorChange(string Content, int SelectionStart, int SelectionLength);

public sealed partial class NotesViewModel
{
    /// <summary>Acima deste número de linhas a nota fica em Markdown cru: o desenho ao vivo deixa de ser fluido.</summary>
    public const int MaximumLiveLines = 3000;

    public IReadOnlyList<CodeLanguage> Languages { get; } = CodeHighlighter.Languages;

    /// <summary>Formata o texto sob o cursor ou a seleção, alternando o estilo pedido; cada gesto é um passo do desfazer.</summary>
    public RelayCommand FormatCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }

    /// <summary>A vista desenha-se a si própria quando isto dispara: o texto mudou por outra via que não a escrita dela.</summary>
    public event Action<NoteEditorChange>? EditorChanged;

    /// <summary>Pede à vista que ponha o cursor no corpo da nota (Enter no título).</summary>
    public event Action? EditorFocusRequested;

    private int _selectionStart, _selectionLength;
    private (int Start, int Length)? _expectedSelection;
    private readonly NoteHistory _history = new();

    public int SelectionStart => _selectionStart;
    public int SelectionLength => _selectionLength;

    private void RaiseEditorChanged() => EditorChanged?.Invoke(new NoteEditorChange(_content, _selectionStart, _selectionLength));

    /// <summary>A vista diz onde está o cursor. Um salto que não veio de uma edição (clique, setas) fecha o passo de escrita em curso.</summary>
    public void SetSelection(int start, int length)
    {
        start = Math.Clamp(start, 0, _content.Length);
        length = Math.Clamp(length, 0, _content.Length - start);
        if (_expectedSelection is { } expected && expected == (start, length)) _expectedSelection = null;
        else if (start != _selectionStart || length != _selectionLength) _history.Break();
        if (start == _selectionStart && length == _selectionLength) return;
        _selectionStart = start;
        _selectionLength = length;
        RefreshFormatState();
    }

    /// <summary>Muda o texto por fora do editor (a caixa de Markdown cru, um teste): sem desfazer próprio, o cursor vai para o fim.</summary>
    private void ContentReplacedExternally()
    {
        _history.Break();
        _selectionStart = Math.Min(_selectionStart, _content.Length);
        _selectionLength = Math.Min(_selectionLength, _content.Length - _selectionStart);
        Changed(nameof(HasContent));
        Changed(nameof(StatsText));
        if (!_loading) RaiseEditorChanged();
        RefreshFormatState();
        NotifyHistory();
    }

    private bool _loading;

    /// <summary>Carrega o texto de uma nota aberta, nova ou fechada: história limpa, cursor no início, nada por guardar.</summary>
    private void LoadContent(string content)
    {
        _loading = true;
        try
        {
            _content = content;
            _history.Clear();
            _selectionStart = _selectionLength = 0;
            _expectedSelection = null;
            _rawByUser = false;
            RecomputeFallback();
            Changed(nameof(Content));
            Changed(nameof(RawContent));
            ContentReplacedExternally();
        }
        finally { _loading = false; }
        RaiseEditorChanged();
        NotifyRawModeChanged();
    }

    public bool HasContent => _content.Length > 0;

    // --- Modo Markdown cru -------------------------------------------------------------------------------------------------

    private bool _rawByUser;
    private bool _fallbackActive;

    public bool IsRawMode => _rawByUser || _fallbackActive;

    /// <summary>«Ver Markdown» (Alt+Shift+M): o texto cru, sem desenho. Ao voltar, uma nota demasiado longa fica em cru.</summary>
    public bool ShowsRawMarkdown
    {
        get => _rawByUser;
        set
        {
            if (_rawByUser == value) return;
            _rawByUser = value;
            if (!value) RecomputeFallback();
            NotifyRawModeChanged();
            if (!value) RaiseEditorChanged();
            Say(value ? "Markdown cru ativado: estás a editar o texto simples da nota."
                : _fallbackActive ? RawFallbackNotice : "Modo ao vivo ativado: o Markdown é aplicado enquanto escreves.");
        }
    }

    public string RawContent
    {
        get => _content;
        set
        {
            value ??= "";
            if (string.Equals(_content, value, StringComparison.Ordinal)) return;
            _content = value;
            _history.Clear();
            Changed(nameof(Content));
            Changed(nameof(HasContent));
            Changed(nameof(StatsText));
            Dirty();
        }
    }

    public bool HasRawFallbackNotice => _fallbackActive;

    public string RawFallbackNotice => "A nota é demasiado longa para o modo ao vivo; fica em Markdown cru.";

    private void RecomputeFallback()
    {
        var lines = 1;
        foreach (var c in _content) if (c == '\n') lines++;
        _fallbackActive = lines > MaximumLiveLines;
    }

    private void NotifyRawModeChanged()
    {
        Changed(nameof(IsRawMode));
        Changed(nameof(ShowsRawMarkdown));
        Changed(nameof(HasRawFallbackNotice));
        Changed(nameof(RawFallbackNotice));
        Changed(nameof(RawContent));
        RefreshFormatState();
        NotifyFormat();
        NotifyHistory();
    }

    // --- Estado da formatação sob o cursor ----------------------------------------------------------------------------------

    private string? _inlineFormattingFeedback;
    public string? InlineFormattingFeedback => _inlineFormattingFeedback;
    public bool HasInlineFormattingFeedback => !string.IsNullOrEmpty(_inlineFormattingFeedback);

    /// <summary>Uma mensagem curta, visível por baixo da barra e anunciada aos leitores de ecrã (recusas, limites, avisos).</summary>
    public void Announce(string? message)
    {
        if (Set(ref _inlineFormattingFeedback, message, nameof(InlineFormattingFeedback)))
            Changed(nameof(HasInlineFormattingFeedback));
    }

    private string? _liveAnnouncement;
    private bool _liveToggle;

    /// <summary>
    /// A região «polite» que só os leitores de ecrã veem (como o <c>data-vault-note-announce</c> da Web): o resultado de uma procura, «Movido
    /// para cima», o zoom. Muda sempre de texto (um espaço invisível alterna) para o mesmo aviso repetido voltar a ser lido.
    /// </summary>
    public string? LiveAnnouncement => _liveAnnouncement;

    public void Say(string message)
    {
        _liveToggle = !_liveToggle;
        _liveAnnouncement = _liveToggle ? message : message + "\u200B";
        Changed(nameof(LiveAnnouncement));
    }

    private string _language = "text";

    /// <summary>A linguagem que o botão do bloco de código usa. Texto simples até ser escolhida.</summary>
    public string SelectedLanguageId
    {
        get => _language;
        set => Set(ref _language, string.IsNullOrWhiteSpace(value) ? "text" : value);
    }

    /// <summary>Os comandos de formatação só precisam de uma nota aberta, editável e desenhada ao vivo.</summary>
    public bool CanFormatBlocks => IsOpen && CanEdit && !IsRawMode;
    public bool CanFormatInline => CanFormatBlocks;

    private void NotifyFormat()
    {
        Changed(nameof(CanFormatInline));
        Changed(nameof(CanFormatBlocks));
        FormatCommand.NotifyCanExecuteChanged();
    }

    private MarkdownFormatState _state;
    private bool _inCode;

    public bool IsBold => _state.Bold;
    public bool IsItalic => _state.Italic;
    public bool IsStrike => _state.Strike;
    public bool IsInlineCode => _state.Code;
    public bool IsLink => _state.Link;
    public int HeadingLevel => _state.HeadingLevel;
    public bool IsHeading => _state.HeadingLevel > 0;
    public bool IsBulletList => _state.Line == MarkdownLineFormat.Bullet;
    public bool IsNumberedList => _state.Line == MarkdownLineFormat.Numbered;
    public bool IsTaskList => _state.Line == MarkdownLineFormat.Task;
    public bool IsQuote => _state.Line == MarkdownLineFormat.Quote;
    public bool IsCodeBlock => _inCode;

    private static readonly string[] FormatStateProperties =
    [
        nameof(IsBold), nameof(IsItalic), nameof(IsStrike), nameof(IsInlineCode), nameof(IsLink), nameof(HeadingLevel), nameof(IsHeading),
        nameof(IsBulletList), nameof(IsNumberedList), nameof(IsTaskList), nameof(IsQuote), nameof(IsCodeBlock)
    ];

    /// <summary>Recalcula o que está aplicado sob o cursor; corre quando a seleção ou o texto mudam.</summary>
    public void RefreshFormatState()
    {
        if (!IsOpen || IsRawMode) { _state = default; _inCode = false; }
        else
        {
            _inCode = NoteEditorEngine.IsInCodeBlock(_content, _selectionStart);
            _state = _inCode ? default : MarkdownEditing.StateAt(_content, _selectionStart, _selectionLength);
        }
        foreach (var name in FormatStateProperties) Changed(name);
    }

    // --- Desfazer e refazer -------------------------------------------------------------------------------------------------

    public bool CanUndo => IsOpen && !IsRawMode && !IsBusy && _history.CanUndo;
    public bool CanRedo => IsOpen && !IsRawMode && !IsBusy && _history.CanRedo;

    private void NotifyHistory()
    {
        Changed(nameof(CanUndo));
        Changed(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    private NoteSnapshot Capture() => new(_content, 0, _selectionStart, _selectionLength);

    public void Undo()
    {
        if (!CanUndo) return;
        if (_history.Undo(Capture()) is { } previous) Restore(previous);
    }

    public void Redo()
    {
        if (!CanRedo) return;
        if (_history.Redo(Capture()) is { } next) Restore(next);
    }

    private void Restore(NoteSnapshot snapshot)
    {
        _content = snapshot.Content;
        _selectionStart = Math.Clamp(snapshot.SelectionStart, 0, _content.Length);
        _selectionLength = Math.Clamp(snapshot.SelectionLength, 0, _content.Length - _selectionStart);
        _expectedSelection = (_selectionStart, _selectionLength);
        RecomputeFallback();
        AfterContentChanged();
        RaiseEditorChanged();
    }

    private void AfterContentChanged()
    {
        Changed(nameof(Content));
        Changed(nameof(RawContent));
        Changed(nameof(HasContent));
        Changed(nameof(StatsText));
        Dirty();
        NotifyHistory();
        RefreshFormatState();
        if (_isFindOpen) RefreshFind();
        if (IsRawMode) NotifyRawModeChanged();
    }

    // --- Aplicar edições ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A única porta por onde o texto muda no editor ao vivo: guarda o estado de antes (um passo, ou junta ao anterior se a chave
    /// for igual), troca o texto e a seleção e pede à vista que desenhe. <c>false</c> se a nota não se pode editar ou a edição passaria o limite.
    /// </summary>
    public bool ApplyEdit(MarkdownEdit edit, string? coalesceKey = null)
    {
        if (!IsOpen || !CanEdit || IsRawMode) return false;
        if (string.Equals(edit.Text, _content, StringComparison.Ordinal))
        {
            // Só o cursor mexeu (por exemplo, selecionar a célula seguinte de uma tabela).
            _selectionStart = Math.Clamp(edit.SelectionStart, 0, _content.Length);
            _selectionLength = Math.Clamp(edit.SelectionLength, 0, _content.Length - _selectionStart);
            _expectedSelection = (_selectionStart, _selectionLength);
            _history.Break();
            RefreshFormatState();
            RaiseEditorChanged();
            return true;
        }
        if (edit.Text.Length > Note.MaximumContentLength && edit.Text.Length > _content.Length)
        {
            Announce("Limite de 256 KiB atingido: a alteração não foi aplicada.");
            return false;
        }
        _history.Record(Capture(), coalesceKey);
        _content = edit.Text;
        _selectionStart = Math.Clamp(edit.SelectionStart, 0, _content.Length);
        _selectionLength = Math.Clamp(edit.SelectionLength, 0, _content.Length - _selectionStart);
        _expectedSelection = (_selectionStart, _selectionLength);
        RecomputeFallback();
        AfterContentChanged();
        RaiseEditorChanged();
        return true;
    }

    // --- Entradas da vista: escrever, apagar, Enter, Tab, colar ------------------------------------------------------------

    private bool CanChangeText => IsOpen && CanEdit && !IsRawMode;

    public bool TryType(string typed)
    {
        if (!CanChangeText || string.IsNullOrEmpty(typed)) return false;
        if (UseSmartTypography && typed is "\"" or "'" or "-" && !NoteEditorEngine.IsInCodeBlock(_content, _selectionStart)
            && SmartTypography.OnInput(_content, _selectionStart, _selectionLength, typed) is { } smart)
            return ApplyEdit(smart);
        var edit = NoteEditorEngine.Type(_content, _selectionStart, _selectionLength, typed);
        // Escrever junta-se por palavras: um espaço ou uma quebra fecha o passo, como no desfazer da Web.
        var key = typed.Length == 1 && !char.IsWhiteSpace(typed[0]) && _selectionLength == 0 ? "type" : null;
        var applied = ApplyEdit(edit, key);
        if (applied && key is null) _history.Break();
        return applied;
    }

    public bool TryEnter() => CanChangeText && ApplyEdit(NoteEditorEngine.Enter(_content, _selectionStart, _selectionLength));

    public bool TryBackspace(bool word = false) =>
        CanChangeText && NoteEditorEngine.Backspace(_content, _selectionStart, _selectionLength, word) is { } edit
        && ApplyEdit(edit, _selectionLength == 0 && !word ? "delete" : null);

    public bool TryDelete(bool word = false) =>
        CanChangeText && NoteEditorEngine.Delete(_content, _selectionStart, _selectionLength, word) is { } edit
        && ApplyEdit(edit, _selectionLength == 0 && !word ? "delete-forward" : null);

    public bool TryTab(bool outdent) =>
        CanChangeText && NoteEditorEngine.Tab(_content, _selectionStart, _selectionLength, outdent) is { } edit && ApplyEdit(edit);

    /// <summary>Colar texto (sempre simples). Um endereço seguro sobre texto selecionado cria uma ligação.</summary>
    public bool TryPaste(string pasted) =>
        CanChangeText && !string.IsNullOrEmpty(pasted) && ApplyEdit(NoteEditorEngine.Paste(_content, _selectionStart, _selectionLength, pasted));

    /// <summary>Cola Markdown já convertido de HTML ou RTF (<c>RichPaste</c>), um passo. Uma tabela ou um bloco de código recebem texto simples.</summary>
    public bool TryPasteMarkdown(string markdown)
    {
        if (!CanChangeText || string.IsNullOrEmpty(markdown)) return false;
        if (NoteEditorEngine.IsInCodeBlock(_content, _selectionStart) || NoteEditorEngine.IsInTable(_content, _selectionStart)) return false;
        var eol = NoteDocument.DominantTerminator(_content);
        var text = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim('\n').Replace("\n", eol, StringComparison.Ordinal);
        var applied = ApplyEdit(NoteEditorEngine.Type(_content, _selectionStart, _selectionLength, text));
        if (applied) Say("Colado com formatação. Ctrl+Shift+V cola só o texto.");
        return applied;
    }

    /// <summary>Cortar: devolve o texto selecionado (a vista põe-no na área de transferência) e apaga-o.</summary>
    public string? Cut()
    {
        if (!CanChangeText || _selectionLength == 0) return null;
        var selected = _content.Substring(_selectionStart, _selectionLength);
        return ApplyEdit(NoteEditorEngine.Backspace(_content, _selectionStart, _selectionLength)!) ? selected : null;
    }

    /// <summary>Alt+Shift+↑/↓: move o bloco (com os subitens). <c>false</c> se não houver para onde.</summary>
    public bool TryMove(bool up)
    {
        if (!CanChangeText) return false;
        var edit = NoteEditorEngine.MoveBlock(_content, _selectionStart, _selectionLength, up);
        if (edit is null)
        {
            Announce(up ? "Já está no topo: não há para onde subir." : "Já está no fundo: não há para onde descer.");
            return false;
        }
        var applied = ApplyEdit(edit);
        if (applied) Say(up ? "Movido para cima." : "Movido para baixo.");
        return applied;
    }

    /// <summary>Ctrl+Shift+D: duplica a linha (em código ou num parágrafo de várias linhas) ou o bloco.</summary>
    public bool TryDuplicate()
    {
        if (!CanChangeText || NoteEditorEngine.Duplicate(_content, _selectionStart, _selectionLength) is not { } edit) return false;
        var applied = ApplyEdit(edit);
        if (applied) Say("Duplicado.");
        return applied;
    }

    /// <summary>Ctrl+Enter: marca ou desmarca a tarefa da linha do cursor.</summary>
    public bool TryToggleTask(int? lineIndex = null)
    {
        if (!CanChangeText) return false;
        var line = lineIndex ?? LiveMarkdown.SplitLines(_content[.._selectionStart]).Lines.Count - 1;
        if (MarkdownEditing.ToggleTaskLine(_content, line) is not { } text) return false;
        return ApplyEdit(new MarkdownEdit(text, _selectionStart, _selectionLength));
    }

    /// <summary>Operações da tabela com o cursor (os nomes são os do menu «Tabela…»).</summary>
    public bool TableAction(string? what)
    {
        if (!CanChangeText || what is null) return false;
        var edit = NoteEditorEngine.Table(_content, _selectionStart, _selectionLength, what);
        if (edit is null)
        {
            Announce(what == "delete-row" ? "O cabeçalho da tabela não se pode remover." : what == "delete-col" ? "A tabela precisa de pelo menos uma coluna." : null);
            return false;
        }
        return ApplyEdit(edit);
    }

    /// <summary>Leva o cursor ao corpo da nota (Enter ou seta para baixo no título).</summary>
    public void StartWriting()
    {
        if (!IsOpen || !CanEdit) return;
        EditorFocusRequested?.Invoke();
    }

    // --- Formatação -----------------------------------------------------------------------------------------------------------

    private bool CanFormat(object? parameter) => parameter is not null && CanFormatBlocks;

    private void Format(string? what)
    {
        if (what is null || !CanFormat(what)) return;
        var (text, start, length) = (_content, _selectionStart, _selectionLength);
        switch (what)
        {
            case "bold": ApplyInline(MarkdownInlineFormat.Bold); return;
            case "italic": ApplyInline(MarkdownInlineFormat.Italic); return;
            case "strike": ApplyInline(MarkdownInlineFormat.Strike); return;
            case "inlinecode": ApplyInline(MarkdownInlineFormat.Code); return;
            case "link": OpenLinkEditor(); return;
            case "paragraph": if (HeadingLevel > 0) ApplyEdit(MarkdownEditing.ToggleHeading(text, start, length, HeadingLevel)); break;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6": ApplyEdit(MarkdownEditing.ToggleHeading(text, start, length, what[1] - '0')); break;
            case "bullet": ApplyEdit(MarkdownEditing.ToggleLine(text, start, length, MarkdownLineFormat.Bullet)); break;
            case "numbered": ApplyEdit(MarkdownEditing.ToggleLine(text, start, length, MarkdownLineFormat.Numbered)); break;
            case "task": ApplyEdit(MarkdownEditing.ToggleLine(text, start, length, MarkdownLineFormat.Task)); break;
            case "quote": ApplyEdit(MarkdownEditing.ToggleLine(text, start, length, MarkdownLineFormat.Quote)); break;
            case "codeblock": ApplyEdit(NoteEditorEngine.InsertCodeBlock(text, start, length, SelectedLanguageId)); break;
            case "table": ApplyEdit(MarkdownEditing.InsertTable(text, start, length)); break;
            case "rule": ApplyEdit(MarkdownEditing.InsertRule(text, start, length)); break;
        }
        RefreshFormatState();
    }

    private void ApplyInline(MarkdownInlineFormat format)
    {
        var edit = MarkdownEditing.ToggleInline(_content, _selectionStart, _selectionLength, format);
        var applied = !string.Equals(edit.Text, _content, StringComparison.Ordinal);
        Announce(applied ? null : "A seleção contém marcadores incompatíveis. Seleciona apenas texto simples para formatar.");
        if (applied) ApplyEdit(edit);
        else { RaiseEditorChanged(); }
    }

    /// <summary>Uma mensagem para o leitor de ecrã quando a vista recusa um gesto.</summary>
    public void ReportInlineFormattingResult(bool applied) =>
        Announce(applied ? null : "A seleção contém marcadores incompatíveis. Seleciona apenas texto simples para formatar.");

    private string? _statsFor;
    private string _statsText = "";

    /// <summary>«N palavras · M caracteres», discreto, por baixo do estado da nota.</summary>
    public string StatsText
    {
        get
        {
            if (!ReferenceEquals(_statsFor, _content))
            {
                var stats = MarkdownEditing.Count(_content);
                _statsText = $"{stats.Words:N0} {(stats.Words == 1 ? "palavra" : "palavras")} · {stats.Characters:N0} {(stats.Characters == 1 ? "caractere" : "caracteres")}";
                _statsFor = _content;
            }
            return _statsText;
        }
    }
}
