// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Input;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;
namespace PocketVault.App.Presentation;
/// <summary>One shared editor, draft and list workspace for Entries, Favorites and Categories.</summary>
public sealed partial class EntriesWorkspaceViewModel : ObservableViewModel
{
    private readonly ShellViewModel _shell;
    private readonly SessionVaultService _entries;
    private readonly IClipboardService _clipboard;
    private readonly IEntryDraftStore _drafts;
    private readonly IUiDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly IExternalUriLauncher _uriLauncher;
    private IVaultSession? _session => _shell.Session;
    private bool IsUnlocked => _shell.IsUnlocked;
    private string Section => _shell.Section;
    private string Status { set { _shell.SetStatus(value); Changed(nameof(EditorStatus)); } }
    private Task LockAsync() => _shell.LockAsync();
    private void OnPropertyChanged(string name) => Changed(name);
    private int _loadGeneration;
    private int _busy;
    private bool _isLoadingVisible;
    private string? _loadError;
    public bool IsBusy => _busy != 0;
    public bool CanEdit => !IsBusy;
    public bool IsLoadingVisible { get => _isLoadingVisible; private set { if (Set(ref _isLoadingVisible, value)) RefreshFolderRows(); } }
    public string? LoadError { get => _loadError; private set { Set(ref _loadError, value); Changed(nameof(HasLoadError)); Changed(nameof(IsVaultEmpty)); Changed(nameof(HasNoResults)); RefreshFolderRows(); } }
    public bool HasLoadError => !string.IsNullOrEmpty(LoadError);
    public bool HasEntries => Entries.Count > 0;
    public bool IsVaultEmpty => !IsLoadingVisible && !HasLoadError && !HasEntries && TotalEntryCount == 0;
    public bool HasNoResults => !IsLoadingVisible && !HasLoadError && !HasEntries && TotalEntryCount > 0;
    public int TotalEntryCount { get; private set; }
    public string CountSummary => TotalEntryCount == 1 ? Loc.Get("EntriesWorkspace_1PalavraPasseNoCofre") : Loc.Get("EntriesWorkspace_0PalavrasPasseNoCofre", TotalEntryCount);
    private async Task RunEditorAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        Changed(nameof(IsBusy)); Changed(nameof(CanEdit)); NotifyAttachments();
        try { await action(cancellationToken); }
        finally { Interlocked.Exchange(ref _busy, 0); Changed(nameof(IsBusy)); Changed(nameof(CanEdit)); NotifyAttachments(); }
    }
    private bool _updatingCategories;
    private bool _isCreating;
    private LoginEntry? _selectedEntry;
    private CancellationTokenSource? _revealExpiry;
    private CancellationTokenSource? _searchDebounce;
    private const int SearchDebounceMilliseconds = 250;
    private string _search = "", _categoryFilter = Loc.Get("EntriesWorkspace_Todas"), _revealedPassword = "";
    private string? _renameSource;
    private string _renameTarget = "";
    /// <summary>The clipboard lifetime is read through a function, not captured: a change in Segurança must apply to the next copy.</summary>
    private readonly Func<TimeSpan> _clipboardLifetime;

    public EntriesWorkspaceViewModel(ShellViewModel shell, SessionVaultService entries, IClipboardService clipboard, IEntryDraftStore drafts, IUiDialogService dialogs, INavigationService navigation, IExternalUriLauncher uriLauncher, Func<TimeSpan>? clipboardLifetime = null, IDocumentGateway? documents = null, IDocumentFilePicker? documentPicker = null)
    {
        _shell = shell; _entries = entries; _clipboard = clipboard; _drafts = drafts; _dialogs = dialogs; _navigation = navigation; _uriLauncher = uriLauncher;
        _clipboardLifetime = clipboardLifetime ?? (() => new PocketVault.Core.Security.AutoLockSettings().ClipboardLifetime);
        InitializeFolderPresentation();
        InitializeAttachments(documents, documentPicker);
        Draft.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(EntryDraft.Name) or null) OnPropertyChanged(nameof(EditorTitle));
            if (args.PropertyName is nameof(EntryDraft.Url) or null) OnPropertyChanged(nameof(HasValidWebsite));
        };
        OpenCategoryCommand = new AsyncRelayCommand(async item =>
        {
            var name = item switch { FolderRowItem row => row.Name, CategorySummary category => category.Name, string value => value, _ => null };
            if (name is null) return;
            await _shell.NavigateAsync("Acesso rápido");
            if (_shell.Section is "Acesso rápido") _shell.Favorites.Category = name == Loc.Get("EntriesWorkspace_Todas") ? Loc.Get("EntriesWorkspace_Todos") : name;
        });
        SaveEntryCommand = new AsyncRelayCommand((_, token) => RunEditorAsync(ct => SaveEntryAsync(cancellationToken: ct), token));
        SelectEntryCommand = new AsyncRelayCommand((item, token) => RunEditorAsync(ct => SelectEntryAsync(item, ct), token));
        NewEntryCommand = new AsyncRelayCommand((_, token) => RunEditorAsync(ct => NewEntryAsync(ct), token));
        DeleteEntryCommand = new AsyncRelayCommand((_, token) => RunEditorAsync(DeleteEntryAsync, token), confirm: _ => DeleteUndoWindow is null ? ConfirmDeleteAsync() : Task.FromResult(true));
        UndoDeleteCommand = new AsyncRelayCommand(_ => UndoDeleteAsync(), _ => HasPendingDelete);
        DiscardEntryCommand = new RelayCommand(_ => { if (!IsBusy) { DiscardEntry(); EditorCompleted?.Invoke(this, EventArgs.Empty); } });
        CopySelectedPasswordCommand = new AsyncRelayCommand(_ => CopySelectedPasswordAsync());
        CopyUsernameCommand = new AsyncRelayCommand(_ => CopyUsernameAsync());
        RenameCategoryCommand = new AsyncRelayCommand(async (_, token) => _lastRenameSucceeded = await RenameCategoryAsync(token), _ => CanRenameCategory);
        CopyWebsiteCommand = new AsyncRelayCommand(_ => CopyWebsiteAsync());
        OpenWebsiteCommand = new RelayCommand(_ => OpenWebsite());
        QuickGeneratePasswordCommand = new RelayCommand(_ => GenerateQuickPassword());
        CheckPwnedCommand = new AsyncRelayCommand(_ => CheckPwnedAsync());
        RevealPasswordCommand = new AsyncRelayCommand(_ => RevealPasswordAsync());
    }
    public AsyncRelayCommand SaveEntryCommand { get; }
    public AsyncRelayCommand SelectEntryCommand { get; }
    public AsyncRelayCommand NewEntryCommand { get; }
    public AsyncRelayCommand DeleteEntryCommand { get; }
    public AsyncRelayCommand UndoDeleteCommand { get; }

    /// <summary>
    /// Janela de anulação ao eliminar (guia de qualidade §3). Com valor, eliminar não pergunta: a password some das listas, aparece
    /// «Anular» e a eliminação só chega ao cofre quando a janela termina. Sem valor mantém-se o diálogo de confirmação.
    /// Bloquear o cofre ou fechá-lo durante a janela DESCARTA a eliminação: nada foi apagado e a password continua lá.
    /// </summary>
    public TimeSpan? DeleteUndoWindow { get; set; }
    private PendingDeletion? _pending;
    private readonly HashSet<Guid> _hiddenIds = [];
    /// <summary>Ids escondidos das listas enquanto a eliminação pode ainda ser anulada.</summary>
    public IReadOnlySet<Guid> HiddenEntryIds => _hiddenIds;
    public bool HasPendingDelete => _pending is not null;
    public string PendingDeleteText => _pending is null ? "" : Loc.Get("EntriesWorkspace_0Apagada", _pending.Name);
    private sealed record PendingDeletion(Guid Id, long Revision, string Name, IVaultSession Session, CancellationTokenSource Timer);
    public ICommand DiscardEntryCommand { get; }
    public AsyncRelayCommand CopySelectedPasswordCommand { get; }
    public AsyncRelayCommand CopyUsernameCommand { get; }
    public AsyncRelayCommand CopyWebsiteCommand { get; }
    public ICommand OpenWebsiteCommand { get; }
    public ICommand QuickGeneratePasswordCommand { get; }

    /// <summary>Verificação opcional de passwords expostas (ADR-0113). Nula quando a composição não a oferece.</summary>
    public PocketVault.Application.Security.PwnedPasswordChecker? PwnedChecker
    {
        get => _pwnedChecker;
        set { _pwnedChecker = value; OnPropertyChanged(nameof(CanCheckPwned)); }
    }
    private PocketVault.Application.Security.PwnedPasswordChecker? _pwnedChecker;
    public bool CanCheckPwned => PwnedChecker is not null;
    public AsyncRelayCommand CheckPwnedCommand { get; }
    private bool _pwnedConsented;

    /// <summary>
    /// Por ação explícita: confirma na primeira vez (por sessão do cofre) o que sai do computador, calcula o SHA-1 localmente e
    /// envia só os 5 primeiros caracteres. Falha fechada: um erro nunca é apresentado como «segura».
    /// </summary>
    public async Task CheckPwnedAsync()
    {
        if (!IsUnlocked || PwnedChecker is null) return;
        var password = Draft.Password;
        if (string.IsNullOrEmpty(password)) { Status = Loc.Get("EntriesWorkspace_EscreveOuGeraPrimeiroUma"); return; }
        if (!_pwnedConsented)
        {
            if (!await _dialogs.ConfirmAsync(Loc.Get("EntriesWorkspace_VaiSerPedidoAUm"),
                    title: Loc.Get("EntriesWorkspace_VerificarSeEstaExposta"), confirmLabel: Loc.Get("UpdatePopover_Verificar"))) return;
            _pwnedConsented = true;
        }
        Status = Loc.Get("EntriesWorkspace_AVerificar");
        try
        {
            var result = await PwnedChecker.CheckAsync(password);
            Status = result.IsExposed
                ? Loc.Get("EntriesWorkspace_EstaPalavraPasseJaApareceu", result.Count)
                : Loc.Get("EntriesWorkspace_NaoFoiEncontradaEmFugas");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or TaskCanceledException or OperationCanceledException)
        { Status = Loc.Get("EntriesWorkspace_NaoFoiPossivelVerificarAgora"); }
    }
    public AsyncRelayCommand RevealPasswordCommand { get; }
    public ObservableCollection<EntryListItem> Entries { get; } = [];
    public ObservableCollection<string> Categories { get; } = [];
    public ObservableCollection<string> EntryCategories { get; } = [];
    public ObservableCollection<CategorySummary> CategorySummaries { get; } = [];

    /// <summary>
    /// Renaming a folder rewrites the folder field of every password in it. Folders are not stored on their own (a bare
    /// folder name would sit in the plain-JSON settings file and say more about the owner than the vault is willing to).
    /// </summary>
    public string? RenameSource { get => _renameSource; set { if (Set(ref _renameSource, value)) { if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(RenameTarget)) RenameTarget = value; RenameCategoryCommand.NotifyCanExecuteChanged(); } } }
    public string RenameTarget { get => _renameTarget; set { if (Set(ref _renameTarget, value)) RenameCategoryCommand.NotifyCanExecuteChanged(); } }
    public AsyncRelayCommand RenameCategoryCommand { get; }
    private bool CanRenameCategory => !IsBusy && _session is not null && !string.IsNullOrWhiteSpace(RenameSource) && !string.IsNullOrWhiteSpace(RenameTarget);

    private async Task<bool> RenameCategoryAsync(CancellationToken cancellationToken = default)
    {
        var session = _session;
        var source = RenameSource;
        var target = (RenameTarget ?? "").Trim();
        if (session is null || string.IsNullOrWhiteSpace(source) || target.Length == 0) return false;
        if (string.Equals(source, target, StringComparison.CurrentCulture)) { Status = Loc.Get("EntriesWorkspace_ONomeNovoEIgual"); return false; }
        if (target.Length > LoginEntryLimits.Category)
        {
            Status = DescribeLimit(new LoginEntryLimitViolation(LoginEntryField.Category, LoginEntryLimits.Category, target.Length));
            return false;
        }

        try
        {
            var affected = (await _entries.ReadEntriesAsync(session, cancellationToken))
                .Where(entry => string.Equals(entry.Category, source, StringComparison.CurrentCultureIgnoreCase))
                .ToArray();
            if (cancellationToken.IsCancellationRequested || !ReferenceEquals(session, _session) || !session.IsUnlocked) return false;
            if (affected.Length == 0) { Status = Loc.Get("EntriesWorkspace_EssaPastaJaNaoExiste"); await ReloadEntriesAsync(); return false; }

            if (cancellationToken.IsCancellationRequested || !ReferenceEquals(session, _session) || !session.IsUnlocked) return false;
            var renamed = await _entries.UpdateEntriesAsync(session,
                affected.Select(entry => entry with { Category = target }).ToArray(), cancellationToken);
            if (!ReferenceEquals(session, _session) || !session.IsUnlocked) return false;

            RenameSource = null; RenameTarget = "";
            FolderRenamed?.Invoke(source, target);
            Status = Loc.Get("Entries_FolderRenamed", target, renamed.Count, Loc.Get(renamed.Count == 1 ? "Entries_PasswordMovedOne" : "Entries_PasswordMovedMany"));
            await _shell.RefreshEntriesAsync();
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _session is null || !_session.IsUnlocked) { }
        catch (VaultLockedException) { if (_session is not null && !_session.IsUnlocked) await LockAsync(); }
        catch (VaultConcurrencyException) { Status = Loc.Get("EntriesWorkspace_AlgumaDestasPalavrasPasseMudou"); }
        catch (Exception ex) when (ex is VaultFormatException or IOException or UnauthorizedAccessException) { Status = Loc.Get("EntriesWorkspace_NaoFoiPossivelMudarO"); }
        return false;
    }
    public EntryDraft Draft => _drafts.Draft;
    public event EventHandler? EditorChanged;
    public event EventHandler? EditorRequested;
    public event EventHandler? EditorCompleted;
    public AsyncRelayCommand OpenCategoryCommand { get; }
    public string EditorStatus => _shell.Status;
    public event EventHandler? Locked;
    /// <summary>Presentation-only handoff to the active PasswordBox; never persisted or logged.</summary>
    public event Action<string>? PasswordGenerated;
    public string Search { get => _search; set { if (Set(ref _search, value)) ScheduleSearchReload(); } }
    public string CategoryFilter { get => _categoryFilter; set { if (!_updatingCategories && value is not null && Set(ref _categoryFilter, value)) _ = ReloadEntriesSafeAsync(); } }
    public EntryListItem? SelectedItem { get; private set; }
    public bool HasSelectedEntry => _selectedEntry is not null;
    /// <summary>A entrada selecionada, na forma que a partilha cifra; nula sem seleção. As notas não seguem. Não regista nem guarda o conteúdo.</summary>
    internal PocketVault.Application.Sharing.SharedCredential? CurrentSharedCredential() =>
        _selectedEntry is { } e ? new PocketVault.Application.Sharing.SharedCredential(e.Name, e.Username, e.Password, e.Url, null) : null;
    public bool IsCreating => _isCreating;
    public bool ShowEditor => _isCreating || HasSelectedEntry;
    public bool ShowEditorPlaceholder => !ShowEditor;
    public string DiscardLabel => _isCreating ? Loc.Get("Main_Cancelar") : Loc.Get("Documents_Descartar");
    public bool HasValidWebsite => TryGetWebsite(out _);
    public string EditorTitle => string.IsNullOrWhiteSpace(Draft.Name) ? Loc.Get("Main_AdicionarPalavraPasse") : Draft.Name;
    /// <summary>O título do diálogo do editor: diz o que se está a fazer, não o nome que se está a escrever.</summary>
    public string EditorHeading => _isCreating || _selectedEntry is null ? Loc.Get("Categories_NovaPalavraPasse") : Loc.Get("Favorites_EditarPalavraPasse");
    public string RevealedPassword { get => _revealedPassword; private set => Set(ref _revealedPassword, value); }
    public bool IsPasswordRevealed => !string.IsNullOrEmpty(RevealedPassword);
    public void CaptureDraftPassword(string password) { if (IsUnlocked && !IsBusy) Draft.Password = password; }
    public void Clear()
    {
        _pwnedConsented = false;
        SaveEntryCommand.Cancel(); SelectEntryCommand.Cancel(); NewEntryCommand.Cancel(); DeleteEntryCommand.Cancel(); RenameCategoryCommand.Cancel();
        DiscardPendingDelete();
        ResetAttachments();
        ++_loadGeneration;
        _searchDebounce?.Cancel(); _searchDebounce?.Dispose(); _searchDebounce = null;
        _revealExpiry?.Cancel(); _revealExpiry?.Dispose(); _revealExpiry = null;
        _selectedEntry = null; SelectedItem = null; _isCreating = false; TotalEntryCount = 0; _drafts.Discard(); RevealedPassword = "";
        Entries.Clear(); EntryCategories.Clear(); Categories.Clear(); CategorySummaries.Clear(); IsLoadingVisible = false; LoadError = null;
        _search = ""; _categoryFilter = Loc.Get("EntriesWorkspace_Todas");
        FolderSearch = ""; RenameSource = null; RenameTarget = "";
        foreach (var name in new[] { nameof(Search), nameof(CategoryFilter), nameof(SelectedItem), nameof(HasSelectedEntry), nameof(IsCreating), nameof(ShowEditor), nameof(ShowEditorPlaceholder), nameof(HasValidWebsite), nameof(EditorTitle), nameof(IsPasswordRevealed), nameof(HasEntries), nameof(IsVaultEmpty), nameof(HasNoResults), nameof(TotalEntryCount), nameof(CountSummary) }) Changed(name);
        Locked?.Invoke(this, EventArgs.Empty);
    }
    public async Task SaveEntryAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        if (_session is null) { Status = Loc.Get("EntriesWorkspace_DesbloqueiaOCofrePrimeiro"); return; } if (string.IsNullOrWhiteSpace(Draft.Name)) { Status = Loc.Get("EntriesWorkspace_DaUmNomeAEsta"); return; }
        var input = Draft.Password; if (_selectedEntry is null && string.IsNullOrEmpty(input)) { Status = Loc.Get("EntriesWorkspace_IntroduzUmaPalavraPasse"); return; }
        try
        {
            var session = _session;
            var password = string.IsNullOrEmpty(input) ? _selectedEntry!.Password : input;
            var entry = new LoginEntry(_selectedEntry?.Id ?? Guid.Empty, Draft.Name.Trim(), Draft.Username.Trim(), password, Draft.Url.Trim(), Draft.Notes, string.IsNullOrWhiteSpace(Draft.Category) ? null : Draft.Category.Trim(), ParseTags(Draft.Tags), Draft.IsFavorite, _selectedEntry?.Revision ?? 0);
            if (LoginEntryLimits.FindViolation(entry) is { } violation) { Status = DescribeLimit(violation); return; }
            var saved = _selectedEntry is null ? await _entries.CreateEntryAsync(session, entry, cancellationToken) : await _entries.UpdateEntryAsync(session, entry, cancellationToken); if (!ReferenceEquals(session, _session) || !session.IsUnlocked) return; ResetAttachments(); _selectedEntry = saved; _isCreating = false; Draft.Password = ""; _drafts.MarkClean(); EditorChanged?.Invoke(this, EventArgs.Empty); Status = Loc.Get("EntriesWorkspace_PalavraPasseGuardada"); NotifyEditorState(); await RefreshAttachmentsAsync(); EditorCompleted?.Invoke(this, EventArgs.Empty);
            try { await _shell.RefreshEntriesAsync(); if (_shell.Favorites.HasLoadError || HasLoadError) Status = Loc.Get("EntriesWorkspace_PalavraPasseGuardadaMasNao"); }
            catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException) { Status = Loc.Get("EntriesWorkspace_PalavraPasseGuardadaMasNao"); }
        }
        catch (VaultLockedException) { if (_session is not null && !_session.IsUnlocked) await LockAsync(); } catch (VaultConcurrencyException) { Status = Loc.Get("EntriesWorkspace_EstaPalavraPasseFoiAlterada"); } catch (Exception ex) when (ex is VaultFormatException or IOException or UnauthorizedAccessException) { Status = Loc.Get("EntriesWorkspace_NaoFoiPossivelGuardarAs"); }
    }
    public async Task SelectEntryAsync(object? parameter, CancellationToken cancellationToken = default)
    {
        if (_session is null || parameter is not EntryListItem item) return;
        if (!await ResolveDraftAsync()) { OnPropertyChanged(nameof(SelectedItem)); return; }
        ResetAttachments(); var selectionGeneration = _attachmentGeneration; IsAttachmentLoading = true;
        try { var session = _session; if (session is null || !session.IsUnlocked) return; var entry = await _entries.ReadEntryAsync(session, item.Id, cancellationToken); if (cancellationToken.IsCancellationRequested || selectionGeneration != _attachmentGeneration || !ReferenceEquals(session, _session) || !session.IsUnlocked) return; if (entry is null) { await ReloadEntriesAsync(); return; } _revealExpiry?.Cancel(); RevealedPassword = ""; _selectedEntry = entry; _isCreating = false; SelectedItem = item; Draft.Load(entry); EditorChanged?.Invoke(this, EventArgs.Empty); Status = Loc.Get("EntriesWorkspace_PalavraPasseAberta"); NotifyEditorState(); EditorRequested?.Invoke(this, EventArgs.Empty); await RefreshAttachmentsAsync(); }
        catch (VaultLockedException) { if (_session is not null && !_session.IsUnlocked) await LockAsync(); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _session is null || !_session.IsUnlocked || selectionGeneration != _attachmentGeneration) { }
        finally { if (selectionGeneration == _attachmentGeneration) IsAttachmentLoading = false; }
    }
    public async Task NewEntryAsync(CancellationToken cancellationToken = default) { if (IsUnlocked && await ResolveDraftAsync()) { cancellationToken.ThrowIfCancellationRequested(); NewEntryCore(); EditorRequested?.Invoke(this, EventArgs.Empty); } }
    private void NewEntryCore() { if (!IsUnlocked) return; ResetAttachments(); _revealExpiry?.Cancel(); RevealedPassword = ""; _selectedEntry = null; _isCreating = true; SelectedItem = null; _drafts.Discard(); EditorChanged?.Invoke(this, EventArgs.Empty); NotifyEditorState(); }
    private Task<bool> ConfirmDeleteAsync()
    {
        var selected = _selectedEntry;
        if (_session is null || selected is null) return Task.FromResult(false);
        return _dialogs.ConfirmAsync(
            Loc.Get("EntriesWorkspace_APalavraPasseSaiDo"),
            Loc.Get("EntriesWorkspace_Apagar0", selected.Name), Loc.Get("EntryEditor_ApagarPalavraPasse"));
    }
    private async Task DeleteEntryAsync(CancellationToken cancellationToken)
    {
        var session = _session; var selected = _selectedEntry;
        if (session is null || selected is null) return;
        if (!ReferenceEquals(session, _session) || !session.IsUnlocked) return;
        if (DeleteUndoWindow is { } window) { await BeginUndoableDeleteAsync(session, selected.Id, selected.Revision, selected.Name, window); return; }
        try
        {
            await _entries.DeleteEntryAsync(session, selected.Id, selected.Revision, cancellationToken);
            if (!ReferenceEquals(session, _session) || !session.IsUnlocked) return;
            CloseEditor(); EditorCompleted?.Invoke(this, EventArgs.Empty);
            await _shell.RefreshEntriesAsync();
            if (ReferenceEquals(session, _session) && session.IsUnlocked) Status = _shell.Favorites.HasLoadError || HasLoadError ? Loc.Get("EntriesWorkspace_PalavraPasseEliminadaMasNao") : Loc.Get("EntriesWorkspace_PalavraPasseApagada");
        }
        catch (VaultLockedException) { if (_session is not null && !_session.IsUnlocked) await LockAsync(); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !session.IsUnlocked) { }
        catch (VaultConcurrencyException) { Status = Loc.Get("EntriesWorkspace_EstaPalavraPasseJaFoi"); await ReloadEntriesAsync(); }
        catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException) { Status = Loc.Get("EntriesWorkspace_NaoFoiPossivelApagarA"); }
    }
    private async Task BeginUndoableDeleteAsync(IVaultSession session, Guid id, long revision, string name, TimeSpan window)
    {
        // Uma segunda eliminação fecha a primeira (já não pode ser anulada) para haver sempre uma só pendente.
        if (_pending is not null) await CommitPendingDeleteAsync();
        var timer = new CancellationTokenSource();
        _pending = new PendingDeletion(id, revision, name, session, timer);
        _hiddenIds.Add(id);
        CloseEditor(); EditorCompleted?.Invoke(this, EventArgs.Empty);
        NotifyPendingDelete();
        await _shell.RefreshEntriesAsync();
        _ = FinishAfterWindowAsync(_pending, window);
    }

    private async Task FinishAfterWindowAsync(PendingDeletion pending, TimeSpan window)
    {
        try { await Task.Delay(window, pending.Timer.Token); }
        catch (OperationCanceledException) { return; }
        if (!ReferenceEquals(_pending, pending)) return;
        await CommitPendingDeleteAsync();
    }

    /// <summary>Faz agora a eliminação pendente (fim da janela ou nova eliminação).</summary>
    public async Task CommitPendingDeleteAsync()
    {
        var pending = _pending;
        if (pending is null) return;
        _pending = null; pending.Timer.Cancel();
        try
        {
            if (!pending.Session.IsUnlocked || !ReferenceEquals(pending.Session, _session)) { _hiddenIds.Remove(pending.Id); return; }
            await _entries.DeleteEntryAsync(pending.Session, pending.Id, pending.Revision);
            _hiddenIds.Remove(pending.Id);
            Status = Loc.Get("EntriesWorkspace_PalavraPasseApagada");
        }
        catch (VaultLockedException) { _hiddenIds.Remove(pending.Id); }
        catch (VaultConcurrencyException) { _hiddenIds.Remove(pending.Id); Status = Loc.Get("EntriesWorkspace_EstaPalavraPasseJaFoi"); }
        catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException)
        { _hiddenIds.Remove(pending.Id); Status = Loc.Get("EntriesWorkspace_NaoFoiPossivelApagarA2"); }
        finally
        {
            NotifyPendingDelete();
            if (_session is { IsUnlocked: true }) await _shell.RefreshEntriesAsync();
        }
    }

    private async Task UndoDeleteAsync()
    {
        var pending = _pending;
        if (pending is null) return;
        _pending = null; pending.Timer.Cancel(); _hiddenIds.Remove(pending.Id);
        Status = Loc.Get("EntriesWorkspace_EliminacaoAnulada");
        NotifyPendingDelete();
        await _shell.RefreshEntriesAsync();
    }

    /// <summary>Bloqueio ou fecho dentro da janela: descarta a eliminação. Nada foi apagado.</summary>
    private void DiscardPendingDelete()
    {
        var pending = _pending;
        if (pending is null) return;
        _pending = null; pending.Timer.Cancel(); _hiddenIds.Clear();
        NotifyPendingDelete();
    }

    private void NotifyPendingDelete()
    {
        Changed(nameof(HasPendingDelete)); Changed(nameof(PendingDeleteText)); UndoDeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Repõe as sentinelas do filtro de pasta no idioma atual; a lista é recarregada a seguir.</summary>
    public void RefreshForLanguage()
    {
        if (Loc.Matches(_categoryFilter, "EntriesWorkspace_Todas")) _categoryFilter = Loc.Get("EntriesWorkspace_Todas");
        else if (Loc.Matches(_categoryFilter, "EntriesWorkspace_SemPasta")) _categoryFilter = Loc.Get("EntriesWorkspace_SemPasta");
        RefreshAll();
    }

    public Task ReloadEntriesSafeAsync() => ReloadEntriesAsync();
    public async Task ReloadEntriesAsync()
    {
        var session = _session;
        if (session is null || !session.IsUnlocked) return;
        var generation = ++_loadGeneration;
        var section = Section; var query = Search.Trim(); var category = CategoryFilter;
        LoadError = null;
        using var loading = new CancellationTokenSource();
        _ = ShowLoadingAfterDelayAsync(generation, loading.Token);
        IReadOnlyList<SessionEntryProjection> all;
        try { all = await _entries.ReadSessionProjectionsAsync(session); }
        catch (VaultLockedException) { return; }
        catch (OperationCanceledException) when (!session.IsUnlocked || session.CancellationToken.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException)
        { if (generation == _loadGeneration && ReferenceEquals(session, _session) && session.IsUnlocked) { LoadError = Loc.Get("EntriesWorkspace_NaoFoiPossivelCarregarAs"); Status = LoadError; } return; }
        finally { loading.Cancel(); if (generation == _loadGeneration) { IsLoadingVisible = false; Changed(nameof(IsVaultEmpty)); Changed(nameof(HasNoResults)); } }
        if (generation != _loadGeneration || !ReferenceEquals(session, _session) || !session.IsUnlocked || section != Section) return;
        // A pasta desaparece com a última entrada; filtrar por ela deixaria a caixa em branco a esconder tudo, por isso volta-se a "Todas".
        if (!IsSelectableCategory(category, all)) { _categoryFilter = category = Loc.Get("EntriesWorkspace_Todas"); }
        if (_hiddenIds.Count != 0) all = all.Where(e => !_hiddenIds.Contains(e.Id)).ToArray();
        var filtered = all.Where(e => section != "Favoritos" || e.IsFavorite)
            .Where(e => category == Loc.Get("EntriesWorkspace_Todas") || (category == Loc.Get("EntriesWorkspace_SemPasta") ? string.IsNullOrWhiteSpace(e.Category) : string.Equals(e.Category, category, StringComparison.CurrentCultureIgnoreCase)))
            .Where(e => string.IsNullOrEmpty(query) || e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || e.Username.Contains(query, StringComparison.OrdinalIgnoreCase) || (e.Category?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
        Entries.Clear();
        foreach (var e in filtered) Entries.Add(new EntryListItem(e.Id, e.Revision, e.Name, e.Username, e.Category ?? Loc.Get("EntriesWorkspace_SemPasta"), e.IsFavorite, e.Host));
        TotalEntryCount = all.Count;
        foreach (var name in new[] { nameof(HasEntries), nameof(IsVaultEmpty), nameof(HasNoResults), nameof(TotalEntryCount), nameof(CountSummary) }) Changed(name);
        _updatingCategories = true;
        try
        {
            var categoryNames = all.Where(e => !string.IsNullOrWhiteSpace(e.Category)).Select(e => e.Category!).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(c => c).ToArray();
            if (!EntryCategories.SequenceEqual(categoryNames))
            {
                EntryCategories.Clear(); foreach (var name in categoryNames) EntryCategories.Add(name);
            }
            // "Todas" e "Sem pasta" mantêm-se no sítio: limpá-las perde a seleção da ComboBox, que mostraria um filtro vazio.
            if (Categories.Count < 2) { Categories.Clear(); Categories.Add(Loc.Get("EntriesWorkspace_Todas")); Categories.Add(Loc.Get("EntriesWorkspace_SemPasta")); }
            while (Categories.Count > 2) Categories.RemoveAt(Categories.Count - 1);
            CategorySummaries.Clear();
            CategorySummaries.Add(new CategorySummary(Loc.Get("EntriesWorkspace_Todas"), all.Count));
            CategorySummaries.Add(new CategorySummary(Loc.Get("EntriesWorkspace_SemPasta"), all.Count(e => string.IsNullOrWhiteSpace(e.Category))));
            foreach (var group in all.Where(e => !string.IsNullOrWhiteSpace(e.Category)).GroupBy(e => e.Category!, StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g.Key))
            {
                Categories.Add(group.Key); CategorySummaries.Add(new CategorySummary(group.Key, group.Count()));
            }
        }
        finally { _updatingCategories = false; RefreshFolderRows(); }
        OnPropertyChanged(nameof(CategoryFilter)); OnPropertyChanged(nameof(SelectedItem));
    }
    private static bool IsSelectableCategory(string category, IReadOnlyList<SessionEntryProjection> all) =>
        (category == Loc.Get("EntriesWorkspace_Todas") || category == Loc.Get("EntriesWorkspace_SemPasta"))
        || all.Any(e => !string.IsNullOrWhiteSpace(e.Category) && string.Equals(e.Category, category, StringComparison.CurrentCultureIgnoreCase));
    private async Task ShowLoadingAfterDelayAsync(int generation, CancellationToken cancellation)
    {
        try { await Task.Delay(LoadingGate.DelayMs, cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        if (!cancellation.IsCancellationRequested && generation == _loadGeneration && IsUnlocked) { IsLoadingVisible = true; Changed(nameof(IsVaultEmpty)); Changed(nameof(HasNoResults)); }
    }
    private void ScheduleSearchReload()
    {
        _searchDebounce?.Cancel(); _searchDebounce?.Dispose();
        var cancellation = _searchDebounce = new CancellationTokenSource();
        _ = ReloadAfterSearchDelayAsync(cancellation);
    }
    private async Task ReloadAfterSearchDelayAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(SearchDebounceMilliseconds, cancellation.Token);
            if (!cancellation.IsCancellationRequested && ReferenceEquals(cancellation, _searchDebounce)) await ReloadEntriesSafeAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
    public void CloseEditor()
    {
        ResetAttachments();
        _revealExpiry?.Cancel(); RevealedPassword = ""; _selectedEntry = null; SelectedItem = null; _isCreating = false; _drafts.Discard(); EditorChanged?.Invoke(this, EventArgs.Empty); NotifyEditorState();
    }
    public void DiscardEntry()
    {
        _revealExpiry?.Cancel(); RevealedPassword = "";
        if (_selectedEntry is null) { _drafts.Discard(); _isCreating = false; } else Draft.Load(_selectedEntry);
        EditorChanged?.Invoke(this, EventArgs.Empty); NotifyEditorState();
    }
    public async Task<bool> UseGeneratedPasswordAsync(string password)
    {
        if (!IsUnlocked || string.IsNullOrEmpty(password)) return false;
        if (!string.IsNullOrEmpty(Draft.Password) && !await _dialogs.ConfirmAsync(Loc.Get("EntriesWorkspace_SubstituirAPalavraPasseQue"))) return false;
        Draft.Password = password;
        _isCreating = _selectedEntry is null; NotifyEditorState(); Status = Loc.Get("EntriesWorkspace_PalavraPasseAplicadaGuardaPara"); EditorRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }
    public void PresentDraftPassword() => PasswordGenerated?.Invoke(Draft.Password);
    public void GenerateQuickPassword()
    {
        if (!IsUnlocked || !ShowEditor || IsBusy) return;
        var chars = PasswordGenerator.Generate(new PasswordGeneratorOptions(20, Uppercase: true, Lowercase: true, Digits: true, Symbols: true, ExcludeAmbiguous: true));
        try
        {
            var password = new string(chars);
            Draft.Password = password;
            PasswordGenerated?.Invoke(password);
            Status = Loc.Get("EntriesWorkspace_PalavraPasseCriadaGuardaPara");
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(chars.AsSpan())); }
    }
    private async Task CopySelectedPasswordAsync() { if (IsUnlocked && _selectedEntry is not null) { var lifetime = _clipboardLifetime(); await _clipboard.CopyAsync(_selectedEntry.Password.AsMemory(), lifetime); Status = Loc.Get("EntriesWorkspace_PalavraPasseCopiadaPor0", lifetime.TotalSeconds); } }
    private async Task CopyUsernameAsync() { if (IsUnlocked && ShowEditor && !string.IsNullOrWhiteSpace(Draft.Username)) { await _clipboard.CopyAsync(Draft.Username.AsMemory(), _clipboardLifetime()); Status = Loc.Get("EntriesWorkspace_UtilizadorOuEMailCopiado"); } }
    private async Task CopyWebsiteAsync() { if (IsUnlocked && ShowEditor && !string.IsNullOrWhiteSpace(Draft.Url)) { await _clipboard.CopyAsync(Draft.Url.AsMemory(), _clipboardLifetime()); Status = Loc.Get("EntriesWorkspace_WebsiteCopiado"); } }
    private void OpenWebsite() { if (TryGetWebsite(out var website)) { _uriLauncher.Open(website); Status = Loc.Get("EntriesWorkspace_WebsiteAberto"); } }
    private bool TryGetWebsite(out Uri website) => Uri.TryCreate(Draft.Url, UriKind.Absolute, out website!) && website.Scheme is "http" or "https" && !string.IsNullOrWhiteSpace(website.Host);
    private async Task RevealPasswordAsync()
    {
        if (!IsUnlocked || _selectedEntry is null) return;
        _revealExpiry?.Cancel(); _revealExpiry?.Dispose();
        var expiry = _revealExpiry = new CancellationTokenSource();
        RevealedPassword = _selectedEntry.Password; OnPropertyChanged(nameof(IsPasswordRevealed)); Status = Loc.Get("EntriesWorkspace_PalavraPasseReveladaDurante15");
        try { await Task.Delay(TimeSpan.FromSeconds(15), expiry.Token); if (!expiry.IsCancellationRequested) { RevealedPassword = ""; OnPropertyChanged(nameof(IsPasswordRevealed)); } }
        catch (OperationCanceledException) when (expiry.IsCancellationRequested) { }
    }

    internal static string DescribeLimit(LoginEntryLimitViolation violation) => violation.Field switch
    {
        LoginEntryField.Name => Loc.Get("EntriesWorkspace_ONomeEDemasiadoLongo", violation.Actual, violation.Limit),
        LoginEntryField.Username => Loc.Get("EntriesWorkspace_OUtilizadorOuEMail", violation.Actual, violation.Limit),
        LoginEntryField.Password => Loc.Get("EntriesWorkspace_APalavraPasseEDemasiado", violation.Actual, violation.Limit),
        LoginEntryField.Url => Loc.Get("EntriesWorkspace_OWebsiteEDemasiadoLongo", violation.Actual, violation.Limit),
        LoginEntryField.Notes => Loc.Get("EntriesWorkspace_AsNotasSaoDemasiadoLongas", violation.Actual, violation.Limit),
        LoginEntryField.Category => Loc.Get("EntriesWorkspace_ONomeDaPastaE", violation.Actual, violation.Limit),
        LoginEntryField.TagCount => Loc.Get("EntriesWorkspace_TensEtiquetasAMais0", violation.Actual, violation.Limit),
        _ => Loc.Get("EntriesWorkspace_UmaDasEtiquetasEDemasiado", violation.Actual, violation.Limit)
    };
    private static IReadOnlyList<string> ParseTags(string tags) => tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private void NotifyEditorState()
    {
        NotifyAttachments();
        foreach (var name in new[] { nameof(SelectedItem), nameof(HasSelectedEntry), nameof(IsCreating), nameof(ShowEditor), nameof(ShowEditorPlaceholder), nameof(DiscardLabel), nameof(HasValidWebsite), nameof(EditorTitle), nameof(EditorHeading), nameof(IsPasswordRevealed) }) OnPropertyChanged(name);
    }
    public async Task<bool> ResolveDraftAsync()
    {
        if (!_drafts.IsDirty) return true;
        var decision = await _dialogs.ResolveDraftAsync();
        if (decision == DraftDecision.Cancel || !IsUnlocked) return false;
        if (decision == DraftDecision.Discard) { DiscardEntry(); return true; }
        await SaveEntryAsync(null);
        return !_drafts.IsDirty;
    }

}
