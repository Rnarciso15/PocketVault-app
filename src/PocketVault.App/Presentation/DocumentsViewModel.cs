// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>A página dos documentos: importar, listar, exportar, substituir e apagar.</summary>
/// <remarks>
/// Cada ação é explícita (ficheiro, destino ou confirmação escolhidos por quem usa). A lista não abre ficheiros:
/// o estado sai de uma listagem de diretório cruzada com metadados já decifrados. Exportar tira o conteúdo do
/// cofre e o aviso di-lo antes de acontecer.
/// </remarks>
public sealed partial class DocumentsViewModel : ObservableViewModel
{
    private readonly IDocumentGateway _gateway;
    private readonly IDocumentFilePicker _picker;
    private readonly IUiDialogService _dialogs;
    private readonly Action<string> _status;
    private readonly Func<bool> _unlocked;

    private readonly List<DocumentListItem> _all = [];
    private string _search = "";
    private DocumentSort _sort = DocumentSort.RecentFirst;
    private DocumentListItem? _selected;
    private bool _isBusy;
    private int _generation;
    private bool _sweptThisSession;
    private CancellationTokenSource? _orphanSweepCancellation;
    private bool _isEditingMetadata;
    private string _editedFileName = "";
    private string _editedDescription = "";
    private DocumentMetadata? _metadataBase;

    public DocumentsViewModel(IDocumentGateway gateway, IDocumentFilePicker picker, IUiDialogService dialogs,
        Action<string> status, Func<bool> unlocked)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _picker = picker ?? throw new ArgumentNullException(nameof(picker));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _unlocked = unlocked ?? throw new ArgumentNullException(nameof(unlocked));

        ImportCommand = new AsyncRelayCommand((_, cancellationToken) => ImportAsync(cancellationToken), _ => !IsBusy && !IsReadOnly);
        ExportCommand = new AsyncRelayCommand((_, cancellationToken) => ExportAsync(cancellationToken), _ => !IsBusy && Selected is not null);
        ReplaceCommand = new AsyncRelayCommand((_, cancellationToken) => ReplaceAsync(cancellationToken), _ => !IsBusy && !IsReadOnly && Selected is not null);
        DeleteCommand = new AsyncRelayCommand((_, cancellationToken) => DeleteAsync(cancellationToken), _ => !IsBusy && Selected is not null, confirm: _ => ConfirmDeleteAsync());
        RefreshCommand = new AsyncRelayCommand((_, cancellationToken) => RefreshAsync(cancellationToken), _ => !IsBusy);
        OpenOutsideCommand = new AsyncRelayCommand((_, cancellationToken) => OpenOutsideAsync(cancellationToken), _ => !IsBusy && Selected is not null);
        CleanTemporaryCommand = new AsyncRelayCommand(_ => CleanTemporaryAsync(), _ => !IsBusy);
        EditMetadataCommand = new AsyncRelayCommand(_ => BeginMetadataEdit(), _ => !IsBusy && !IsReadOnly && !IsEditingMetadata && Selected is not null);
        SaveMetadataCommand = new AsyncRelayCommand((_, cancellationToken) => SaveMetadataAsync(cancellationToken), _ => !IsBusy && !IsReadOnly && IsEditingMetadata);
        CancelMetadataCommand = new AsyncRelayCommand(_ => CancelMetadataEdit(), _ => !IsBusy && IsEditingMetadata);
    }

    public ObservableCollection<DocumentListItem> Items { get; } = [];

    public DocumentListItem? Selected
    {
        get => _selected;
        set
        {
            var retainDraft = IsEditingMetadata && value is not null && _selected?.DocumentId == value.DocumentId;
            if (!Set(ref _selected, value)) return;
            Changed(nameof(HasSelection));
            if (value is not null && !retainDraft)
            {
                IsEditingMetadata = false; _metadataBase = null;
                EditedFileName = value.FileName; EditedDescription = value.Document.Description ?? "";
            }
            else if (value is null) CancelMetadataEdit();
            NotifyCommands();
            _ = LoadPreviewAsync(value);
        }
    }

    public bool HasSelection => Selected is not null;

    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value ?? "")) Project(); }
    }

    public DocumentSort Sort
    {
        get => _sort;
        set { if (Set(ref _sort, value)) Project(); }
    }

    public bool IsBusy { get => _isBusy; private set { Set(ref _isBusy, value); NotifyCommands(); } }
    public bool IsEditingMetadata { get => _isEditingMetadata; private set { if (Set(ref _isEditingMetadata, value)) NotifyCommands(); } }
    public bool IsReadOnly => false;
    public string EditedFileName { get => _editedFileName; set => Set(ref _editedFileName, value ?? ""); }
    public string EditedDescription { get => _editedDescription; set => Set(ref _editedDescription, value ?? ""); }

    public int SortIndex
    {
        get => (int)_sort;
        set { if (Enum.IsDefined(typeof(DocumentSort), value)) Sort = (DocumentSort)value; }
    }
    public bool IsActivated => _gateway.IsActivated;
    public bool IsEmptyState => !IsBusy && Items.Count == 0 && Loading.HasCompleted;

    private LoadingGate? _loading;
    private LoadingGate Loading => _loading ??= new LoadingGate(() => { Changed(nameof(ShowInitialLoading)); Changed(nameof(IsEmptyState)); });
    /// <summary>O esqueleto da lista: só depois de o carregamento passar de ~150 ms e enquanto ainda não há documentos.</summary>
    public bool ShowInitialLoading => Loading.IsVisible && Items.Count == 0;

    public int TotalCount => _all.Count;

    /// <summary>A lista está vazia por causa da pesquisa, e não por não haver documentos.</summary>
    public bool HasNoResults => Items.Count == 0 && _all.Count > 0;
    public bool HasIncompleteDocuments => _all.Any(item => !item.IsUsable);

    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand ExportCommand { get; }
    public AsyncRelayCommand ReplaceCommand { get; }
    public AsyncRelayCommand DeleteCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand EditMetadataCommand { get; }
    public AsyncRelayCommand SaveMetadataCommand { get; }
    public AsyncRelayCommand CancelMetadataCommand { get; }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!_unlocked()) return;
        var generation = Volatile.Read(ref _generation);
        using var loading = Loading.Begin();
        try
        {
            var list = await _gateway.ListAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != Volatile.Read(ref _generation) || !_unlocked()) return;
            _all.Clear();
            _all.AddRange(list);
            Project();
            SweepTemporaryOpenings();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (VaultLockedException) { }
        catch (Exception exception) when (IsExpected(exception))
        {
            if (generation == Volatile.Read(ref _generation) && _unlocked())
                _status(Loc.Get("Documents_NaoFoiPossivelLerA"));
        }
        Changed(nameof(IsActivated));
    }

    /// <summary>Recupera em segundo plano, uma vez por sessão, o espaço dos `.pvdoc` órfãos; não é esperada e uma falha só deixa espaço por recuperar.</summary>
    public void StartOrphanSweep()
    {
        if (_sweptThisSession) return;
        _sweptThisSession = true;
        var cancellation = new CancellationTokenSource();
        _orphanSweepCancellation = cancellation;
        _ = SweepOrphansInBackgroundAsync(cancellation);
    }

    private async Task SweepOrphansInBackgroundAsync(CancellationTokenSource cancellation)
    {
        try { await _gateway.SweepOrphansAsync(cancellation.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception) when (IsExpected(exception)
            || exception is VaultLockedException or ApplicationShuttingDownException) { }
        finally
        {
            Interlocked.CompareExchange(ref _orphanSweepCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        Loading.Reset();
        var orphanSweep = Interlocked.Exchange(ref _orphanSweepCancellation, null);
        orphanSweep?.Cancel();
        ImportCommand.Cancel(); ExportCommand.Cancel(); ReplaceCommand.Cancel(); DeleteCommand.Cancel();
        RefreshCommand.Cancel(); OpenOutsideCommand.Cancel(); SaveMetadataCommand.Cancel();
        _all.Clear();
        Items.Clear();
        Selected = null;
        IsEditingMetadata = false;
        _metadataBase = null;
        EditedFileName = "";
        EditedDescription = "";
        Preview = DocumentPreview.None;
        _search = "";
        Changed(nameof(Search));
        Changed(nameof(IsEmptyState));
        Changed(nameof(IsActivated));
        _sweptThisSession = false;
        Changed(nameof(HasIncompleteDocuments));
    }

    private async Task ImportAsync(CancellationToken cancellationToken)
    {
        var path = _picker.PickToImport(Loc.Get("Documents_EscolherFicheiroParaGuardarNo"));
        if (string.IsNullOrEmpty(path)) return;
        if (!await EnsureActivatedAsync(cancellationToken)) return;

        await RunAsync(Loc.Get("Documents_Importar"), async token =>
        {
            var document = await _gateway.ImportAsync(path, Progress(Loc.Get("Documents_AGuardar")), token);
            await RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            Selected = Items.FirstOrDefault(item => item.DocumentId == document.DocumentId);
            _status(Loc.Get("Documents_0GuardadoNoCofre", document.FileName));
        }, cancellationToken);
    }

    private async Task ExportAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } item) return;
        if (!item.IsUsable) { _status(UnusableReason(item)); return; }

        if (!await _dialogs.ConfirmAsync(
            Loc.Get("Documents_0VaiSerGravadoEm", item.FileName),
            title: Loc.Get("Documents_ExportarParaForaDoCofre"), confirmLabel: Loc.Get("Documents_EscolherDestino"))) return;
        cancellationToken.ThrowIfCancellationRequested();

        var destination = _picker.PickExportDestination(item.FileName);
        if (string.IsNullOrEmpty(destination)) return;

        await RunAsync(Loc.Get("Documents_Exportar2"), async token =>
        {
            var overwrite = false;
            while (true)
            {
                try
                {
                    await _gateway.ExportAsync(item.Document, destination, overwrite, Progress(Loc.Get("Documents_AExportar2")), token);
                    _status(Loc.Get("Documents_0Exportado", item.FileName));
                    return;
                }
                catch (DocumentExportConflictException)
                {
                    if (await _dialogs.ConfirmAsync(Loc.Get("Documents_JaExisteUmFicheiroEm", destination),
                        title: Loc.Get("Documents_SubstituirOFicheiro"), confirmLabel: Loc.Get("Notes_Substituir")))
                    {
                        overwrite = true;
                        continue;
                    }
                    var other = _picker.PickExportDestination(Path.GetFileName(destination));
                    if (string.IsNullOrEmpty(other)) { _status(Loc.Get("Documents_ExportacaoCancelada")); return; }
                    destination = other;
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Materializa uma cópia temporária em claro e entrega-a ao Windows. A recusa por tipo vem primeiro (a alternativa é
    /// exportar) e o aviso vem sempre, sem forma de o desligar.
    /// </summary>
    private async Task OpenOutsideAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } item) return;
        if (!item.IsUsable) { _status(UnusableReason(item)); return; }

        var refusal = ShellExecutePolicy.Classify(item.FileName);
        if (refusal != ShellExecuteRefusal.None)
        {
            await _dialogs.InformAsync(
                Loc.Get("Documents_0NaoEAbertoPelo", item.FileName, ShellExecuteExplanation.For(refusal)),
                title: Loc.Get("Documents_EsteFicheiroNaoSeAbre"));
            return;
        }

        var decision = await _dialogs.AskAboutOpeningOutsideAsync(item.FileName);
        cancellationToken.ThrowIfCancellationRequested();
        if (decision == OpenOutsideDecision.Cancel) return;
        if (decision == OpenOutsideDecision.Export) { await ExportAsync(cancellationToken); return; }

        await RunAsync(Loc.Get("Documents_Abrir"), async token =>
        {
            var opening = await _gateway.OpenOutsideAsync(item.Document, token);
            NotifyOpenings();
            _status(Loc.Get("Documents_0AbertoForaDoCofre", opening.DocumentName));
        }, cancellationToken);
    }

    private async Task ReplaceAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } item) return;
        var path = _picker.PickToImport(Loc.Get("Documents_EscolherONovoConteudoDe", item.FileName));
        if (string.IsNullOrEmpty(path)) return;

        if (!await _dialogs.ConfirmAsync(
            Loc.Get("Documents_OConteudoDe0Passa", item.FileName),
            title: Loc.Get("Documents_SubstituirOConteudo2"), confirmLabel: Loc.Get("Documents_SubstituirConteudo"))) return;
        cancellationToken.ThrowIfCancellationRequested();

        await RunAsync(Loc.Get("Documents_Substituir"), async token =>
        {
            var updated = await _gateway.ReplaceAsync(item.Document, path, Progress(Loc.Get("Documents_ASubstituir")), token);
            await RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            Selected = Items.FirstOrDefault(entry => entry.DocumentId == updated.DocumentId);
            _status(Loc.Get("Documents_ConteudoDe0Substituido", updated.FileName));
        }, cancellationToken);
    }

    private Task BeginMetadataEdit()
    {
        if (Selected is { } item)
        {
            _metadataBase = item.Document;
            EditedFileName = item.FileName;
            EditedDescription = item.Document.Description ?? "";
            IsEditingMetadata = true;
        }
        return Task.CompletedTask;
    }

    private async Task SaveMetadataAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } item) return;
        var description = string.IsNullOrWhiteSpace(EditedDescription) ? null : EditedDescription.Trim();
        var candidate = (_metadataBase ?? item.Document) with { FileName = EditedFileName.Trim(), Description = description };
        await RunAsync(Loc.Get("Documents_GuardarOsDetalhes"), async token =>
        {
            var updated = await _gateway.UpdateAsync(candidate, token);
            IsEditingMetadata = false;
            _metadataBase = null;
            await RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            Selected = Items.FirstOrDefault(entry => entry.DocumentId == updated.DocumentId);
            _status(Loc.Get("Documents_DetalhesDoDocumentoAtualizados"));
        }, cancellationToken);
    }

    private Task CancelMetadataEdit()
    {
        IsEditingMetadata = false;
        _metadataBase = null;
        if (Selected is { } item) { EditedFileName = item.FileName; EditedDescription = item.Document.Description ?? ""; }
        return Task.CompletedTask;
    }

    private Task<bool> ConfirmDeleteAsync()
    {
        if (Selected is not { } item) return Task.FromResult(false);

        // Mais forte quando o documento está ligado a entradas: apagá-lo não apaga as entradas,
        // mas tira-o de todas elas, e isso é uma consequência que não se vê a partir da lista.
        return item.LinkCount == 0
            ? _dialogs.ConfirmAsync(Loc.Get("Documents_0EApagadoDoCofre", item.FileName),
                title: Loc.Get("Documents_ApagarDocumento2"), confirmLabel: Loc.Get("Documents_Apagar"))
            : _dialogs.ConfirmAsync(
                Loc.Get("Documents_0EstaAssociadoA1", item.FileName, item.LinkCount),
                title: Loc.Get("Documents_ApagarUmDocumentoAssociado"), confirmLabel: Loc.Get("Documents_ApagarMesmoAssim"));
    }

    private void Project()
    {
        var filtered = _all.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(_search))
        {
            var needle = _search.Trim();
            filtered = filtered.Where(item =>
                item.FileName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || (item.Document.Description?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        filtered = _sort switch
        {
            DocumentSort.NameAscending => filtered.OrderBy(item => item.FileName, StringComparer.CurrentCultureIgnoreCase),
            DocumentSort.LargestFirst => filtered.OrderByDescending(item => item.SizeBytes),
            _ => filtered.OrderByDescending(item => item.UpdatedUtc)
        };

        var selected = Selected?.DocumentId;
        Items.Clear();
        foreach (var item in filtered) Items.Add(item);
        Selected = selected is null ? null : Items.FirstOrDefault(item => item.DocumentId == selected);
        Changed(nameof(IsEmptyState));
        Changed(nameof(HasIncompleteDocuments));
        Changed(nameof(TotalCount));
        Changed(nameof(HasNoResults));
    }

    private async Task RunAsync(string what, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsBusy) return;
        IsBusy = true;
        try { await work(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (_unlocked()) _status(Loc.Get("Documents_OperacaoDe0Cancelada", what));
        }
        catch (VaultLockedException) { _status(Loc.Get("Documents_OCofreFoiBloqueado")); }
        catch (DocumentTooLargeException tooLarge) { _status(tooLarge.Message); }
        catch (DocumentInconsistencyException inconsistency) { _status(inconsistency.Message); }
        catch (VaultConcurrencyException) { _status(Loc.Get("Documents_ODocumentoMudouEntretantoAtualiza")); }
        catch (Exception exception) when (IsExpected(exception)) { _status(Loc.Get("Documents_NaoFoiPossivel0O", what)); }
        finally { IsBusy = false; }
    }

    private IProgress<long> Progress(string verb) => new Reporter(_status, verb);

    private static bool IsExpected(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidDataException
            or VaultFormatException or VaultAuthenticationException or DocumentMetadataException;

    private void NotifyCommands()
    {
        ImportCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        ReplaceCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        OpenOutsideCommand.NotifyCanExecuteChanged();
        CleanTemporaryCommand.NotifyCanExecuteChanged();
        EditMetadataCommand.NotifyCanExecuteChanged();
        SaveMetadataCommand.NotifyCanExecuteChanged();
        CancelMetadataCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// O progresso de guardar, substituir e exportar, na linha de estado. O relatório pode chegar da thread de trabalho
    /// e o aviso mexe na janela: por isso o contexto da interface é apanhado à criação e a mensagem entregue lá.
    /// </summary>
    private sealed class Reporter(Action<string> status, string verb) : IProgress<long>
    {
        private readonly SynchronizationContext? _context = SynchronizationContext.Current;

        public void Report(long value)
        {
            var message = $"{verb}... {value / 1024:N0} KB";
            if (_context is null || ReferenceEquals(SynchronizationContext.Current, _context)) status(message);
            else _context.Post(_ => status(message), null);
        }
    }
}
