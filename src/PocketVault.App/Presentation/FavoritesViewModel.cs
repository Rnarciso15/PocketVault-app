// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public sealed record FavoriteCardItem(Guid Id, long Revision, string Name, string Username, string Category, bool IsFavorite, string? Host)
{
    public bool HasWebsite => Host is not null;

    /// <summary>A inicial desenhada na linha. Sem favicons: nada sai da máquina para desenhar a lista.</summary>
    public string Initial => Name.Trim() is { Length: > 0 } name ? name[..1].ToUpper(System.Globalization.CultureInfo.CurrentCulture) : "?";

    /// <summary>O que o leitor de ecrã diz na linha; o registo por omissão leria o identificador.</summary>
    public string AccessibleName =>
        Name + (string.IsNullOrWhiteSpace(Username) ? "" : ", " + Username) + (IsFavorite ? Loc.Get("Favorites_FavoriteSuffix") : "");
}

/// <summary>Non-secret quick-access projection. Passwords are fetched only for the requested action.</summary>
public sealed partial class FavoritesViewModel : ObservableViewModel
{
    private readonly ShellViewModel _shell;
    private readonly SessionVaultService _vault;
    private readonly IClipboardService _clipboard;
    private readonly EntriesWorkspaceViewModel _workspace;
    private readonly IExternalUriLauncher _launcher;
    private readonly List<FavoriteCardItem> _all = [];
    private int _generation;
    private string _search = "";
    private string _scope = Loc.Get("EntriesWorkspace_Todas");
    private string _category = Loc.Get("EntriesWorkspace_Todos");
    private int _totalCount;
    private string? _loadError;
    private bool _isLoadingVisible;
    private CancellationTokenSource? _searchDebounce;
    private const int SearchDebounceMilliseconds = 250;

    /// <summary>Read per copy, so a change in Segurança applies to the very next one.</summary>
    private readonly Func<TimeSpan> _clipboardLifetime;

    public FavoritesViewModel(ShellViewModel shell, SessionVaultService vault, IClipboardService clipboard, EntriesWorkspaceViewModel workspace, IExternalUriLauncher launcher, Func<TimeSpan>? clipboardLifetime = null)
    {
        _shell = shell; _vault = vault; _clipboard = clipboard; _workspace = workspace; _launcher = launcher;
        _clipboardLifetime = clipboardLifetime ?? (() => new PocketVault.Core.Security.AutoLockSettings().ClipboardLifetime);
        CopyUsernameCommand = new AsyncRelayCommand((item, token) => CopyUsernameAsync(item, token));
        CopyPasswordCommand = new AsyncRelayCommand((item, token) => CopyPasswordAsync(item, token));
        ToggleFavoriteCommand = new AsyncRelayCommand((item, token) => ToggleFavoriteAsync(item, token));
        EditCommand = new AsyncRelayCommand((item, token) => EditAsync(item, token));
        OpenWebsiteCommand = new AsyncRelayCommand((item, token) => OpenWebsiteAsync(item, token));
        NewEntryCommand = _workspace.NewEntryCommand;
        ClearCategoryCommand = new RelayCommand(_ => Category = Loc.Get("EntriesWorkspace_Todos"));
        BackToFoldersCommand = new AsyncRelayCommand(_ => _shell.NavigateAsync("Categorias"));
        RenameFolderCommand = new AsyncRelayCommand(_ => _workspace.RenameFolderAsync(Category, _all.Count(InCategory)), _ => CanRenameFolder);
        // Mudar o nome da pasta aberta leva a página com ela. Sem isto, o recarregamento a seguir não
        // encontrava a pasta antiga e a página caía de volta a Entradas sem ninguém pedir.
        _workspace.FolderRenamed += (source, target) => { if (string.Equals(_category, source, StringComparison.CurrentCultureIgnoreCase)) _category = target; };
        InitializeDetail();
    }

    public BatchObservableCollection<FavoriteCardItem> Items { get; } = [];
    public ObservableCollection<string> Categories { get; } = [];
    public IReadOnlyList<string> Scopes { get; } = [Loc.Get("EntriesWorkspace_Todas"), "Favoritos"];
    public string Scope { get => _scope; set { if (value is not null && Set(ref _scope, value)) { NotifyScopeAndFolder(); ApplyFilter(); CloseDetailOutsideScope(); } } }
    /// <summary>O título da página: Entradas ou Favoritos conforme o âmbito, ou o nome da pasta aberta a partir de Pastas.</summary>
    public string Title => IsFolderPage ? Category : Scope == "Favoritos" ? Loc.Get("Main_Favoritos") : Loc.Get("Main_PalavrasPasse");
    /// <summary>Quantas entradas há nesta lista antes da pesquisa (âmbito e pasta); contado uma vez quando o filtro corre.</summary>
    public int TotalCount => _totalCount;
    public string EmptyMessage => Scope == "Favoritos" ? Loc.Get("Favorites_AindaNaoTensFavoritos") : Loc.Get("Favorites_AindaNaoTensPalavrasPasse");
    public string EmptyDetail => Scope == "Favoritos"
        ? Loc.Get("Favorites_MarcaUmaPalavraPasseCom")
        : Loc.Get("Favorites_AdicionaAPrimeiraOuTraz");
    public string NoResultsTitle => Loc.Get("Favorites_NadaEncontradoPara0", Search.Trim());
    public bool HasCategoryFilter => Category != Loc.Get("EntriesWorkspace_Todos");

    /// <summary>A lista está a mostrar uma pasta aberta a partir de Pastas: tem caminho de volta e o nome dela.</summary>
    public bool IsFolderPage => HasCategoryFilter;

    /// <summary>«Sem pasta» abre-se como uma pasta, mas não tem nome para mudar.</summary>
    public bool CanRenameFolder => IsFolderPage && Category != Loc.Get("EntriesWorkspace_SemPasta");

    public bool IsFavoritesScope => Scope == "Favoritos";

    /// <summary>O que a caixa de pesquisa diz: procura-se dentro do que está à vista.</summary>
    public string SearchPlaceholder => IsFolderPage
        ? Loc.Get("Favorites_PesquisarEm0", Category)
        : IsFavoritesScope ? Loc.Get("Favorites_PesquisarNosFavoritos") : Loc.Get("Favorites_PesquisarPorNomeUtilizadorOu");

    /// <summary>A dica por baixo dos favoritos: como se põe uma entrada aqui.</summary>
    public bool ShowFavoritesHint => IsFavoritesScope && !IsFolderPage && HasItems;

    public AsyncRelayCommand BackToFoldersCommand { get; }

    public AsyncRelayCommand RenameFolderCommand { get; }

    /// <summary>O que muda com o âmbito e a pasta aberta, e só com eles: a pesquisa filtra a cada tecla e avisar destes de cada vez custava milissegundos por letra.</summary>
    private void NotifyScopeAndFolder()
    {
        foreach (var name in new[] { nameof(Title), nameof(HasCategoryFilter), nameof(IsFolderPage), nameof(CanRenameFolder), nameof(IsFavoritesScope), nameof(SearchPlaceholder) }) Changed(name);
        RenameFolderCommand.NotifyCanExecuteChanged();
    }

    private bool InCategory(FavoriteCardItem item) =>
        Category == Loc.Get("EntriesWorkspace_Todos") || string.Equals(item.Category, Category, StringComparison.CurrentCultureIgnoreCase);
    public RelayCommand ClearCategoryCommand { get; }
    public bool ShowInitialLoading => IsLoadingVisible && !HasItems;
    public bool ShowRefresh => IsLoadingVisible && HasItems;
    public string Search { get => _search; set { if (Set(ref _search, value)) ScheduleSearchFilter(); } }
    public string Category { get => _category; set { if (value is not null && Set(ref _category, value)) { NotifyScopeAndFolder(); ApplyFilter(); } } }
    public string? LoadError { get => _loadError; private set { Set(ref _loadError, value); NotifyStates(); } }
    public bool IsLoadingVisible { get => _isLoadingVisible; private set { Set(ref _isLoadingVisible, value); NotifyStates(); } }
    public bool HasItems => Items.Count > 0;
    public bool HasLoadError => !string.IsNullOrEmpty(LoadError);
    public bool IsEmpty => !IsLoadingVisible && !HasLoadError && !_all.Any(e => Scope != "Favoritos" || e.IsFavorite);
    public bool HasNoResults => !IsLoadingVisible && !HasLoadError && _all.Any(e => Scope != "Favoritos" || e.IsFavorite) && Items.Count == 0;
    public AsyncRelayCommand CopyUsernameCommand { get; }
    public AsyncRelayCommand CopyPasswordCommand { get; }
    public AsyncRelayCommand ToggleFavoriteCommand { get; }
    public AsyncRelayCommand EditCommand { get; }
    public AsyncRelayCommand OpenWebsiteCommand { get; }
    public AsyncRelayCommand NewEntryCommand { get; }

    /// <summary>Repõe as sentinelas («Todos», «Sem pasta»…) no idioma atual e refaz os textos; a lista é recarregada a seguir.</summary>
    public void RefreshForLanguage()
    {
        if (Loc.Matches(_category, "EntriesWorkspace_Todos")) _category = Loc.Get("EntriesWorkspace_Todos");
        else if (Loc.Matches(_category, "EntriesWorkspace_SemPasta")) _category = Loc.Get("EntriesWorkspace_SemPasta");
        if (Loc.Matches(_scope, "EntriesWorkspace_Todas")) _scope = Loc.Get("EntriesWorkspace_Todas");
        RefreshAll();
    }

    public async Task ReloadSafeAsync()
    {
        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var session = _shell.Session;
        if (session is null || !session.IsUnlocked) return;
        var generation = ++_generation;
        LoadError = null;
        using var loading = new CancellationTokenSource();
        _ = ShowLoadingAfterDelayAsync(generation, loading.Token);
        IReadOnlyList<SessionEntryProjection> projection;
        try
        {
            projection = await _vault.ReadSessionProjectionsAsync(session);
            // Só se copia quando há uma eliminação pendente: a referência original é a chave da cache que evita reconstruir a lista.
            if (_workspace.HiddenEntryIds.Count != 0) projection = projection.Where(e => !_workspace.HiddenEntryIds.Contains(e.Id)).ToArray();
        }
        catch (OperationCanceledException) when (!session.IsUnlocked || session.CancellationToken.IsCancellationRequested) { return; }
        catch (VaultLockedException) { return; }
        catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException)
        {
            if (generation == _generation && ReferenceEquals(session, _shell.Session) && session.IsUnlocked)
            { LoadError = Loc.Get("EntriesWorkspace_NaoFoiPossivelCarregarAs"); _shell.SetStatus(LoadError); }
            return;
        }
        finally { loading.Cancel(); if (generation == _generation) IsLoadingVisible = false; }
        if (generation != _generation || !ReferenceEquals(session, _shell.Session) || !session.IsUnlocked) return;

        // Voltar à página sem nada ter mudado não refaz a lista: o cache de sessão devolve a mesma instância enquanto nada muda,
        // por isso a identidade chega. A referência é fraca para não prolongar a vida de nomes e utilizadores.
        if (_builtFrom is not null && _builtFrom.TryGetTarget(out var built) && ReferenceEquals(built, projection)) return;

        var entries = projection.Select(entry => new FavoriteCardItem(
            entry.Id, entry.Revision, entry.Name, entry.Username, string.IsNullOrWhiteSpace(entry.Category) ? Loc.Get("EntriesWorkspace_SemPasta") : entry.Category, entry.IsFavorite, entry.Host)).ToArray();
        _all.Clear();
        _all.AddRange(entries);
        var categories = new[] { Loc.Get("EntriesWorkspace_Todos") }.Concat(_all.Select(item => item.Category).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(value => value)).ToArray();
        var selected = categories.Contains(Category) ? Category : Loc.Get("EntriesWorkspace_Todos");
        if (!Categories.SequenceEqual(categories))
        { Categories.Clear(); foreach (var category in categories) Categories.Add(category); }
        _category = selected; Changed(nameof(Category)); NotifyScopeAndFolder();
        ApplyFilter();
        _builtFrom = new WeakReference<IReadOnlyList<SessionEntryProjection>>(projection);
        await RefreshSelectionAsync();
    }

    /// <summary>A projeção de onde vieram os cartões atuais, só pela identidade.</summary>
    private WeakReference<IReadOnlyList<SessionEntryProjection>>? _builtFrom;

    public void Clear()
    {
        ++_generation;
        CopyUsernameCommand.Cancel(); CopyPasswordCommand.Cancel(); ToggleFavoriteCommand.Cancel(); EditCommand.Cancel(); OpenWebsiteCommand.Cancel();
        ToggleRevealCommand.Cancel(); CopyDetailPasswordCommand.Cancel(); CopyDetailUsernameCommand.Cancel(); OpenDetailWebsiteCommand.Cancel(); ToggleDetailFavoriteCommand.Cancel(); EditDetailCommand.Cancel();
        _builtFrom = null;
        CloseDetail();
        _searchDebounce?.Cancel(); _searchDebounce?.Dispose(); _searchDebounce = null;
        _all.Clear(); Items.Clear(); Categories.Clear(); _totalCount = 0;
        _search = ""; _category = Loc.Get("EntriesWorkspace_Todos"); _scope = Loc.Get("EntriesWorkspace_Todas"); Changed(nameof(Scope)); Changed(nameof(Title)); LoadError = null; IsLoadingVisible = false;
        Changed(nameof(Search)); Changed(nameof(Category)); Changed(nameof(HasCategoryFilter)); NotifyStates();
    }

    private void ScheduleSearchFilter()
    {
        _searchDebounce?.Cancel(); _searchDebounce?.Dispose();
        var cancellation = _searchDebounce = new CancellationTokenSource();
        _ = FilterAfterDelayAsync(cancellation);
    }

    private async Task FilterAfterDelayAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(SearchDebounceMilliseconds, cancellation.Token);
            if (!cancellation.IsCancellationRequested && ReferenceEquals(cancellation, _searchDebounce)) ApplyFilter();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    /// <summary>Pública porque o atraso do texto a torna assíncrona vista de fora; o recarregamento e os testes precisam do resultado já.</summary>
    public void ApplyFilter()
    {
        var query = Search.Trim();
        _totalCount = _all.Count(item => (Scope != "Favoritos" || item.IsFavorite) && InCategory(item));
        Items.Reset(_all
            .Where(item => Scope != "Favoritos" || item.IsFavorite)
            .Where(InCategory)
            .Where(item => query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Username.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase) || (item.Host?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderByDescending(item => item.IsFavorite).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase));
        NotifyStates();
    }

    private async Task CopyUsernameAsync(object? parameter, CancellationToken cancellationToken = default)
    {
        if (parameter is not FavoriteCardItem item || string.IsNullOrEmpty(item.Username)) return;
        var session = _shell.Session;
        if (session is null || !session.IsUnlocked) return;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.CancellationToken);
            await _clipboard.CopyAsync(item.Username.AsMemory(), _clipboardLifetime(), linked.Token);
            if (ReferenceEquals(session, _shell.Session) && session.IsUnlocked) _shell.SetStatus(Loc.Get("Favorites_UtilizadorOuEMailCopiado"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !session.IsUnlocked) { }
        catch (InvalidOperationException) { _shell.SetStatus(Loc.Get("Favorites_NaoFoiPossivelCopiarO")); }
    }

    private async Task CopyPasswordAsync(object? parameter, CancellationToken cancellationToken = default)
    {
        if (parameter is FavoriteCardItem item) await CopyPasswordCoreAsync(item, cancellationToken);
    }

    /// <summary>
    /// Copia a password e diz, no aviso breve, quando a área de transferência a limpa. Verdadeiro só
    /// se copiou com a mesma sessão ainda aberta.
    /// </summary>
    private async Task<bool> CopyPasswordCoreAsync(FavoriteCardItem item, CancellationToken cancellationToken = default)
    {
        var (session, entry) = await ReadEntryForActionAsync(item, cancellationToken);
        if (session is null || entry is null) return false;
        try
        {
            var lifetime = _clipboardLifetime();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.CancellationToken);
            await _clipboard.CopyAsync(entry.Password.AsMemory(), lifetime, linked.Token);
            if (!ReferenceEquals(session, _shell.Session) || !session.IsUnlocked) return false;
            _shell.SetStatus(Loc.Get("Favorites_PalavraPasseCopiada"));
            _shell.Toasts.ShowCopied(Loc.Get("Favorites_PalavraPasseCopiada2"), lifetime);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !session.IsUnlocked) { return false; }
        catch (InvalidOperationException) { _shell.SetStatus(Loc.Get("Favorites_NaoFoiPossivelCopiarA")); return false; }
    }

    private async Task ToggleFavoriteAsync(object? parameter, CancellationToken cancellationToken = default)
    {
        if (parameter is not FavoriteCardItem item) return;
        var (session, entry) = await ReadEntryForActionAsync(item, cancellationToken);
        if (session is null || entry is null) return;
        try
        {
            await _vault.UpdateEntryAsync(session, entry with { IsFavorite = !entry.IsFavorite }, cancellationToken);
            if (!ReferenceEquals(session, _shell.Session) || !session.IsUnlocked) return;
            await ReloadAsync();
            _shell.SetStatus(entry.IsFavorite ? Loc.Get("Favorites_RemovidoDosFavoritos") : Loc.Get("Favorites_AdicionadoAosFavoritos"));
        }
        catch (VaultLockedException) { if (!_shell.IsUnlocked) await _shell.LockAsync(); }
        catch (VaultConcurrencyException) { _shell.SetStatus(Loc.Get("Favorites_EstaPalavraPasseFoiAlterada")); await ReloadSafeAsync(); }
        catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException) { _shell.SetStatus(Loc.Get("Favorites_NaoFoiPossivelAtualizarO")); }
    }

    private Task EditAsync(object? parameter, CancellationToken cancellationToken = default) => parameter is FavoriteCardItem item
        ? _workspace.SelectEntryCommand.ExecuteAsync(new EntryListItem(item.Id, item.Revision, item.Name, item.Username, item.Category, item.IsFavorite, item.Host), cancellationToken)
        : Task.CompletedTask;

    private async Task OpenWebsiteAsync(object? parameter, CancellationToken cancellationToken = default)
    {
        if (parameter is not FavoriteCardItem item || !item.HasWebsite) return;
        var (session, entry) = await ReadEntryForActionAsync(item, cancellationToken);
        if (session is null || entry is null || !TryWebsite(entry.Url, out var uri)) { _shell.SetStatus(Loc.Get("Favorites_EstaPalavraPasseNaoTem")); return; }
        if (cancellationToken.IsCancellationRequested || !ReferenceEquals(session, _shell.Session) || !session.IsUnlocked) return;
        try { _launcher.Open(uri); _shell.SetStatus(Loc.Get("Favorites_WebsiteAbertoNoBrowserPredefinido")); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { _shell.SetStatus(Loc.Get("Favorites_NaoFoiPossivelAbrirO")); }
    }

    private async Task<(IVaultSession? Session, LoginEntry? Entry)> ReadEntryForActionAsync(FavoriteCardItem item, CancellationToken cancellationToken = default)
    {
        var session = _shell.Session;
        if (session is null || !session.IsUnlocked || !_all.Any(current => current.Id == item.Id)) return (null, null);
        try
        {
            var entry = await _vault.ReadEntryAsync(session, item.Id, cancellationToken);
            return !cancellationToken.IsCancellationRequested && ReferenceEquals(session, _shell.Session) && session.IsUnlocked ? (session, entry) : (null, null);
        }
        catch (VaultLockedException) { if (!_shell.IsUnlocked) await _shell.LockAsync(); return (null, null); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !session.IsUnlocked) { return (null, null); }
        catch (Exception ex) when (ex is IOException or VaultFormatException or UnauthorizedAccessException) { _shell.SetStatus(Loc.Get("Favorites_NaoFoiPossivelAbrirA")); return (null, null); }
    }

    private async Task ShowLoadingAfterDelayAsync(int generation, CancellationToken cancellation)
    {
        try { await Task.Delay(LoadingGate.DelayMs, cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        if (!cancellation.IsCancellationRequested && generation == _generation && _shell.IsUnlocked) IsLoadingVisible = true;
    }
    private void NotifyStates() { Changed(nameof(ShowFavoritesHint)); Changed(nameof(TotalCount)); Changed(nameof(NoResultsTitle)); Changed(nameof(EmptyDetail)); Changed(nameof(HasItems)); Changed(nameof(ShowInitialLoading)); Changed(nameof(ShowRefresh)); Changed(nameof(EmptyMessage)); Changed(nameof(HasLoadError)); Changed(nameof(IsEmpty)); Changed(nameof(HasNoResults)); }
    private static bool HasValidWebsite(string value) => TryWebsite(value, out _);
    private static bool TryWebsite(string value, out Uri uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var candidate) && candidate.Scheme is "http" or "https" && !string.IsNullOrWhiteSpace(candidate.Host)) { uri = candidate; return true; }
        uri = null!; return false;
    }
}
