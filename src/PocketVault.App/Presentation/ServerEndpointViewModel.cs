// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Sync;
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Permite escolher localmente o único Server, sem transportar credenciais nesta configuração.</summary>
public sealed class ServerEndpointViewModel : ObservableViewModel
{
    private readonly IDesktopServerEndpointStore _store;
    private readonly Action<string> _status;
    private readonly Func<string, string, CancellationToken, Task> _register;
    private readonly IUiDialogService _dialogs;
    private readonly Func<CancellationToken, Task<IReadOnlyList<SyncConflict>>> _readConflicts;
    private readonly Func<Guid, CancellationToken, Task> _keepRemote;
    private readonly Func<Guid, CancellationToken, Task> _keepLocalEntry;
    private readonly Func<Guid, CancellationToken, Task> _keepLocalNote;
    private readonly Func<Guid, CancellationToken, Task> _keepLocalDocument;
    private readonly Func<Guid, CancellationToken, Task> _keepBothEntry;
    private readonly Func<Guid, CancellationToken, Task> _keepBothNote;
    private readonly Func<Guid, CancellationToken, Task> _keepBothDocument;
    private string _address = "";
    private string _installationName = "PocketVault Desktop";
    private string _totpCode = "";
    private string? _message;
    private int _conflictGeneration;
    private int _lifecycleGeneration;

    public ServerEndpointViewModel(IDesktopServerEndpointStore store, Action<string> status,
        Func<string, string, CancellationToken, Task> register, IUiDialogService dialogs,
        Func<CancellationToken, Task<IReadOnlyList<SyncConflict>>> readConflicts,
        Func<Guid, CancellationToken, Task> keepRemote, Func<Guid, CancellationToken, Task> keepLocalEntry,
        Func<Guid, CancellationToken, Task> keepLocalNote, Func<Guid, CancellationToken, Task> keepLocalDocument,
        Func<Guid, CancellationToken, Task> keepBothEntry,
        Func<Guid, CancellationToken, Task> keepBothNote,
        Func<Guid, CancellationToken, Task>? keepBothDocument = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _register = register ?? throw new ArgumentNullException(nameof(register));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _readConflicts = readConflicts ?? throw new ArgumentNullException(nameof(readConflicts));
        _keepRemote = keepRemote ?? throw new ArgumentNullException(nameof(keepRemote));
        _keepLocalEntry = keepLocalEntry ?? throw new ArgumentNullException(nameof(keepLocalEntry));
        _keepLocalNote = keepLocalNote ?? throw new ArgumentNullException(nameof(keepLocalNote));
        _keepLocalDocument = keepLocalDocument ?? throw new ArgumentNullException(nameof(keepLocalDocument));
        _keepBothEntry = keepBothEntry ?? throw new ArgumentNullException(nameof(keepBothEntry));
        _keepBothNote = keepBothNote ?? throw new ArgumentNullException(nameof(keepBothNote));
        _keepBothDocument = keepBothDocument ?? ((_, _) => throw new InvalidOperationException());
        SaveCommand = new AsyncRelayCommand((_, cancellationToken) => SaveAsync(cancellationToken));
        RegisterCommand = new AsyncRelayCommand((_, cancellationToken) => RegisterAsync(cancellationToken), _ => CanRegister);
        KeepRemoteCommand = new AsyncRelayCommand((item, cancellationToken) => KeepRemoteAsync(item as SyncConflictItem, cancellationToken));
        KeepLocalCommand = new AsyncRelayCommand((item, cancellationToken) => KeepLocalAsync(item as SyncConflictItem, cancellationToken));
        KeepBothCommand = new AsyncRelayCommand((item, cancellationToken) => KeepBothAsync(item as SyncConflictItem, cancellationToken));
    }

    public string Address { get => _address; set => Set(ref _address, value ?? ""); }
    public string InstallationName { get => _installationName; set { Set(ref _installationName, value ?? ""); Changed(nameof(CanRegister)); RegisterCommand.NotifyCanExecuteChanged(); } }
    public string TotpCode { get => _totpCode; set { Set(ref _totpCode, value ?? ""); Changed(nameof(CanRegister)); RegisterCommand.NotifyCanExecuteChanged(); } }
    public bool CanRegister => !string.IsNullOrWhiteSpace(InstallationName) && !string.IsNullOrWhiteSpace(TotpCode);
    public string? Message { get => _message; private set { Set(ref _message, value); Changed(nameof(HasMessage)); } }
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand RegisterCommand { get; }
    public AsyncRelayCommand KeepRemoteCommand { get; }
    public AsyncRelayCommand KeepLocalCommand { get; }
    public AsyncRelayCommand KeepBothCommand { get; }
    public ObservableCollection<SyncConflictItem> Conflicts { get; } = [];
    public bool HasConflicts => Conflicts.Count != 0;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var endpoint = await _store.LoadAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        Address = endpoint?.Address.AbsoluteUri ?? "";
    }

    public async Task LoadConflictsAsync(CancellationToken cancellationToken = default, Func<bool>? isCurrent = null)
    {
        var generation = Interlocked.Increment(ref _conflictGeneration);
        try
        {
            var conflicts = await _readConflicts(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != Volatile.Read(ref _conflictGeneration) || (isCurrent is not null && !isCurrent())) return;
            Conflicts.Clear();
            foreach (var conflict in conflicts)
                Conflicts.Add(new SyncConflictItem(conflict));
            Changed(nameof(HasConflicts));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is VaultLockedException or InvalidOperationException or IOException)
        {
            if (generation != Volatile.Read(ref _conflictGeneration) || (isCurrent is not null && !isCurrent())) return;
            Conflicts.Clear();
            Changed(nameof(HasConflicts));
        }
    }

    public void ClearConflicts()
    {
        Interlocked.Increment(ref _conflictGeneration);
        Interlocked.Increment(ref _lifecycleGeneration);
        TotpCode = "";
        Conflicts.Clear();
        Changed(nameof(HasConflicts));
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!Uri.TryCreate(Address, UriKind.Absolute, out var address)) throw new ArgumentException();
            await _store.SaveAsync(new DesktopServerEndpoint(address), cancellationToken);
            var saved = await _store.LoadAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Address = saved!.Address.AbsoluteUri;
            Message = Loc.Get("ServerEndpoint_EnderecoDoServidorGuardado");
            _status(Loc.Get("ServerEndpoint_EnderecoDoServidorGuardado2"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = Loc.Get("ServerEndpoint_IndicaUmEnderecoHTTPSValido");
        }
    }

    private async Task RegisterAsync(CancellationToken cancellationToken)
    {
        var generation = Volatile.Read(ref _lifecycleGeneration);
        try
        {
            await _register(InstallationName, TotpCode, cancellationToken);
            if (generation != Volatile.Read(ref _lifecycleGeneration)) return;
            TotpCode = "";
            Message = Loc.Get("ServerEndpoint_ASincronizacaoFicouLigadaNesta");
            _status(Loc.Get("ServerEndpoint_SincronizacaoAtivadaNestaInstalacao"));
        }
        catch (SyncAccountLinkRequiredException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = Loc.Get("ServerEndpoint_EstaInstalacaoAindaNaoEsta");
        }
        catch (SyncAccountLinkRejectedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = Loc.Get("ServerEndpoint_OServidorJaNaoAceita");
        }
        catch (SyncRegistrationRejectedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = Loc.Get("ServerEndpoint_OCodigoNaoFoiAceite");
        }
        catch (SyncRegistrationDeviceLimitException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = Loc.Get("ServerEndpoint_EstaContaJaTemO");
        }
        catch (SyncRegistrationLockedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = Loc.Get("ServerEndpoint_DemasiadasTentativasAguardaUnsMinuto");
        }
        catch (SyncRegistrationOutcomeUnknownException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            // O código do autenticador é de uso único: se o pedido chegou ao servidor, já foi gasto e pode ter ficado uma instalação a meio.
            Message = Loc.Get("ServerEndpoint_ALigacaoFalhouAMeio");
        }
        catch (SyncRegistrationNotSavedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = Loc.Get("ServerEndpoint_OServidorRegistouEstaInstalacao");
        }
        catch (Exception exception) when (generation == Volatile.Read(ref _lifecycleGeneration)
            && (exception is SyncRegistrationProtocolException or SyncTransportException
                or InvalidOperationException or VaultLockedException or IOException or UnauthorizedAccessException))
        {
            Message = Loc.Get("ServerEndpoint_NaoFoiPossivelLigarA");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            if (generation == Volatile.Read(ref _lifecycleGeneration)) TotpCode = "";
        }
    }

    private async Task KeepRemoteAsync(SyncConflictItem? item, CancellationToken cancellationToken)
    {
        if (item is null) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("ServerEndpoint_VaisDescartarAAlteracaoLocal"),
            Loc.Get("ServerEndpoint_UsarVersaoDoServidor"), Loc.Get("ServerEndpoint_UsarVersaoDoServidor"));
        if (!confirmed) return;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _keepRemote(item.OperationId, cancellationToken);
            Conflicts.Remove(item);
            Changed(nameof(HasConflicts));
            Message = Loc.Get("ServerEndpoint_MantivesteAVersaoDoServidor");
            _status(Loc.Get("ServerEndpoint_ConflitoResolvidoComAVersao"));
        }
        catch (Exception exception) when (exception is VaultLockedException or InvalidOperationException or IOException)
        {
            Message = Loc.Get("ServerEndpoint_NaoFoiPossivelResolverEste");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task KeepLocalAsync(SyncConflictItem? item, CancellationToken cancellationToken)
    {
        if (item is null || !item.CanKeepLocal) return;
        var action = item.OperationKind == SyncOperationKind.Delete
            ? Loc.Get("ServerEndpoint_VaisManterAEliminacaoLocal", item.RecordType.ToLowerInvariant())
            : Loc.Get("ServerEndpoint_VaisManterAAlteracaoLocal", item.RecordType.ToLowerInvariant());
        var confirmed = await _dialogs.ConfirmAsync(
            action,
            Loc.Get("ServerEndpoint_ManterVersaoLocal"), Loc.Get("ServerEndpoint_ManterVersaoLocal"));
        if (!confirmed) return;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resolver = item.Type switch
            {
                VaultRecordType.Entry => _keepLocalEntry,
                VaultRecordType.Note => _keepLocalNote,
                VaultRecordType.Document => _keepLocalDocument,
                _ => throw new InvalidOperationException()
            };
            await resolver(item.OperationId, cancellationToken);
            Conflicts.Remove(item);
            Changed(nameof(HasConflicts));
            Message = Loc.Get("ServerEndpoint_MantivesteAVersaoLocalSincroniza");
            _status(Loc.Get("ServerEndpoint_ConflitoResolvidoComAVersao2"));
        }
        catch (Exception exception) when (exception is VaultLockedException or VaultConcurrencyException
            or InvalidOperationException or IOException)
        {
            Message = Loc.Get("ServerEndpoint_NaoFoiPossivelManterA");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task KeepBothAsync(SyncConflictItem? item, CancellationToken cancellationToken)
    {
        if (item is null || !item.CanKeepBoth) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("ServerEndpoint_VaisManterAVersaoDo", item.RecordType.ToLowerInvariant()),
            Loc.Get("ServerEndpoint_ManterAmbasAsVersoes"), Loc.Get("Settings_ManterAmbas"));
        if (!confirmed) return;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resolver = item.Type switch
            {
                VaultRecordType.Entry => _keepBothEntry,
                VaultRecordType.Note => _keepBothNote,
                VaultRecordType.Document => _keepBothDocument,
                _ => throw new InvalidOperationException()
            };
            await resolver(item.OperationId, cancellationToken);
            Conflicts.Remove(item);
            Changed(nameof(HasConflicts));
            Message = Loc.Get("ServerEndpoint_MantivesteAmbasAsVersoesSincroniza");
            _status(Loc.Get("ServerEndpoint_ConflitoResolvidoMantendoAmbasAs"));
        }
        catch (Exception exception) when (exception is VaultLockedException or VaultConcurrencyException
            or InvalidOperationException or IOException)
        {
            Message = Loc.Get("ServerEndpoint_NaoFoiPossivelManterAmbas");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}

/// <summary>Item de apresentação sem ciphertext ou conteúdo do cofre.</summary>
public sealed class SyncConflictItem(SyncConflict conflict)
{
    public Guid OperationId { get; } = conflict.OperationId;
    public VaultRecordType Type { get; } = conflict.RecordType;
    public SyncOperationKind OperationKind { get; } = conflict.OperationKind;
    public bool CanKeepLocal { get; } = conflict.RecordType is VaultRecordType.Entry or VaultRecordType.Note or VaultRecordType.Document;
    public bool CanKeepBoth { get; } = conflict.RecordType is VaultRecordType.Entry or VaultRecordType.Note or VaultRecordType.Document
        && conflict.OperationKind is SyncOperationKind.Create or SyncOperationKind.Update;
    public string RecordType { get; } = conflict.RecordType switch
    {
        VaultRecordType.Entry => Loc.Get("EntryEditor_PalavraPasse"),
        VaultRecordType.Note => Loc.Get("ServerEndpoint_Nota"),
        VaultRecordType.Document => Loc.Get("ServerEndpoint_Documento"),
        _ => Loc.Get("ServerEndpoint_Registo")
    };
    public string Operation { get; } = conflict.OperationKind switch
    {
        SyncOperationKind.Create => Loc.Get("ServerEndpoint_Criar"),
        SyncOperationKind.Update => Loc.Get("ServerEndpoint_Editar"),
        SyncOperationKind.Delete => Loc.Get("DocumentsTransfer_Apagar"),
        _ => Loc.Get("ServerEndpoint_Alterar")
    };
}
