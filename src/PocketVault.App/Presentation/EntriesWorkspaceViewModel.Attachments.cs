// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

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
    public string AttachmentGuidance => _selectedEntry is null ? "Guarda a palavra-passe antes de adicionar anexos." : HasAttachments ? "Remover a associação mantém o ficheiro no cofre." : "Ainda não há anexos. Adiciona um ficheiro ou escolhe um documento do cofre.";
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
            SetAttachmentStatus(AvailableAttachments.Count == 0 ? "Não há outros documentos para associar." : "Escolhe o documento e confirma a associação.");
        }), _ => CanManageAttachments);
        LinkAttachmentCommand = new(_ => RunAttachmentAsync(async context =>
        {
            var item = ExistingAttachment;
            if (item is null || !AvailableAttachments.Contains(item)) return;
            await _attachmentGateway.LinkToEntryAsync(item.Document, context.EntryId, context.Token);
            if (!IsCurrent(context)) return;
            AvailableAttachments.Clear(); ExistingAttachment = null;
            if (await LoadAttachmentsAsync(context)) SetAttachmentStatus("✓ Documento associado à palavra-passe.");
        }), _ => CanManageAttachments && ExistingAttachment is not null);
        UnlinkAttachmentCommand = new(item => RunAttachmentAsync(async context =>
        {
            if (item is not DocumentListItem attachment || !Attachments.Contains(attachment)) return;
            await _attachmentGateway.UnlinkFromEntryAsync(attachment.Document, context.EntryId, context.Token);
            if (await LoadAttachmentsAsync(context)) SetAttachmentStatus("✓ Associação removida. O ficheiro continua no cofre.");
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
        catch (OperationCanceledException) { if (IsCurrent(context)) SetAttachmentStatus("Leitura dos anexos cancelada."); }
        catch (VaultLockedException) { }
        catch (Exception exception) when (IsAttachmentFailure(exception))
        { if (IsCurrent(context)) SetAttachmentStatus("Não foi possível carregar os anexos. Tenta abrir a palavra-passe novamente."); }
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
        catch (OperationCanceledException) { if (IsCurrent(context)) SetAttachmentStatus("Operação de anexo cancelada."); }
        catch (VaultLockedException) { }
        catch (VaultConcurrencyException)
        {
            if (!IsCurrent(context)) return;
            AvailableAttachments.Clear(); ExistingAttachment = null;
            var refreshed = await LoadAttachmentsAsync(context);
            if (IsCurrent(context)) SetAttachmentStatus(refreshed ? "O documento mudou entretanto. A lista foi atualizada; escolhe o documento de novo e tenta novamente." : "O documento mudou entretanto e não foi possível atualizar a lista. Abre a palavra-passe novamente.");
        }
        catch (Exception exception) when (IsAttachmentFailure(exception))
        { if (IsCurrent(context)) SetAttachmentStatus("Não foi possível concluir a operação de anexo."); }
        finally { if (IsCurrent(context)) IsAttachmentBusy = false; }
    }

    private async Task ImportAttachmentAsync(AttachmentContext context)
    {
        var path = _attachmentPicker.PickToImport("Escolher ficheiro para anexar à palavra-passe");
        if (string.IsNullOrEmpty(path) || !IsCurrent(context)) return;
        if (!_attachmentGateway.IsActivated)
        {
            if (!await _dialogs.ConfirmAsync("Guardar documentos atualiza o formato deste cofre. Versões antigas do PocketVault poderão deixar de o abrir. É uma alteração única.", "Ativar documentos neste cofre?", "Ativar documentos") || !IsCurrent(context)) return;
            var password = await _dialogs.RequestMasterPasswordAsync("A atualização do formato precisa da palavra-passe principal deste cofre.");
            if (string.IsNullOrEmpty(password) || !IsCurrent(context)) return;
            await _attachmentGateway.ActivateAsync(password, context.Token);
            if (!IsCurrent(context)) return;
        }
        await _attachmentGateway.ImportForEntryAsync(context.EntryId, path, AttachmentProgress(context, "A guardar"), context.Token);
        if (await LoadAttachmentsAsync(context)) SetAttachmentStatus("✓ Ficheiro anexado à palavra-passe.");
    }

    private bool CheckAttachment(AttachmentContext context, DocumentListItem? item)
    {
        if (!IsCurrent(context) || item is null || !Attachments.Contains(item)) return false;
        if (item.IsUsable) return true;
        SetAttachmentStatus(item.Availability switch
        {
            DocumentAvailability.Missing => "O ficheiro não está neste dispositivo. Recupera-o de uma cópia de segurança.",
            DocumentAvailability.Truncated => "O ficheiro está incompleto. Recupera-o de uma cópia de segurança.",
            _ => "O ficheiro não pôde ser lido."
        });
        return false;
    }

    private async Task OpenAttachmentAsync(AttachmentContext context, DocumentListItem? item)
    {
        if (!CheckAttachment(context, item)) return;
        var refusal = ShellExecutePolicy.Classify(item!.FileName);
        if (refusal != ShellExecuteRefusal.None)
        {
            await _dialogs.InformAsync($"Este ficheiro não se abre daqui. {ShellExecutePolicy.Explain(refusal)} Podes guardar uma cópia e decidir a partir daí.", "Este ficheiro não se abre daqui");
            return;
        }
        var decision = await _dialogs.AskAboutOpeningOutsideAsync(item.FileName);
        if (!IsCurrent(context) || decision == OpenOutsideDecision.Cancel) return;
        if (decision == OpenOutsideDecision.Export) { await ExportAttachmentAsync(context, item); return; }
        await _attachmentGateway.OpenOutsideAsync(item.Document, context.Token);
        if (IsCurrent(context)) SetAttachmentStatus("Ficheiro aberto fora do cofre. A cópia temporária é apagada quando o programa a largar.");
    }

    private async Task ExportAttachmentAsync(AttachmentContext context, DocumentListItem? item)
    {
        if (!CheckAttachment(context, item)) return;
        if (!await _dialogs.ConfirmAsync("A cópia vai ser gravada em claro, fora do PocketVault. A partir daí deixa de estar protegida pelo cofre.", "Guardar uma cópia fora do cofre?", "Escolher destino") || !IsCurrent(context)) return;
        var destination = _attachmentPicker.PickExportDestination(item!.FileName);
        if (string.IsNullOrEmpty(destination) || !IsCurrent(context)) return;
        var overwrite = false;
        while (IsCurrent(context))
        {
            try
            {
                await _attachmentGateway.ExportAsync(item.Document, destination, overwrite, AttachmentProgress(context, "A exportar"), context.Token);
                if (IsCurrent(context)) SetAttachmentStatus("✓ Cópia guardada fora do cofre.");
                return;
            }
            catch (DocumentExportConflictException)
            {
                overwrite = await _dialogs.ConfirmAsync("Já existe um ficheiro nesse destino.", "Substituir o ficheiro?", "Substituir");
                if (!IsCurrent(context)) return;
                if (overwrite) continue;
                destination = _attachmentPicker.PickExportDestination(item.FileName);
                if (string.IsNullOrEmpty(destination)) { SetAttachmentStatus("Exportação cancelada."); return; }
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
