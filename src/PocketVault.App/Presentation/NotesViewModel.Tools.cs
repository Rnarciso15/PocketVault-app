// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Application.Notes;
using PocketVault.Core.Notes;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// As ferramentas à volta do texto: procurar e substituir, o diálogo da ligação, o zoom, o modo de foco, o mapa de atalhos,
/// a tipografia opcional e a exportação em HTML. Trabalham sobre o texto Markdown inteiro (a única fonte de verdade);
/// cada alteração é <b>um</b> passo do desfazer, feito por <see cref="ApplyEdit"/>.
/// </summary>
public sealed partial class NotesViewModel
{
    private bool _isFindOpen, _isReplaceOpen, _findMatchCase, _findWholeWord;
    private string _findQuery = "", _replaceWith = "";
    private List<(int Start, int Length)> _matches = [];
    private int _currentMatch = -1;

    /// <summary>Pede à vista que mostre uma ocorrência (seleciona-a e rola até ela) sem tirar o foco à caixa de procura.</summary>
    public event Action<int, int>? FindRevealRequested;

    public bool IsFindOpen { get => _isFindOpen; private set { if (Set(ref _isFindOpen, value)) Changed(nameof(FindPanelTitle)); } }
    public bool IsReplaceOpen { get => _isReplaceOpen; set { if (Set(ref _isReplaceOpen, value)) Changed(nameof(FindPanelTitle)); } }
    public string FindPanelTitle => IsReplaceOpen ? Loc.Get("Notes_ProcurarESubstituir") : Loc.Get("Sharing_Procurar");

    public string FindQuery { get => _findQuery; set { if (Set(ref _findQuery, value ?? "")) RefreshFind(); } }
    public string ReplaceWith { get => _replaceWith; set => Set(ref _replaceWith, value ?? ""); }
    public bool FindMatchCase { get => _findMatchCase; set { if (Set(ref _findMatchCase, value)) RefreshFind(); } }
    public bool FindWholeWord { get => _findWholeWord; set { if (Set(ref _findWholeWord, value)) RefreshFind(); } }

    public int FindMatchCount => _matches.Count;
    public int CurrentMatchIndex => _currentMatch;

    /// <summary>«3 de 12», «Sem resultados» ou vazio sem procura.</summary>
    public string FindStatus => _findQuery.Length == 0 ? "" : _matches.Count == 0 ? Loc.Get("NotesTools_SemResultados")
        : Loc.Get("NotesTools_FindStatus", Math.Max(_currentMatch, 0) + 1, _matches.Count) + (_matches.Count >= NoteFind.MaximumMatches ? "+" : "");

    /// <summary>Ctrl+F (e Ctrl+H com <paramref name="replace"/>): abre o painel, com a seleção de uma linha como procura.</summary>
    public void OpenFind(bool replace)
    {
        if (!IsOpen || IsRawMode) return;
        if (_selectionLength is > 0 and <= 200 && _selectionStart + _selectionLength <= _content.Length)
        {
            var selected = _content.Substring(_selectionStart, _selectionLength);
            if (!selected.Contains('\n') && !selected.Contains('\r')) { _findQuery = selected; Changed(nameof(FindQuery)); }
        }
        IsFindOpen = true;
        if (replace) IsReplaceOpen = true;
        RefreshFind();
    }

    public void CloseFind()
    {
        if (!IsFindOpen) return;
        var target = _currentMatch >= 0 && _currentMatch < _matches.Count ? _matches[_currentMatch] : ((int, int)?)null;
        IsFindOpen = false;
        IsReplaceOpen = false;
        _matches = [];
        _currentMatch = -1;
        NotifyFind();
        // O foco volta ao texto, com a última ocorrência (ou o cursor de antes) selecionada.
        if (target is { } match) { _selectionStart = match.Item1; _selectionLength = match.Item2; }
        RaiseEditorChanged();
        EditorFocusRequested?.Invoke();
    }

    public void FindNext(bool backwards = false)
    {
        if (_matches.Count == 0) { NotifyFind(); if (FindStatus.Length > 0) Say(FindStatus); return; }
        _currentMatch = backwards
            ? (_currentMatch <= 0 ? _matches.Count - 1 : _currentMatch - 1)
            : (_currentMatch + 1) % _matches.Count;
        NotifyFind();
        FindRevealRequested?.Invoke(_matches[_currentMatch].Start, _matches[_currentMatch].Length);
        Say(FindStatus);
    }

    /// <summary>Substitui a ocorrência atual e passa à seguinte. Um passo.</summary>
    public bool ReplaceCurrent()
    {
        if (!CanChangeText || _currentMatch < 0 || _currentMatch >= _matches.Count) return false;
        var match = _matches[_currentMatch];
        if (match.Start + match.Length > _content.Length) { RefreshFind(); return false; }
        var resume = match.Start + _replaceWith.Length;
        var replaced = _content[..match.Start] + _replaceWith + _content[(match.Start + match.Length)..];
        if (!ApplyEdit(new MarkdownEdit(replaced, _selectionStart, _selectionLength))) return false;
        _history.Break();
        RefreshFind(keepPosition: false);
        _currentMatch = _matches.Count == 0 ? -1 : NextMatchAfter(resume);
        NotifyFind();
        if (_currentMatch >= 0) FindRevealRequested?.Invoke(_matches[_currentMatch].Start, _matches[_currentMatch].Length);
        Say(_matches.Count == 0 ? Loc.Get("NotesTools_SubstituidaNaoHaMaisOcorrencias") : Loc.Get("NotesTools_Substituida0", FindStatus));
        return true;
    }

    private int NextMatchAfter(int offset)
    {
        for (var i = 0; i < _matches.Count; i++) if (_matches[i].Start >= offset) return i;
        return 0;
    }

    /// <summary>Substitui todas as ocorrências. Um só Ctrl+Z desfaz tudo.</summary>
    public int ReplaceAll()
    {
        if (!CanChangeText || _findQuery.Length == 0 || _matches.Count == 0) return 0;
        var (text, count) = NoteFind.ReplaceAll(_content, _findQuery, _replaceWith, new NoteFindOptions(_findMatchCase, _findWholeWord));
        if (count == 0 || !ApplyEdit(new MarkdownEdit(text, Math.Min(_selectionStart, text.Length), 0))) return 0;
        _history.Break();
        Say(count == 1 ? Loc.Get("NotesTools_Substituida1Ocorrencia") : Loc.Get("NotesTools_Substituidas0Ocorrencias", count));
        return count;
    }

    private void RefreshFind(bool keepPosition = true)
    {
        if (!_isFindOpen)
        {
            if (_matches.Count > 0) { _matches = []; _currentMatch = -1; }
            NotifyFind();
            return;
        }
        var previous = keepPosition && _currentMatch >= 0 && _currentMatch < _matches.Count ? _matches[_currentMatch] : ((int, int)?)null;
        _matches = NoteFind.FindAll(_content, _findQuery, new NoteFindOptions(_findMatchCase, _findWholeWord));
        if (_matches.Count == 0) _currentMatch = -1;
        else if (previous is { } match) _currentMatch = NextMatchAfter(match.Item1);
        else _currentMatch = NextMatchAfter(_selectionStart);
        NotifyFind();
    }

    private void NotifyFind()
    {
        Changed(nameof(FindStatus));
        Changed(nameof(FindMatchCount));
        Changed(nameof(CurrentMatchIndex));
    }

    // --- Ligações (Ctrl+K) -------------------------------------------------------------------------------------------------

    private bool _isLinkEditorOpen;
    private string _linkText = "", _linkUrl = "", _linkError = "";
    private (int Start, int Length, bool Existing)? _linkTarget;

    public bool IsLinkEditorOpen { get => _isLinkEditorOpen; private set => Set(ref _isLinkEditorOpen, value); }
    public string LinkText { get => _linkText; set => Set(ref _linkText, value ?? ""); }
    public string LinkUrl { get => _linkUrl; set { if (Set(ref _linkUrl, value ?? "")) LinkError = ""; } }
    public string LinkError { get => _linkError; private set { if (Set(ref _linkError, value ?? "")) Changed(nameof(HasLinkError)); } }
    public bool HasLinkError => _linkError.Length > 0;
    public bool CanRemoveLink => _linkTarget is { Existing: true };

    /// <summary>Abre o diálogo da ligação: com a ligação sob o cursor (para editar) ou com a seleção como texto.</summary>
    public bool OpenLinkEditor()
    {
        if (!CanFormatInline) return false;
        var start = Math.Clamp(_selectionStart, 0, _content.Length);
        var length = Math.Clamp(_selectionLength, 0, _content.Length - start);
        if (LinkAt(_content, start) is { } link)
        {
            _linkTarget = (link.Start, link.Length, true);
            _linkText = link.Text;
            _linkUrl = link.Url;
        }
        else
        {
            _linkTarget = (start, length, false);
            _linkText = _content.Substring(start, length);
            _linkUrl = "";
        }
        _linkError = "";
        foreach (var name in new[] { nameof(LinkText), nameof(LinkUrl), nameof(LinkError), nameof(HasLinkError), nameof(CanRemoveLink) }) Changed(name);
        IsLinkEditorOpen = true;
        return true;
    }

    /// <summary>Valida e aplica: http, https ou mailto (um endereço sem esquema com ponto recebe https://).</summary>
    public bool ApplyLinkEditor()
    {
        if (_linkTarget is not { } target) { CancelLinkEditor(); return false; }
        var candidate = _linkUrl.Trim();
        if (candidate.Length > 0 && !candidate.Contains(':') && candidate.Contains('.') && !candidate.Contains(' ')) candidate = "https://" + candidate;
        var url = MarkdownEditing.CleanLinkTarget(candidate);
        if (url is null) { LinkError = Loc.Get("NotesTools_EnderecoInvalidoUsaHttpHttps"); return false; }
        var label = _linkText.Replace('\n', ' ').Replace('\r', ' ').Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Trim();
        if (label.Length == 0) label = candidate;
        var markdown = $"[{label}]({url})";
        var start = Math.Clamp(target.Start, 0, _content.Length);
        var length = Math.Clamp(target.Length, 0, _content.Length - start);
        IsLinkEditorOpen = false;
        _linkTarget = null;
        ApplyEdit(new MarkdownEdit(_content[..start] + markdown + _content[(start + length)..], start + markdown.Length, 0));
        EditorFocusRequested?.Invoke();
        return true;
    }

    public bool RemoveLink()
    {
        if (_linkTarget is not { Existing: true } target) return false;
        var link = LinkAt(_content, target.Start);
        IsLinkEditorOpen = false;
        _linkTarget = null;
        if (link is null) return false;
        ApplyEdit(new MarkdownEdit(_content[..link.Value.Start] + link.Value.Text + _content[(link.Value.Start + link.Value.Length)..], link.Value.Start + link.Value.Text.Length, 0));
        EditorFocusRequested?.Invoke();
        return true;
    }

    public void CancelLinkEditor()
    {
        IsLinkEditorOpen = false;
        _linkTarget = null;
        RaiseEditorChanged();
        EditorFocusRequested?.Invoke();
    }

    /// <summary>A ligação <c>[texto](url)</c> que contém a posição (no texto todo), com onde começa e quanto mede.</summary>
    internal static (int Start, int Length, string Text, string Url)? LinkAt(string text, int position)
    {
        position = Math.Clamp(position, 0, text.Length);
        var lineStart = position == 0 ? 0 : text.LastIndexOfAny(['\n', '\r'], position - 1) + 1;
        var lineEnd = text.AsSpan(position).IndexOfAny('\r', '\n') is var at and >= 0 ? position + at : text.Length;
        var raw = text[lineStart..lineEnd];
        var column = position - lineStart;
        (int, int, string, string)? found = null;
        void Visit(IEnumerable<LiveInline> nodes)
        {
            foreach (var node in nodes)
            {
                if (found is not null) return;
                if (node.Kind == LiveInlineKind.Link && column >= node.Start && column <= node.End)
                {
                    found = (lineStart + node.Start, node.End - node.Start, raw[node.OpenEnd..node.CloseStart], raw[(node.CloseStart + 2)..(node.End - 1)]);
                    return;
                }
                Visit(node.Children);
            }
        }
        Visit(LiveMarkdown.ParseInlines(raw));
        return found;
    }

    // --- Preferências, zoom, foco, atalhos -------------------------------------------------------------------------------

    private INoteEditorPreferencesStore? _preferencesStore;
    private NoteEditorPreferences _preferences = new();
    private bool _isFocusMode, _isShortcutMapOpen;

    /// <summary>Liga o ficheiro de preferências locais (raiz de composição). Sem ele, ficam só em memória.</summary>
    public void UsePreferences(INoteEditorPreferencesStore store)
    {
        _preferencesStore = store ?? throw new ArgumentNullException(nameof(store));
        try { _preferences = store.Load().Normalized(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { _preferences = new(); }
        Changed(nameof(EditorZoom)); Changed(nameof(UseSmartTypography)); Changed(nameof(ZoomText));
    }

    private void SavePreferences(NoteEditorPreferences preferences)
    {
        _preferences = preferences.Normalized();
        try { _preferencesStore?.Save(_preferences); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* não sensível: fica em memória */ }
    }

    public bool UseSmartTypography
    {
        get => _preferences.SmartTypography;
        set
        {
            if (_preferences.SmartTypography == value) return;
            SavePreferences(_preferences with { SmartTypography = value });
            Changed(nameof(UseSmartTypography));
            Say(value ? Loc.Get("NotesTools_AspasETravessoesTipograficosLigados") : Loc.Get("NotesTools_AspasETravessoesTipograficosDesligad"));
        }
    }

    /// <summary>O zoom do texto do editor (80 % a 200 %). Preferência local, não sensível.</summary>
    public double EditorZoom
    {
        get => _preferences.Zoom;
        set
        {
            var zoom = new NoteEditorPreferences(value).Normalized().Zoom;
            if (Math.Abs(zoom - _preferences.Zoom) < 0.001) return;
            SavePreferences(_preferences with { Zoom = zoom });
            Changed(nameof(EditorZoom));
            Changed(nameof(ZoomText));
        }
    }

    public string ZoomText => $"{Math.Round(EditorZoom * 100):0} %";

    public void ZoomIn() => EditorZoom = Math.Round(EditorZoom + NoteEditorPreferences.ZoomStep, 2);
    public void ZoomOut() => EditorZoom = Math.Round(EditorZoom - NoteEditorPreferences.ZoomStep, 2);
    public void ZoomReset() => EditorZoom = 1.0;

    private RelayCommand? _zoomCommand;
    public RelayCommand ZoomCommand => _zoomCommand ??= new RelayCommand(parameter =>
    {
        switch (parameter as string) { case "in": ZoomIn(); break; case "out": ZoomOut(); break; default: ZoomReset(); break; }
        Say(Loc.Get("NotesTools_TextoA0", ZoomText));
    });

    public bool IsFocusMode
    {
        get => _isFocusMode;
        set { if (Set(ref _isFocusMode, value)) Say(value ? Loc.Get("NotesTools_ModoDeFocoLigado") : Loc.Get("NotesTools_ModoDeFocoDesligado")); }
    }

    public bool IsShortcutMapOpen { get => _isShortcutMapOpen; set => Set(ref _isShortcutMapOpen, value); }

    public IReadOnlyList<NoteShortcutEntry> ShortcutMap => NoteShortcuts.Map;

    private AsyncRelayCommand? _exportHtmlCommand;
    public AsyncRelayCommand ExportHtmlCommand => _exportHtmlCommand ??= new AsyncRelayCommand((_, token) => ExportHtmlAsync(token),
        _ => IsOpen && !IsBusy && _exports is not null && _picker is not null);

    /// <summary>
    /// Resolve imagens <c>pv-doc:</c> já decifradas para embutir no HTML. Enquanto as imagens não existem
    /// no Desktop fica por ligar e a exportação escreve só o texto alternativo.
    /// </summary>
    public Func<string, NoteHtmlImage?>? HtmlImageResolver { get; set; }

    private async Task ExportHtmlAsync(CancellationToken cancellationToken)
    {
        if (_shell.Session is not { IsUnlocked: true } session || !IsOpen || _exports is null || _picker is null) return;
        var sessionGeneration = _sessionGeneration;
        var editorGeneration = _editorGeneration;
        if (!await _dialogs.ConfirmAsync(Loc.Get("NotesTools_AExportacaoGravaANota"),
            title: Loc.Get("NotesTools_ExportarNotaEmHTML"), confirmLabel: Loc.Get("Documents_EscolherDestino"))) return;
        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration || IsBusy) return;

        Func<string, NoteHtmlImage?>? images = null;
        if (HtmlImageResolver is { } resolver && NoteHtmlExport.ImageReferences(Content).Count > 0
            && await _dialogs.ConfirmAsync(Loc.Get("NotesTools_ANotaTemImagensInclui"),
                title: Loc.Get("NotesTools_IncluirImagens"), confirmLabel: Loc.Get("NotesTools_IncluirImagens2")))
            images = resolver;
        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration || IsBusy) return;

        var destination = _picker.PickExportDestination("nota.html");
        if (string.IsNullOrWhiteSpace(destination)) return;
        var now = DateTimeOffset.UtcNow;
        var note = new Note(Guid.Empty, Title, Content, null, now, now);
        _editorBusy = true;
        UpdateBusyState();
        try
        {
            try { await session.RunAsync(token => _exports.ExportHtmlAsync(note, destination, false, images, token), cancellationToken); }
            catch (PocketVault.Core.Documents.DocumentExportConflictException)
            {
                if (!await _dialogs.ConfirmAsync(Loc.Get("NotesTools_JaExisteUmFicheiroNesse"), confirmLabel: Loc.Get("Notes_Substituir"))) return;
                if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration) return;
                await session.RunAsync(token => _exports.ExportHtmlAsync(note, destination, true, images, token), cancellationToken);
            }
            if (IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
                _shell.SetStatus(Loc.Get("NotesTools_HTMLExportadoEmClaroO"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception) && IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
        { Error = Loc.Get("NotesTools_NaoFoiPossivelExportarA"); }
        finally { if (sessionGeneration == _sessionGeneration && editorGeneration == _editorGeneration) { _editorBusy = false; UpdateBusyState(); } }
    }
}
