// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>A página das notas: uma lista e uma superfície de edição única sobre Markdown.</summary>
/// <remarks>
/// A nota é texto Markdown (o que se grava, cifrado). O editor é de painel único, com formatação ao vivo, como o da Web: o texto
/// é a única fonte de verdade e todas as edições são operações puras sobre ele (<see cref="NoteEditorEngine"/>); a vista só
/// desenha e traduz teclas. Nunca se reconstrói o texto a partir do que se vê.
/// </remarks>
public sealed partial class NotesViewModel : ObservableViewModel
{
    private readonly ShellViewModel _shell;
    private readonly SessionNoteService _notes;
    private readonly IUiDialogService _dialogs;
    private readonly PocketVault.Core.Security.IClipboardService? _clipboard;
    private readonly Func<TimeSpan>? _clipboardLifetime;
    private readonly PocketVault.Application.Notes.NoteExportService? _exports;
    private readonly IDocumentFilePicker? _picker;

    private Note? _open;
    private string _title = "", _content = "", _search = "";
    private bool _busy, _editorBusy, _reloadBusy, _dirty;
    private string? _error;

    public NotesViewModel(ShellViewModel shell, SessionNoteService notes, IUiDialogService dialogs,
        PocketVault.Core.Security.IClipboardService? clipboard = null, Func<TimeSpan>? clipboardLifetime = null,
        PocketVault.Application.Notes.NoteExportService? exports = null, IDocumentFilePicker? picker = null)
    {
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _notes = notes ?? throw new ArgumentNullException(nameof(notes));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _clipboard = clipboard;
        _clipboardLifetime = clipboardLifetime;
        _exports = exports;
        _picker = picker;

        NewCommand = new AsyncRelayCommand(_ => NewAsync(), _ => !IsBusy);
        OpenCommand = new AsyncRelayCommand((parameter, token) => OpenAsync(parameter, token), _ => !IsBusy);
        SaveCommand = new AsyncRelayCommand((_, token) => SaveAsync(token), _ => CanSave);
        DeleteCommand = new AsyncRelayCommand((_, token) => DeleteAsync(token), _ => IsOpen && !IsBusy);
        CloseCommand = new AsyncRelayCommand((_, token) => CloseAsync(token), _ => !IsBusy);
        FormatCommand = new RelayCommand(parameter => Format(parameter as string), CanFormat);
        UndoCommand = new RelayCommand(_ => Undo(), _ => CanUndo);
        RedoCommand = new RelayCommand(_ => Redo(), _ => CanRedo);
        ExportCommand = new AsyncRelayCommand((_, cancellationToken) => ExportAsync(cancellationToken), _ => IsOpen && !IsBusy && _exports is not null && _picker is not null);
        DuplicateCommand = new AsyncRelayCommand(_ => DuplicateAsync(), _ => IsOpen && !IsBusy);
    }

    public ObservableCollection<NoteListItem> Items { get; } = [];

    public AsyncRelayCommand NewCommand { get; }
    public AsyncRelayCommand OpenCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand DeleteCommand { get; }
    public AsyncRelayCommand CloseCommand { get; }
    public AsyncRelayCommand ExportCommand { get; }
    public AsyncRelayCommand DuplicateCommand { get; }
    public bool IsReadOnly => false;
    public bool CanEdit => !IsReadOnly && !IsBusy;


    /// <summary>«Última alteração», como na barra do topo. Vazio numa nota que ainda não existe.</summary>
    public string LastChanged => _open is null
        ? Loc.Get("Notes_AindaNaoGuardada")
        : Loc.Get("Notes_UltimaAlteracao0DdMM", _open.UpdatedUtc.ToLocalTime());

    public string Title
    {
        get => _title;
        set { if (Set(ref _title, value ?? "")) { Dirty(); } }
    }

    public string Content
    {
        get => _content;
        set { if (Set(ref _content, value ?? "")) { ContentReplacedExternally(); Dirty(); } }
    }

    /// <summary>
    /// A pesquisa filtra a lista pelo título e pela pasta. A caixa já existia e não fazia nada:
    /// o conteúdo continua fora da pesquisa, porque procurá-lo obrigava a decifrar todas as notas.
    /// </summary>
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value ?? "")) ApplyFilter(); }
    }

    public Guid? SelectedId => _open?.Id;

    /// <summary>O estado da nota no topo do editor, com as mesmas palavras da Web.</summary>
    public string StatusLine => HasUnsavedChanges ? Loc.Get("Notes_PorGuardar") : Loc.Get("Notes_SemAlteracoesPorGuardar");

    public bool HasNoResults => _all.Count > 0 && Items.Count == 0;

    private LoadingGate? _skeletonGate;
    private LoadingGate Loading => _skeletonGate ??= new LoadingGate(() => { Changed(nameof(ShowInitialLoading)); Changed(nameof(ShowEmptyState)); });
    /// <summary>O esqueleto da lista: só depois de o carregamento passar de ~150 ms e enquanto ainda não há notas.</summary>
    public bool ShowInitialLoading => Loading.IsVisible && !HasItems;
    /// <summary>O texto de lista vazia só aparece depois de o primeiro carregamento acabar, nunca durante ele.</summary>
    public bool ShowEmptyState => !HasItems && Loading.HasCompleted && !Loading.IsVisible;
    public int TotalCount => _all.Count;

    private readonly List<NoteListItem> _all = [];
    private long _sessionGeneration;
    private long _editorGeneration;
    private long _reloadGeneration;

    private void ApplyFilter()
    {
        var query = Search.Trim();
        Items.Clear();
        foreach (var item in _all.Where(item => query.Length == 0
            || item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || (item.Category?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false)))
            Items.Add(item);
        foreach (var name in new[] { nameof(HasItems), nameof(HasNoResults), nameof(TotalCount), nameof(ShowInitialLoading), nameof(ShowEmptyState) }) Changed(name);
    }

    public bool IsOpen => _open is not null || _isNew;
    public bool IsBusy => _busy;
    public bool HasUnsavedChanges { get => _dirty; private set { if (Set(ref _dirty, value)) NotifyCommands(); } }
    public string? Error { get => _error; private set { Set(ref _error, value); Changed(nameof(HasError)); } }
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasItems => Items.Count > 0;
    /// <summary>Guardar só está aceso quando há alguma coisa por guardar.</summary>
    public bool CanSave => IsOpen && !IsBusy && HasUnsavedChanges && !string.IsNullOrWhiteSpace(Title);

    private bool _isNew;

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        var session = _shell.Session;
        if (session is null || !session.IsUnlocked) { Clear(); return; }
        var sessionGeneration = _sessionGeneration;
        var reloadGeneration = ++_reloadGeneration;
        _reloadBusy = true;
        UpdateBusyState();
        Error = null;
        using var loading = Loading.Begin();
        try
        {
            var notes = await _notes.ReadNotesAsync(session, cancellationToken);
            if (!IsCurrentSession(session, sessionGeneration) || reloadGeneration != _reloadGeneration) return;
            _all.Clear();
            foreach (var note in notes.OrderByDescending(n => n.UpdatedUtc))
                _all.Add(new NoteListItem(note.Id, note.Title, note.Category, note.UpdatedUtc));
            ApplyFilter();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception) && IsCurrentSession(session, sessionGeneration) && reloadGeneration == _reloadGeneration)
        { Error = Loc.Get("Notes_NaoFoiPossivelLerAs"); }
        finally
        {
            if (sessionGeneration == _sessionGeneration && reloadGeneration == _reloadGeneration)
            {
                _reloadBusy = false;
                UpdateBusyState();
            }
        }
    }

    private async Task NewAsync()
    {
        if (IsBusy) return;
        var editorGeneration = _editorGeneration;
        // Como em abrir, duplicar e fechar: uma nota com alterações por guardar não se perde sem perguntar.
        if (!await ConfirmDiscardAsync()) return;
        if (IsBusy || editorGeneration != _editorGeneration) return;
        _editorGeneration++;
        _open = null;
        _isNew = true;
        Title = "";
        LoadContent("");
        HasUnsavedChanges = false;
        Error = null;
        NotifyOpenState();
    }

    /// <summary>
    /// Abre uma nota nova, por guardar, com o título e o conteúdo da atual. Nada é gravado aqui:
    /// a cópia só existe no cofre depois de «Guardar», .
    /// </summary>
    private async Task DuplicateAsync()
    {
        if (IsBusy || !IsOpen) return;
        var editorGeneration = _editorGeneration;
        var title = Title;
        var content = Content;
        if (!await ConfirmDiscardAsync()) return;
        if (IsBusy || editorGeneration != _editorGeneration) return;

        _editorGeneration++;
        _open = null;
        _isNew = true;
        Title = Loc.Get("Notes_0Copia", title);
        LoadContent(content);
        HasUnsavedChanges = true;
        Error = null;
        NotifyOpenState();
    }

    private async Task OpenAsync(object? parameter, CancellationToken cancellationToken)
    {
        if (parameter is not NoteListItem item) return;
        if (IsBusy) return;
        var session = _shell.Session;
        if (session is null || !session.IsUnlocked) return;
        var sessionGeneration = _sessionGeneration;
        var editorGeneration = _editorGeneration;
        if (!await ConfirmDiscardAsync()) return;
        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration || IsBusy) return;

        editorGeneration = ++_editorGeneration;
        _editorBusy = true;
        UpdateBusyState();
        Error = null;
        try
        {
            var note = await _notes.ReadNoteAsync(session, item.Id, cancellationToken);
            if (!IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration) return;
            if (note is null) { Error = Loc.Get("Notes_EssaNotaJaNaoExiste"); await ReloadAsync(); return; }
            _open = note;
            _isNew = false;
            _title = note.Title; Changed(nameof(Title));
            LoadContent(note.Content);
            HasUnsavedChanges = false;
            NotifyOpenState();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception) && IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
        { Error = Loc.Get("Notes_NaoFoiPossivelAbrirA"); }
        finally { if (sessionGeneration == _sessionGeneration && editorGeneration == _editorGeneration) { _editorBusy = false; UpdateBusyState(); } }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var session = _shell.Session;
        if (session is null || !session.IsUnlocked || !CanSave) return;
        var sessionGeneration = _sessionGeneration;
        var editorGeneration = _editorGeneration;
        var title = Title.Trim();
        var content = Content;
        var open = _open;
        _editorBusy = true;
        UpdateBusyState();
        Error = null;
        try
        {
            var now = DateTimeOffset.UtcNow;
            var saved = open is null
                ? await _notes.CreateNoteAsync(session, new Note(Guid.Empty, title, content, null, now, now), cancellationToken)
                : await _notes.UpdateNoteAsync(session, open with { Title = title, Content = content }, cancellationToken);
            if (!IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration) return;
            _open = saved;
            _isNew = false;
            HasUnsavedChanges = !string.Equals(Title.Trim(), title, StringComparison.Ordinal)
                || !string.Equals(Content, content, StringComparison.Ordinal);
            NotifyOpenState();
            await ReloadAsync();
            if (IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
                _shell.SetStatus(Loc.Get("Notes_NotaGuardada"));
        }
        catch (VaultConcurrencyException)
        {
            if (!IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration) return;
            // The note changed underneath this editor. Say so instead of overwriting: the other
            // version is as much the user's work as this one.
            Error = Loc.Get("Notes_EstaNotaFoiAlteradaNoutro");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception) && IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
        { Error = Loc.Get("Notes_NaoFoiPossivelGuardarA"); }
        finally { if (sessionGeneration == _sessionGeneration && editorGeneration == _editorGeneration) { _editorBusy = false; UpdateBusyState(); } }
    }

    private async Task DeleteAsync(CancellationToken cancellationToken)
    {
        var session = _shell.Session;
        if (IsBusy || session is null || !session.IsUnlocked || _open is null) return;
        var sessionGeneration = _sessionGeneration;
        var editorGeneration = _editorGeneration;
        var open = _open;
        if (!await _dialogs.ConfirmAsync(Loc.Get("Notes_ApagarANota0Esta", open.Title), confirmLabel: Loc.Get("Notes_ApagarNota"))) return;
        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration || IsBusy) return;

        _editorBusy = true;
        UpdateBusyState();
        Error = null;
        try
        {
            await _notes.DeleteNoteAsync(session, open.Id, open.Revision, cancellationToken);
            if (!IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration) return;
            await CloseInternalAsync();
            await ReloadAsync();
            if (IsCurrentSession(session, sessionGeneration)) _shell.SetStatus(Loc.Get("Notes_NotaApagada"));
        }
        catch (VaultConcurrencyException) { if (IsCurrentSession(session, sessionGeneration)) Error = Loc.Get("Notes_EstaNotaFoiAlteradaNoutro2"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception) && IsCurrentSession(session, sessionGeneration))
        { Error = Loc.Get("Notes_NaoFoiPossivelApagarA"); }
        finally { if (sessionGeneration == _sessionGeneration) { _editorBusy = false; UpdateBusyState(); } }
    }

    private async Task ExportAsync(CancellationToken cancellationToken)
    {
        if (_shell.Session is not { IsUnlocked: true } session || !IsOpen || _exports is null || _picker is null) return;
        var sessionGeneration = _sessionGeneration;
        var editorGeneration = _editorGeneration;
        if (!await _dialogs.ConfirmAsync(Loc.Get("Notes_AExportacaoGravaOTexto"),
            title: Loc.Get("Notes_ExportarNotaOuRascunho"), confirmLabel: Loc.Get("Documents_EscolherDestino"))) return;
        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration || IsBusy) return;
        var destination = _picker.PickExportDestination("nota.md");
        if (string.IsNullOrWhiteSpace(destination)) return;
        var now = DateTimeOffset.UtcNow;
        var note = new Note(Guid.Empty, Title, Content, null, now, now);
        _editorBusy = true;
        UpdateBusyState();
        try
        {
            try { await session.RunAsync(token => _exports.ExportAsync(note, destination, false, token), cancellationToken); }
            catch (PocketVault.Core.Documents.DocumentExportConflictException)
            {
                if (!await _dialogs.ConfirmAsync(Loc.Get("NotesTools_JaExisteUmFicheiroNesse"), confirmLabel: Loc.Get("Notes_Substituir"))) return;
                if (cancellationToken.IsCancellationRequested || !IsCurrentSession(session, sessionGeneration) || editorGeneration != _editorGeneration) return;
                await session.RunAsync(token => _exports.ExportAsync(note, destination, true, token), cancellationToken);
            }
            if (IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
                _shell.SetStatus(Loc.Get("Notes_MarkdownExportadoEmClaroO"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception) && IsCurrentSession(session, sessionGeneration) && editorGeneration == _editorGeneration)
        { Error = Loc.Get("NotesTools_NaoFoiPossivelExportarA"); }
        finally { if (sessionGeneration == _sessionGeneration && editorGeneration == _editorGeneration) { _editorBusy = false; UpdateBusyState(); } }
    }

    private async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (IsBusy) return;
        var editorGeneration = _editorGeneration;
        if (!await ConfirmDiscardAsync()) return;
        if (cancellationToken.IsCancellationRequested || IsBusy || editorGeneration != _editorGeneration) return;
        await CloseInternalAsync();
    }

    private Task CloseInternalAsync()
    {
        _editorGeneration++;
        _open = null;
        _isNew = false;
        _title = ""; Changed(nameof(Title));
        LoadContent("");
        HasUnsavedChanges = false;
        NotifyOpenState();
        return Task.CompletedTask;
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!HasUnsavedChanges) return true;
        // As mesmas palavras do diálogo de saída da Web (título, mensagem e botão).
        return await _dialogs.ConfirmAsync(Loc.Get("Notes_PerdesOQueEscrevesteContinuar"), title: Loc.Get("Notes_AlteracoesPorGuardar"), confirmLabel: Loc.Get("Import_Continuar"));
    }

    public void Clear()
    {
        _sessionGeneration++;
        _editorGeneration++;
        _reloadGeneration++;
        Loading.Reset();
        OpenCommand.Cancel(); SaveCommand.Cancel(); DeleteCommand.Cancel(); CloseCommand.Cancel(); ExportCommand.Cancel(); DuplicateCommand.Cancel();
        _editorBusy = false;
        _reloadBusy = false;
        UpdateBusyState();
        _all.Clear();
        Items.Clear();
        _open = null;
        _isNew = false;
        _title = ""; _search = ""; LoadContent("");
        // Ao bloquear nada do que se escreveu fica nas ferramentas do editor: procura, substituição, ligação e avisos.
        _isFindOpen = false; _isReplaceOpen = false; _findQuery = ""; _replaceWith = ""; _matches = []; _currentMatch = -1;
        _isLinkEditorOpen = false; _linkText = ""; _linkUrl = ""; _linkError = ""; _linkTarget = null;
        _inlineFormattingFeedback = null; _liveAnnouncement = null; _isShortcutMapOpen = false;
        _dirty = false;
        Error = null;
        foreach (var name in new[] { nameof(Title), nameof(Content), nameof(HasContent), nameof(Search), nameof(HasItems), nameof(HasNoResults), nameof(TotalCount), nameof(HasUnsavedChanges),
            nameof(IsFindOpen), nameof(FindQuery), nameof(ReplaceWith), nameof(FindStatus), nameof(IsLinkEditorOpen), nameof(LinkText), nameof(LinkUrl), nameof(LinkError),
            nameof(InlineFormattingFeedback), nameof(HasInlineFormattingFeedback), nameof(LiveAnnouncement), nameof(IsShortcutMapOpen) }) Changed(name);
        NotifyOpenState();
    }

    private void Dirty()
    {
        if (IsOpen) HasUnsavedChanges = true;
        NotifyCommands();
    }

    private void NotifyOpenState()
    {
        Changed(nameof(IsOpen));
        Changed(nameof(SelectedId));
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        Changed(nameof(CanSave));
        Changed(nameof(StatusLine));
        Changed(nameof(LastChanged));
        SaveCommand.NotifyCanExecuteChanged();
        NewCommand.NotifyCanExecuteChanged();
        OpenCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        CloseCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        Changed(nameof(IsReadOnly)); Changed(nameof(CanEdit));
        NotifyHistory();
        FormatCommand.NotifyCanExecuteChanged();
    }

    private void UpdateBusyState()
    {
        var isBusy = _editorBusy || _reloadBusy;
        if (Set(ref _busy, isBusy)) NotifyCommands();
    }

    private static bool IsExpected(Exception exception) =>
        exception is VaultLockedException or VaultFormatException or NoteFormatException
            or InvalidOperationException or IOException or UnauthorizedAccessException or OperationCanceledException;

    private bool IsCurrentSession(IVaultSession session, long generation) =>
        generation == _sessionGeneration && ReferenceEquals(_shell.Session, session) && session.IsUnlocked;
}
