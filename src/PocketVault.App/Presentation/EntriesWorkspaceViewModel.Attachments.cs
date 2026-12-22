// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public sealed partial class EntriesWorkspaceViewModel
{
    private IDocumentGateway _attachmentGateway = null!;
    private IDocumentFilePicker _attachmentPicker = null!;
    private CancellationTokenSource? _attachmentCancellation;
    private int _attachmentGeneration;
    private bool _isAttachmentBusy, _isAttachmentLoading;
    private string _attachmentStatus = "";
    private DocumentListItem? _existingAttachment;

    public ObservableCollection<DocumentListItem> Attachments { get; } = [];
    public ObservableCollection<DocumentListItem> AvailableAttachments { get; } = [];
    public DocumentListItem? ExistingAttachment
    {
        get => _existingAttachment;
        set { Set(ref _existingAttachment, value); NotifyAttachmentCommands(); }
    }
    public bool CanManageAttachments => IsUnlocked && _selectedEntry is not null && !IsBusy && !IsAttachmentBusy && !IsAttachmentLoading;
    public bool IsAttachmentBusy { get => _isAttachmentBusy; private set { Set(ref _isAttachmentBusy, value); NotifyAttachments(); } }
    public bool IsAttachmentLoading { get => _isAttachmentLoading; private set { Set(ref _isAttachmentLoading, value); NotifyAttachments(); } }
    private LoadingGate? _attachmentGate;
    private LoadingGate AttachmentLoading => _attachmentGate ??= new LoadingGate(() => Changed(nameof(ShowAttachmentSkeleton)));
    /// <summary>Esqueleto da lista de anexos: só se a leitura passar de ~150 ms.</summary>
    public bool ShowAttachmentSkeleton => AttachmentLoading.IsVisible && Attachments.Count == 0;
    public bool HasAttachments => Attachments.Count != 0;
    public bool HasAvailableAttachments => AvailableAttachments.Count != 0;
    public string AttachmentGuidance => _selectedEntry is null ? Loc.Get("EntriesWorkspaceAttachments_GuardaAPalavraPasseAntes") : HasAttachments ? Loc.Get("EntriesWorkspaceAttachments_RemoverAAssociacaoMantemO") : Loc.Get("EntriesWorkspaceAttachments_AindaNaoHaAnexosAdiciona");
    public string AttachmentStatus { get => _attachmentStatus; private set => Set(ref _attachmentStatus, value); }
    public AsyncRelayCommand ImportAttachmentCommand { get; private set; } = null!;
    public AsyncRelayCommand ChooseExistingAttachmentCommand { get; private set; } = null!;
    public AsyncRelayCommand LinkAttachmentCommand { get; private set; } = null!;
    public AsyncRelayCommand UnlinkAttachmentCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenAttachmentCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportAttachmentCommand { get; private set; } = null!;
    public RelayCommand CancelAttachmentCommand { get; private set; } = null!;

    private void InitializeAttachments(IDocumentGateway? gateway, IDocumentFilePicker? picker)
    {
        _attachmentGateway = gateway ?? new NoDocuments();
        _attachmentPicker = picker ?? new NoAttachmentPicker();
        ImportAttachmentCommand = new(_ => RunAttachmentAsync(ImportAttachmentAsync), _ => CanManageAttachments);
        ChooseExistingAttachmentCommand = new(_ => RunAttachmentAsync(async context =>
        {
            var documents = await _attachmentGateway.ListAsync(context.Token);
            if (!IsCurrent(context)) return;
            AvailableAttachments.Clear();
            foreach (var item in documents.Where(item => !item.Document.Links.Contains(context.EntryId))) AvailableAttachments.Add(item);
            ExistingAttachment = null;
            NotifyAttachments();
            SetAttachmentStatus(AvailableAttachments.Count == 0 ? Loc.Get("EntriesWorkspaceAttachments_NaoHaOutrosDocumentosPara") : Loc.Get("EntriesWorkspaceAttachments_EscolheODocumentoEConfirma"));
        }), _ => CanManageAttachments);
        LinkAttachmentCommand = new(_ => RunAttachmentAsync(async context =>
        {
            var item = ExistingAttachment;
            if (item is null || !AvailableAttachments.Contains(item)) return;
            await _attachmentGateway.LinkToEntryAsync(item.Document, context.EntryId, context.Token);
            if (!IsCurrent(context)) return;
            AvailableAttachments.Clear(); ExistingAttachment = null;
            if (await LoadAttachmentsAsync(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_DocumentoAssociadoAPalavraPasse"));
        }), _ => CanManageAttachments && ExistingAttachment is not null);
        UnlinkAttachmentCommand = new(item => RunAttachmentAsync(async context =>
        {
            if (item is not DocumentListItem attachment || !Attachments.Contains(attachment)) return;
            await _attachmentGateway.UnlinkFromEntryAsync(attachment.Document, context.EntryId, context.Token);
            if (await LoadAttachmentsAsync(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_AssociacaoRemovidaOFicheiroContinua"));
        }), _ => CanManageAttachments);
        OpenAttachmentCommand = new(item => RunAttachmentAsync(context => OpenAttachmentAsync(context, item as DocumentListItem)), _ => CanManageAttachments);
        ExportAttachmentCommand = new(item => RunAttachmentAsync(context => ExportAttachmentAsync(context, item as DocumentListItem)), _ => CanManageAttachments);
        CancelAttachmentCommand = new(_ => _attachmentCancellation?.Cancel(), _ => IsAttachmentBusy);
    }

    private void ResetAttachments()
    {
        ++_attachmentGeneration;
        _attachmentCancellation?.Cancel();
        _attachmentCancellation?.Dispose(); _attachmentCancellation = null;
        Attachments.Clear(); AvailableAttachments.Clear(); ExistingAttachment = null;
        AttachmentStatus = ""; IsAttachmentBusy = false; IsAttachmentLoading = false;
        NotifyAttachments();
    }

    private AttachmentContext? CaptureAttachmentContext()
    {
        if (_session is not { IsUnlocked: true } session || _selectedEntry is not { } entry) return null;
        _attachmentCancellation ??= CancellationTokenSource.CreateLinkedTokenSource(session.CancellationToken);
        return new(session, entry.Id, _attachmentGeneration, _attachmentCancellation.Token);
    }

    private bool IsCurrent(AttachmentContext context) => context.Generation == _attachmentGeneration
        && ReferenceEquals(context.Session, _session) && context.Session.IsUnlocked && _selectedEntry?.Id == context.EntryId;

    private async Task RefreshAttachmentsAsync()
    {
        if (CaptureAttachmentContext() is { } context) await LoadAttachmentsAsync(context);
    }

    private async Task<bool> LoadAttachmentsAsync(AttachmentContext context)
    {
        if (!IsCurrent(context)) return false;
        IsAttachmentLoading = true;
        using var skeleton = AttachmentLoading.Begin();
        try
        {
            var documents = await _attachmentGateway.ListForEntryAsync(context.EntryId, context.Token);
            if (!IsCurrent(context)) return false;
            Attachments.Clear();
            foreach (var item in documents) Attachments.Add(item);
            NotifyAttachments();
            return true;
        }
        catch (OperationCanceledException) { if (IsCurrent(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_LeituraDosAnexosCancelada")); }
        catch (VaultLockedException) { }
        catch (Exception exception) when (IsAttachmentFailure(exception))
        { if (IsCurrent(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_NaoFoiPossivelCarregarOs")); }
        finally { if (IsCurrent(context)) IsAttachmentLoading = false; }
        return false;
    }

    private async Task RunAttachmentAsync(Func<AttachmentContext, Task> operation)
    {
        if (!CanManageAttachments || CaptureAttachmentContext() is not { } context) return;
        if (context.Token.IsCancellationRequested)
        {
            _attachmentCancellation?.Dispose(); _attachmentCancellation = null;
            context = CaptureAttachmentContext()!;
        }
        IsAttachmentBusy = true;
        try { await operation(context); }
        catch (OperationCanceledException) { if (IsCurrent(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_OperacaoDeAnexoCancelada")); }
        catch (VaultLockedException) { }
        catch (VaultConcurrencyException)
        {
            if (!IsCurrent(context)) return;
            AvailableAttachments.Clear(); ExistingAttachment = null;
            var refreshed = await LoadAttachmentsAsync(context);
            if (IsCurrent(context)) SetAttachmentStatus(refreshed ? Loc.Get("EntriesWorkspaceAttachments_ODocumentoMudouEntretantoA") : Loc.Get("EntriesWorkspaceAttachments_ODocumentoMudouEntretantoE"));
        }
        catch (Exception exception) when (IsAttachmentFailure(exception))
        { if (IsCurrent(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_NaoFoiPossivelConcluirA")); }
        finally { if (IsCurrent(context)) IsAttachmentBusy = false; }
    }

    private async Task ImportAttachmentAsync(AttachmentContext context)
    {
        var path = _attachmentPicker.PickToImport(Loc.Get("EntriesWorkspaceAttachments_EscolherFicheiroParaAnexarA"));
        if (string.IsNullOrEmpty(path) || !IsCurrent(context)) return;
        if (!_attachmentGateway.IsActivated)
        {
            if (!await _dialogs.ConfirmAsync(Loc.Get("DocumentsTransfer_GuardarDocumentosAtualizaOFormato"), Loc.Get("DocumentsTransfer_AtivarDocumentosNesteCofre"), Loc.Get("DocumentsTransfer_AtivarDocumentos")) || !IsCurrent(context)) return;
            var password = await _dialogs.RequestMasterPasswordAsync(Loc.Get("DocumentsTransfer_AAtualizacaoDoFormatoPrecisa"));
            if (string.IsNullOrEmpty(password) || !IsCurrent(context)) return;
            await _attachmentGateway.ActivateAsync(password, context.Token);
            if (!IsCurrent(context)) return;
        }
        await _attachmentGateway.ImportForEntryAsync(context.EntryId, path, AttachmentProgress(context, Loc.Get("Documents_AGuardar")), context.Token);
        if (await LoadAttachmentsAsync(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_FicheiroAnexadoAPalavraPasse"));
    }

    private bool CheckAttachment(AttachmentContext context, DocumentListItem? item)
    {
        if (!IsCurrent(context) || item is null || !Attachments.Contains(item)) return false;
        if (item.IsUsable) return true;
        SetAttachmentStatus(item.Availability switch
        {
            DocumentAvailability.Missing => Loc.Get("EntriesWorkspaceAttachments_OFicheiroNaoEstaNeste"),
            DocumentAvailability.Truncated => Loc.Get("EntriesWorkspaceAttachments_OFicheiroEstaIncompletoRecupera"),
            _ => Loc.Get("EntriesWorkspaceAttachments_OFicheiroNaoPodeSer")
        });
        return false;
    }

    private async Task OpenAttachmentAsync(AttachmentContext context, DocumentListItem? item)
    {
        if (!CheckAttachment(context, item)) return;
        var refusal = ShellExecutePolicy.Classify(item!.FileName);
        if (refusal != ShellExecuteRefusal.None)
        {
            await _dialogs.InformAsync(Loc.Get("EntriesWorkspaceAttachments_EsteFicheiroNaoSeAbre", ShellExecuteExplanation.For(refusal)), Loc.Get("Documents_EsteFicheiroNaoSeAbre"));
            return;
        }
        var decision = await _dialogs.AskAboutOpeningOutsideAsync(item.FileName);
        if (!IsCurrent(context) || decision == OpenOutsideDecision.Cancel) return;
        if (decision == OpenOutsideDecision.Export) { await ExportAttachmentAsync(context, item); return; }
        await _attachmentGateway.OpenOutsideAsync(item.Document, context.Token);
        if (IsCurrent(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_FicheiroAbertoForaDoCofre"));
    }

    private async Task ExportAttachmentAsync(AttachmentContext context, DocumentListItem? item)
    {
        if (!CheckAttachment(context, item)) return;
        if (!await _dialogs.ConfirmAsync(Loc.Get("EntriesWorkspaceAttachments_ACopiaVaiSerGravada"), Loc.Get("EntriesWorkspaceAttachments_GuardarUmaCopiaForaDo"), Loc.Get("Documents_EscolherDestino")) || !IsCurrent(context)) return;
        var destination = _attachmentPicker.PickExportDestination(item!.FileName);
        if (string.IsNullOrEmpty(destination) || !IsCurrent(context)) return;
        var overwrite = false;
        while (IsCurrent(context))
        {
            try
            {
                await _attachmentGateway.ExportAsync(item.Document, destination, overwrite, AttachmentProgress(context, Loc.Get("Documents_AExportar2")), context.Token);
                if (IsCurrent(context)) SetAttachmentStatus(Loc.Get("EntriesWorkspaceAttachments_CopiaGuardadaForaDoCofre"));
                return;
            }
            catch (DocumentExportConflictException)
            {
                overwrite = await _dialogs.ConfirmAsync(Loc.Get("EntriesWorkspaceAttachments_JaExisteUmFicheiroNesse"), Loc.Get("Documents_SubstituirOFicheiro"), Loc.Get("Notes_Substituir"));
                if (!IsCurrent(context)) return;
                if (overwrite) continue;
                destination = _attachmentPicker.PickExportDestination(item.FileName);
                if (string.IsNullOrEmpty(destination)) { SetAttachmentStatus(Loc.Get("Documents_ExportacaoCancelada")); return; }
            }
        }
    }

    private IProgress<long> AttachmentProgress(AttachmentContext context, string verb) => new AttachmentReporter(value =>
    { if (IsCurrent(context)) SetAttachmentStatus($"{verb}… {value / 1024:N0} KB"); });
    private void SetAttachmentStatus(string message) { AttachmentStatus = message; Status = message; }
    private static bool IsAttachmentFailure(Exception exception) => exception is IOException or UnauthorizedAccessException
        or VaultFormatException or VaultAuthenticationException or DocumentMetadataException or DocumentInconsistencyException
        or DocumentTooLargeException or ShellExecuteRefusedException;

    private void NotifyAttachments()
    {
        foreach (var name in new[] { nameof(CanManageAttachments), nameof(AttachmentGuidance), nameof(HasAttachments), nameof(HasAvailableAttachments) }) Changed(name);
        NotifyAttachmentCommands();
    }
    private void NotifyAttachmentCommands()
    {
        ImportAttachmentCommand?.NotifyCanExecuteChanged(); ChooseExistingAttachmentCommand?.NotifyCanExecuteChanged();
        LinkAttachmentCommand?.NotifyCanExecuteChanged(); UnlinkAttachmentCommand?.NotifyCanExecuteChanged();
        OpenAttachmentCommand?.NotifyCanExecuteChanged(); ExportAttachmentCommand?.NotifyCanExecuteChanged();
        CancelAttachmentCommand?.NotifyCanExecuteChanged();
    }
    private sealed record AttachmentContext(IVaultSession Session, Guid EntryId, int Generation, CancellationToken Token);
    private sealed class NoAttachmentPicker : IDocumentFilePicker
    {
        public string? PickToImport(string title) => null;
        public string? PickExportDestination(string suggestedName) => null;
    }
    private sealed class AttachmentReporter(Action<long> report) : IProgress<long>
    {
        private readonly SynchronizationContext? _context = SynchronizationContext.Current;
        public void Report(long value)
        {
            if (_context is null || ReferenceEquals(SynchronizationContext.Current, _context)) report(value);
            else _context.Post(_ => report(value), null);
        }
    }
}
