// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Sync;
using System.Collections.ObjectModel;
using System.IO;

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
            Message = "Endereço do servidor guardado.";
            _status("✓ Endereço do servidor guardado");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = "Indica um endereço HTTPS válido do PocketVault Server.";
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
            Message = "A sincronização ficou ligada nesta instalação.";
            _status("✓ Sincronização ativada nesta instalação");
        }
        catch (SyncAccountLinkRequiredException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = "Esta instalação ainda não está ligada à tua conta, ou a ligação expirou. Usa «Renovar agora», no aviso no topo da janela, e depois tenta outra vez.";
        }
        catch (SyncAccountLinkRejectedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = "O servidor já não aceita a ligação desta instalação à tua conta. Usa «Renovar agora», no aviso no topo da janela, e depois tenta outra vez.";
        }
        catch (SyncRegistrationRejectedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = "O código não foi aceite ou este cofre não está na tua conta. Confirma o código do autenticador (muda de 30 em 30 segundos) e tenta outra vez.";
        }
        catch (SyncRegistrationDeviceLimitException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = "Esta conta já tem o máximo de instalações Desktop ligadas. Remove uma na página da conta (Web) e tenta novamente.";
        }
        catch (SyncRegistrationLockedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = "Demasiadas tentativas. Aguarda uns minutos e tenta outra vez.";
        }
        catch (SyncRegistrationOutcomeUnknownException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            // O código do autenticador é de uso único: se o pedido chegou ao servidor, já foi gasto e pode ter ficado uma instalação a meio.
            Message = "A ligação falhou a meio e não sabemos se o servidor chegou a registar esta instalação. O código do autenticador pode já ter sido usado: espera pelo código seguinte (muda de 30 em 30 segundos) e tenta outra vez. Se aparecer o limite de instalações, remove a instalação em falta na página da conta (Web).";
        }
        catch (SyncRegistrationNotSavedException) when (generation == Volatile.Read(ref _lifecycleGeneration))
        {
            Message = "O servidor registou esta instalação, mas não foi possível guardar a ligação neste computador. O código do autenticador já foi usado: espera pelo código seguinte (muda de 30 em 30 segundos) e tenta outra vez. Se aparecer o limite de instalações, remove a instalação em falta na página da conta (Web).";
        }
        catch (Exception exception) when (generation == Volatile.Read(ref _lifecycleGeneration)
            && (exception is SyncRegistrationProtocolException or SyncTransportException
                or InvalidOperationException or VaultLockedException or IOException or UnauthorizedAccessException))
        {
            Message = "Não foi possível ligar a sincronização. Confirma o endereço do servidor e a Internet e tenta outra vez.";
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
            "Vais descartar a alteração local deste conflito e manter a versão do servidor. Esta escolha não pode ser anulada.",
            "Usar versão do servidor", "Usar versão do servidor");
        if (!confirmed) return;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _keepRemote(item.OperationId, cancellationToken);
            Conflicts.Remove(item);
            Changed(nameof(HasConflicts));
            Message = "Mantiveste a versão do servidor para este conflito.";
            _status("Conflito resolvido com a versão do servidor");
        }
        catch (Exception exception) when (exception is VaultLockedException or InvalidOperationException or IOException)
        {
            Message = "Não foi possível resolver este conflito. Atualiza a lista e tenta novamente.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task KeepLocalAsync(SyncConflictItem? item, CancellationToken cancellationToken)
    {
        if (item is null || !item.CanKeepLocal) return;
        var action = item.OperationKind == SyncOperationKind.Delete
            ? $"Vais manter a eliminação local de {item.RecordType.ToLowerInvariant()}. Ela será publicada sobre a versão atual do servidor na próxima sincronização."
            : $"Vais manter a alteração local de {item.RecordType.ToLowerInvariant()}. Ela será recifrada sobre a versão atual do servidor e enviada na próxima sincronização.";
        var confirmed = await _dialogs.ConfirmAsync(
            action,
            "Manter versão local", "Manter versão local");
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
            Message = "Mantiveste a versão local; sincroniza novamente para a publicar.";
            _status("Conflito resolvido com a versão local");
        }
        catch (Exception exception) when (exception is VaultLockedException or VaultConcurrencyException
            or InvalidOperationException or IOException)
        {
            Message = "Não foi possível manter a versão local. Atualiza a lista e tenta novamente.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task KeepBothAsync(SyncConflictItem? item, CancellationToken cancellationToken)
    {
        if (item is null || !item.CanKeepBoth) return;
        var confirmed = await _dialogs.ConfirmAsync(
            $"Vais manter a versão do servidor e criar uma cópia local de {item.RecordType.ToLowerInvariant()} com nova identidade. As duas versões serão preservadas e a cópia será enviada na próxima sincronização.",
            "Manter ambas as versões", "Manter ambas");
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
            Message = "Mantiveste ambas as versões; sincroniza novamente para publicar a cópia local.";
            _status("Conflito resolvido mantendo ambas as versões");
        }
        catch (Exception exception) when (exception is VaultLockedException or VaultConcurrencyException
            or InvalidOperationException or IOException)
        {
            Message = "Não foi possível manter ambas as versões. Atualiza a lista e tenta novamente.";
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
        VaultRecordType.Entry => "Palavra-passe",
        VaultRecordType.Note => "Nota",
        VaultRecordType.Document => "Documento",
        _ => "Registo"
    };
    public string Operation { get; } = conflict.OperationKind switch
    {
        SyncOperationKind.Create => "criar",
        SyncOperationKind.Update => "editar",
        SyncOperationKind.Delete => "apagar",
        _ => "alterar"
    };
}
