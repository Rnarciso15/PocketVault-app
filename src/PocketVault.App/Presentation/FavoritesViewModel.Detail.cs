// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Localization;
namespace PocketVault.App.Presentation;

/// <summary>
/// O que o detalhe mostra de uma entrada. Nunca a password: essa é lida do cofre no momento de
/// revelar ou copiar, e só vive o tempo que a ação precisa.
/// </summary>
public sealed record EntryDetail(Guid Id, string Name, string Initial, string Folder, bool IsFavorite, string Username, string Website, bool HasValidWebsite, string Notes)
{
    public bool HasUsername => !string.IsNullOrWhiteSpace(Username);
    public bool HasWebsite => !string.IsNullOrWhiteSpace(Website);
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public string FavoriteLabel => IsFavorite ? Loc.Get("FavoritesDetail_RemoverDosFavoritos") : Loc.Get("FavoritesDetail_AdicionarAosFavoritos");
}

/// <summary>O detalhe à direita da lista: ver uma entrada antes de a editar.</summary>
/// <remarks>
/// Assenta nas mesmas ações de sempre e acrescenta qual está aberta, revelar durante 15 s com contagem e o «Copiado».
/// A password revelada é a única coisa secreta que este modelo segura: sai ao fim de 15 s, ao escolher outra entrada, ao
/// fechar o detalhe, ao mudar de página e ao bloquear.
/// </remarks>
public sealed partial class FavoritesViewModel
{
    public const int RevealSeconds = 15;
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromSeconds(2);

    private FavoriteCardItem? _selectedItem;
    private EntryDetail? _detail;
    private string _revealedPassword = "";
    private int _revealSecondsLeft;
    private bool _isPasswordCopied;
    private long _detailGeneration;
    private long _revealGeneration;
    private long _copiedGeneration;

    public FavoriteCardItem? SelectedItem { get => _selectedItem; private set { if (Set(ref _selectedItem, value)) { Changed(nameof(HasSelection)); Changed(nameof(SelectedId)); } } }
    public bool HasSelection => _selectedItem is not null;
    public Guid? SelectedId => _selectedItem?.Id;
    public EntryDetail? Detail { get => _detail; private set => Set(ref _detail, value); }

    public string RevealedPassword { get => _revealedPassword; private set { if (Set(ref _revealedPassword, value)) Changed(nameof(IsPasswordRevealed)); } }
    public bool IsPasswordRevealed => _revealedPassword.Length > 0;
    public int RevealSecondsLeft { get => _revealSecondsLeft; private set { if (Set(ref _revealSecondsLeft, value)) Changed(nameof(RevealCountdown)); } }
    public string RevealCountdown => Loc.Get("FavoritesDetail_EscondeEm0S", _revealSecondsLeft);

    /// <summary>O botão diz «Copiado» durante 2 s; o aviso breve diz quando a área de transferência é limpa.</summary>
    public bool IsPasswordCopied { get => _isPasswordCopied; private set => Set(ref _isPasswordCopied, value); }

    public RelayCommand SelectCommand { get; private set; } = null!;
    public RelayCommand CloseDetailCommand { get; private set; } = null!;
    public AsyncRelayCommand ToggleRevealCommand { get; private set; } = null!;
    public AsyncRelayCommand CopyDetailPasswordCommand { get; private set; } = null!;
    public AsyncRelayCommand CopyDetailUsernameCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenDetailWebsiteCommand { get; private set; } = null!;
    public AsyncRelayCommand ToggleDetailFavoriteCommand { get; private set; } = null!;
    public AsyncRelayCommand EditDetailCommand { get; private set; } = null!;

    private void InitializeDetail()
    {
        // Escolher uma entrada não é single-flight: clicar noutra linha enquanto a primeira lê tem
        // de ganhar. A geração decide qual das leituras chega ao ecrã.
        SelectCommand = new RelayCommand(parameter => { if (parameter is FavoriteCardItem item) _ = SelectAsync(item); });
        CloseDetailCommand = new RelayCommand(_ => CloseDetail());
        ToggleRevealCommand = new AsyncRelayCommand((_, token) => ToggleRevealAsync(token));
        CopyDetailPasswordCommand = new AsyncRelayCommand((_, token) => CopyDetailPasswordAsync(token));
        CopyDetailUsernameCommand = new AsyncRelayCommand((_, token) => SelectedItem is { } item ? CopyUsernameAsync(item, token) : Task.CompletedTask);
        OpenDetailWebsiteCommand = new AsyncRelayCommand((_, token) => SelectedItem is { } item ? OpenWebsiteAsync(item, token) : Task.CompletedTask);
        ToggleDetailFavoriteCommand = new AsyncRelayCommand((_, token) => SelectedItem is { } item ? ToggleFavoriteAsync(item, token) : Task.CompletedTask);
        EditDetailCommand = new AsyncRelayCommand((_, token) => SelectedItem is { } item ? EditAsync(item, token) : Task.CompletedTask);
    }

    /// <summary>Abre o detalhe de uma entrada. Lê os campos sem segredo e larga a entrada lida.</summary>
    public async Task SelectAsync(FavoriteCardItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var generation = ++_detailGeneration;
        HidePassword();
        ResetCopied();
        if (SelectedItem?.Id != item.Id) Detail = null;
        SelectedItem = item;

        var (session, entry) = await ReadEntryForActionAsync(item);
        if (generation != _detailGeneration) return;
        if (entry is null)
        {
            if (session is not null) CloseDetail();
            return;
        }
        Detail = new EntryDetail(entry.Id, entry.Name, item.Initial,
            string.IsNullOrWhiteSpace(entry.Category) ? Loc.Get("EntriesWorkspace_SemPasta") : entry.Category!, entry.IsFavorite,
            entry.Username, entry.Url.Trim(), TryWebsite(entry.Url, out _), entry.Notes);
    }

    public void CloseDetail()
    {
        ++_detailGeneration;
        HidePassword();
        ResetCopied();
        SelectedItem = null;
        Detail = null;
    }

    /// <summary>Esconde a password revelada já. Chamado também ao sair da página.</summary>
    public void HidePassword()
    {
        ++_revealGeneration;
        RevealedPassword = "";
        RevealSecondsLeft = 0;
    }

    private async Task ToggleRevealAsync(CancellationToken cancellationToken)
    {
        if (IsPasswordRevealed) { HidePassword(); return; }
        if (SelectedItem is not { } item) return;
        var (session, entry) = await ReadEntryForActionAsync(item, cancellationToken);
        if (session is null || entry is null || cancellationToken.IsCancellationRequested || SelectedItem?.Id != item.Id) return;

        var generation = ++_revealGeneration;
        RevealedPassword = entry.Password;
        RevealSecondsLeft = RevealSeconds;
        _shell.SetStatus(Loc.Get("EntriesWorkspace_PalavraPasseReveladaDurante15"));
        _ = CountDownAsync(generation);
    }

    private async Task CountDownAsync(long generation)
    {
        for (var left = RevealSeconds; left > 0; left--)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            if (generation != _revealGeneration) return;
            RevealSecondsLeft = left - 1;
        }
        if (generation == _revealGeneration) HidePassword();
    }

    private async Task CopyDetailPasswordAsync(CancellationToken cancellationToken)
    {
        if (SelectedItem is not { } item || !await CopyPasswordCoreAsync(item, cancellationToken)) return;
        var generation = ++_copiedGeneration;
        IsPasswordCopied = true;
        _ = ResetCopiedLaterAsync(generation);
    }

    private async Task ResetCopiedLaterAsync(long generation)
    {
        await Task.Delay(CopiedFeedback);
        if (generation == _copiedGeneration) IsPasswordCopied = false;
    }

    private void ResetCopied()
    {
        ++_copiedGeneration;
        IsPasswordCopied = false;
    }

    /// <summary>
    /// Depois de a lista ser reconstruída, a entrada aberta é procurada pelo identificador: uma
    /// gravação dá-lhe uma revisão nova, e o detalhe tem de mostrar o que ficou guardado.
    /// </summary>
    private async Task RefreshSelectionAsync()
    {
        if (SelectedItem is not { } selected) return;
        var current = _all.FirstOrDefault(item => item.Id == selected.Id);
        if (current is null) { CloseDetail(); return; }
        if (current == selected) return;
        if (current.Revision != selected.Revision) await SelectAsync(current);
        else SelectedItem = current;
    }

    /// <summary>Passar a Favoritos fecha uma entrada aberta que não é favorita.</summary>
    private void CloseDetailOutsideScope()
    {
        if (SelectedItem is { } selected && Scope == "Favoritos" && !_all.Any(item => item.Id == selected.Id && item.IsFavorite)) CloseDetail();
    }
}
