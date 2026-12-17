// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Security;
using PocketVault.Application.Accounts;
using PocketVault.Application.Vaults;
using PocketVault.Application.Backups;
using PocketVault.Sync;
namespace PocketVault.App;

/// <summary>Global navigation and session presentation. Feature state lives in child view models.</summary>
public sealed partial class ShellViewModel : ObservableViewModel, IAsyncDisposable
{
    private readonly IVaultService _vaults;
    private readonly IVaultSessionManager _sessions;
    private readonly IApplicationOperationCoordinator _operations;
    private readonly SessionVaultService _entries;
    private readonly IClipboardService _clipboard;
    private readonly IMfaVaultService? _mfaVaults;
    private readonly IVaultTotpService? _totp;
    private string _secondFactorCode = "";
    private string? _secondFactorError;
    private readonly IUiDialogService _dialogs;
    private readonly AutoLockController _autoLock;
    private readonly INavigationService _navigation;
    private readonly IDisposable? _updateResources;
    private readonly DesktopAccountService? _accountService;
    private readonly IPostCommitBackupScheduler? _automaticBackups;
    private readonly SemaphoreSlim _transition = new(1, 1);
    private long _generation;
    private string _status = "Cofre bloqueado";
    private bool _isVaultRecoveryMode;
    internal IVaultSession? Session { get; private set; }

    public ShellViewModel(ShellDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        var (vaults, isVaultMissing, sessions, operations, entries, notes, importer, backups, clipboard, autoLock, settingsStore, initialSettings, mfaVaults, totp,
            navigation, drafts, dialogs, launcher, csvPicker, documentPicker, windowsIntegration, restoreHealth, restore, documents, version, serverEndpoints, createSyncRuntime, registerSync, readSyncConflicts, keepRemoteSyncConflict, keepLocalEntrySyncConflict, keepLocalNoteSyncConflict, keepLocalDocumentSyncConflict, keepBothEntrySyncConflict, keepBothNoteSyncConflict, keepBothDocumentSyncConflict, noteExports, recoveryKit,
            updateFeed, updatePackageDownloader, updateInstallerHandoff, resolveUpdateEntryDraft, updateResources, fullBackup, onboarding,
            accountService, externalBackupDestinationStore, backupDestinationPicker, automaticBackupScheduler, connectionRenewal, sharing, kitRequirement, kitFileSaver, kitPrinter, deleteUndoWindow, passwordExport, exportPicker, screenShare, pwnedChecker) = dependencies;
        ScreenShare = screenShare ?? new ScreenShareViewModel();
        ScreenShare.ApplyStored();
        ConnectionRenewal = connectionRenewal;
        _automaticBackups = automaticBackupScheduler;
        IsCreatingVault = isVaultMissing();
        Onboarding = onboarding;
        ShowOnboardingCommand = new RelayCommand(_ => RequestOnboarding());
        Version = version;
        Feedback = new FeedbackLinkViewModel(serverEndpoints, launcher, SetStatus);
        SupportContact = new FeedbackLinkViewModel(serverEndpoints, launcher, SetStatus, FeedbackLinkViewModel.SupportPath,
            "Configura um endereço HTTPS válido do servidor nas definições para abrires a página de suporte.");
        Support = new SupportLinkViewModel(launcher, SupportLinkViewModel.ResolveVisibility(Environment.GetEnvironmentVariable, PocketVault.Infrastructure.Windows.PackagedApp.IsPackaged));
        _vaults = vaults; _sessions = sessions; _operations = operations; _entries = entries; _clipboard = clipboard; _mfaVaults = mfaVaults; _totp = totp; _dialogs = dialogs; _autoLock = autoLock; _navigation = navigation;
        // O controller guarda as definições vivas atrás de um lock; passa-se uma função e não um valor para que uma
        // mudança em Segurança chegue à cópia seguinte.
        Func<TimeSpan> clipboardLifetime = () => _autoLock.Settings.ClipboardLifetime;
        Workspace = new EntriesWorkspaceViewModel(this, entries, clipboard, drafts, dialogs, navigation, launcher, clipboardLifetime, documents, documentPicker);
        Workspace.DeleteUndoWindow = deleteUndoWindow;
        Workspace.PwnedChecker = pwnedChecker;
        Favorites = new FavoritesViewModel(this, entries, clipboard, Workspace, launcher, clipboardLifetime);
        Favorites.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FavoritesViewModel.HasCategoryFilter)) return;
            Changed(nameof(EntriesSelected)); Changed(nameof(FavoritesOnlySelected)); Changed(nameof(CategoriesSelected));
        };
        Generator = new GeneratorViewModel(clipboard, () => IsUnlocked, Workspace.UseGeneratedPasswordAsync, SetStatus, clipboardLifetime);
        Notes = new NotesViewModel(this, notes, dialogs, clipboard, clipboardLifetime, noteExports, documentPicker);
        BackupPage = new BackupsViewModel(backups, () => IsUnlocked, LockAsync, dialogs, SetStatus, restore,
            full: fullBackup, destinationStore: externalBackupDestinationStore, destinationPicker: backupDestinationPicker,
            automaticBackup: automaticBackupScheduler, session: () => Session, passwordExport: passwordExport, exportPicker: exportPicker);
        Security = new SecurityViewModel(autoLock, settingsStore, initialSettings, SetStatus, totp, () => Session, dialogs);
        // O tutorial inicial guarda os tempos pelo mesmo caminho das Definições e abre as páginas que já existem.
        Onboarding?.Attach(new ShellOnboardingHost(Security, page => _ = NavigateAsync(page), () => _ = OpenExtensionHelpAsync(launcher, serverEndpoints)));
        RecoveryKit = new RecoveryKitViewModel(recoveryKit, () => Session, SetStatus, kitRequirement, kitFileSaver, null, kitPrinter);
        RecoveryKit.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RecoveryKitViewModel.IsSetupRequired)) Changed(nameof(ShowRecoveryKitSetup)); };
        ImportPage = new ImportViewModel(importer, backups, () => Session, () => IsUnlocked, LockAsync, csvPicker, dialogs, SetStatus, RefreshEntriesAsync);
        Windows = new WindowsIntegrationViewModel(windowsIntegration, SetStatus, dialogs);
        ServerEndpoint = new ServerEndpointViewModel(serverEndpoints, SetStatus,
            (displayName, code, token) => RegisterSyncAsync(registerSync, displayName, code, token), dialogs,
            token => ReadSyncConflictsAsync(readSyncConflicts, token),
            (operationId, token) => KeepRemoteSyncConflictAsync(keepRemoteSyncConflict, operationId, token),
            (operationId, token) => KeepLocalEntrySyncConflictAsync(keepLocalEntrySyncConflict, operationId, token),
            (operationId, token) => KeepLocalNoteSyncConflictAsync(keepLocalNoteSyncConflict, operationId, token),
            (operationId, token) => KeepLocalDocumentSyncConflictAsync(keepLocalDocumentSyncConflict, operationId, token),
            (operationId, token) => KeepBothEntrySyncConflictAsync(keepBothEntrySyncConflict, operationId, token),
            (operationId, token) => KeepBothNoteSyncConflictAsync(keepBothNoteSyncConflict, operationId, token),
            (operationId, token) => KeepBothDocumentSyncConflictAsync(keepBothDocumentSyncConflict, operationId, token));
        SynchronizeCommand = new AsyncRelayCommand((_, cancellationToken) => SynchronizeAsync(createSyncRuntime, cancellationToken));
        RestoreHealth = new RestoreHealthViewModel(restoreHealth, dialogs, SetStatus);
        Documents = new DocumentsViewModel(documents, documentPicker, dialogs, SetStatus, () => IsUnlocked);
        Updates = new UpdateViewModel(updateFeed, updatePackageDownloader, updateInstallerHandoff, Version.Number,
            () => Notes.HasUnsavedChanges || Documents.IsEditingMetadata,
            resolveUpdateEntryDraft ?? (() => Task.FromResult(false)));
        _updateResources = updateResources;
        _accountService = accountService;
        AccountProfile = new AccountProfilePhotoViewModel(accountService, documentPicker);
        if (sharing is not null && accountService is not null)
            Sharing = new SharingViewModel(sharing, accountService, Workspace.CurrentSharedCredential, dialogs, () => IsUnlocked);
        Notes.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(NotesViewModel.HasUnsavedChanges)) Updates.RefreshInstallAvailability();
        };
        Documents.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DocumentsViewModel.IsEditingMetadata)) Updates.RefreshInstallAvailability();
        };
        NavigateCommand = new AsyncRelayCommand(page => NavigateAsync(page as string ?? "Entradas"));
        FirstSteps = new FirstStepsViewModel(() => IsUnlocked, () => RecoveryKit.HasKit, () => Workspace.TotalEntryCount, () => RecoveryKit.IsSetupRequired,
            new AsyncRelayCommand(_ => NavigateAsync("Segurança")),
            new AsyncRelayCommand(async _ => { await NavigateAsync("Entradas"); await Workspace.NewEntryAsync(); }),
            new AsyncRelayCommand(_ => NavigateAsync("Importar")));
        Palette = new CommandPaletteViewModel(() => IsUnlocked && !ShowRecoveryKitSetup,
            () =>
            [
                new("Nova palavra-passe", "Ctrl + N", false, async () => { await NavigateAsync("Entradas"); await Workspace.NewEntryAsync(); }),
                new("Gerar palavra-passe", "Ctrl + G", false, () => NavigateAsync("Gerador")),
                new("Palavras-passe", "", false, () => NavigateAsync("Entradas")),
                new("Pastas", "", false, () => NavigateAsync("Categorias")),
                new("Notas", "", false, () => NavigateAsync("Notas")),
                new("Documentos", "", false, () => NavigateAsync("Documentos")),
                new("Importar palavras-passe", "", false, () => NavigateAsync("Importar")),
                new("Cópias de segurança", "", false, () => NavigateAsync("Backups")),
                new("Segurança e definições", "", false, () => NavigateAsync("Segurança")),
                new("Atalhos de teclado", "", false, () => NavigateAsync("Atalhos")),
                new("Bloquear o cofre", "Ctrl + L", false, LockAsync),
            ],
            () => Favorites.Items.Select(i => (i.Id, i.Name, i.Username)).ToArray(),
            async id =>
            {
                await NavigateAsync("Entradas");
                var card = Favorites.Items.FirstOrDefault(i => i.Id == id);
                if (card is not null) await Favorites.EditCommand.ExecuteAsync(card);
            });
        PropertyChanged += (s, e) => { if (e.PropertyName is nameof(IsUnlocked) && !IsUnlocked) Palette.Close(); };
        Workspace.PropertyChanged += (s, e) => { if (e.PropertyName is nameof(Workspace.TotalEntryCount) or null) FirstSteps.Refresh(); };
        RecoveryKit.PropertyChanged += (s, e) => { if (e.PropertyName is nameof(RecoveryKit.HasKit) or nameof(RecoveryKit.IsSetupRequired) or null) FirstSteps.Refresh(); };
        PropertyChanged += (s, e) => { if (e.PropertyName is nameof(IsUnlocked) or null) FirstSteps.Refresh(); };
        LockCommand = new AsyncRelayCommand(_ => LockAsync());
        SubmitSecondFactorCommand = new AsyncRelayCommand(_ => SubmitSecondFactorAsync(), _ => IsAwaitingSecondFactor && SecondFactorCode.Length == SecondFactorDigits);
        CancelSecondFactorCommand = new AsyncRelayCommand(_ => CancelSecondFactorAsync(), _ => IsAwaitingSecondFactor);
    }
    public EntriesWorkspaceViewModel Workspace { get; }
    public FirstStepsViewModel FirstSteps { get; private set; } = null!;
    public CommandPaletteViewModel Palette { get; private set; } = null!;
    public AccountProfilePhotoViewModel AccountProfile { get; }
    /// <summary>Partilha segura entre contas (nulo onde não está composta).</summary>
    public SharingViewModel? Sharing { get; }

    /// <summary>Assistente inicial (nulo onde não está composto). Estado concluído/saltado local ao dispositivo.</summary>
    public OnboardingViewModel? Onboarding { get; }
    public ICommand ShowOnboardingCommand { get; }
    /// <summary>A janela principal mostra o assistente; o shell só decide quando.</summary>
    public event EventHandler? OnboardingRequested;
    /// <summary>Abre o guia público (instalação da extensão) no servidor configurado, tal como a página Conta abre a conta.</summary>
    private async Task OpenExtensionHelpAsync(IExternalUriLauncher launcher, IDesktopServerEndpointStore endpoints)
    {
        try
        {
            var endpoint = await endpoints.LoadAsync(CancellationToken.None);
            if (endpoint?.Address.Scheme != Uri.UriSchemeHttps) { Status = "Entra primeiro na tua conta para abrir o guia."; return; }
            launcher.Open(new Uri(endpoint.Address.GetLeftPart(UriPartial.Authority) + "/extension/", UriKind.Absolute));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UriFormatException)
        {
            Status = "Não foi possível abrir o guia.";
        }
    }

    private void RequestOnboarding()
    {
        if (Onboarding is null || !IsUnlocked) return;
        Onboarding.Start();
        OnboardingRequested?.Invoke(this, EventArgs.Empty);
    }

    private string? _unlockError, _confirmationError;

    public FavoritesViewModel Favorites { get; }
    public GeneratorViewModel Generator { get; }
    public BackupsViewModel BackupPage { get; }
    public RestoreHealthViewModel RestoreHealth { get; }
    public DocumentsViewModel Documents { get; }
    public NotesViewModel Notes { get; }
    public UpdateViewModel Updates { get; }
    public ImportViewModel ImportPage { get; }
    public SecurityViewModel Security { get; }
    public RecoveryKitViewModel RecoveryKit { get; }
    public WindowsIntegrationViewModel Windows { get; }
    public ServerEndpointViewModel ServerEndpoint { get; }
    public ScreenShareViewModel ScreenShare { get; }

    /// <summary>Aviso de renovação da ligação à conta (ADR-0062, adenda de 2026-11-18); nunca bloqueia o uso do cofre.</summary>
    public ConnectionRenewalViewModel? ConnectionRenewal { get; }
    public AsyncRelayCommand SynchronizeCommand { get; }

    private async Task SynchronizeAsync(Func<IVaultSession, CancellationToken, Task<DesktopSyncRuntime>> createRuntime,
        CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) { SetStatus("Desbloqueia o cofre antes de sincronizar."); return; }
        try
        {
            using var runtime = await createRuntime(session, cancellationToken);
            SyncCycleResult? result = null;
            try { result = await runtime.Cycle.SynchronizeOnceAsync(session, runtime.VaultId, cancellationToken); }
            catch (SyncResynchronizationRequiredException) { await runtime.Recovery.RecoverAsync(session, runtime.VaultId, cancellationToken); }
            cancellationToken.ThrowIfCancellationRequested();
            if (result is { Push.Conflicts: > 0 })
                SetStatus("Sincronização concluída com conflitos. Resolve-os antes de alterar esses registos.");
            else SetStatus("✓ Sincronização concluída");
            await ServerEndpoint.LoadConflictsAsync(cancellationToken,
                () => ReferenceEquals(Session, session) && IsUnlocked);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { if (IsUnlocked) SetStatus("Sincronização cancelada."); }
        catch (Exception ex) when (ex is InvalidOperationException or SyncTransportException or SyncSnapshotExpiredException
            or SyncLocalConflictException or SyncRecoveryDataException)
        { SetStatus("Não foi possível sincronizar. Confirma o servidor e resolve conflitos pendentes."); }
    }

    private async Task RegisterSyncAsync(Func<IVaultSession, string, string, CancellationToken, Task> register,
        string displayName, string code, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        try { await register(session, displayName, code, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is SyncAccountLinkRequiredException or SyncAccountLinkRejectedException)
        {
            // A ligação à conta não serve: mostra já o aviso de renovação (leitura local, sem rede) em vez de esperar pela próxima revalidação.
            if (ConnectionRenewal is not null) await ConnectionRenewal.RefreshAsync().ConfigureAwait(true);
            throw;
        }
    }

    private Task<IReadOnlyList<SyncConflict>> ReadSyncConflictsAsync(
        Func<IVaultSession, CancellationToken, Task<IReadOnlyList<SyncConflict>>> read, CancellationToken cancellationToken)
    {
        var session = Session;
        return session is null ? Task.FromResult<IReadOnlyList<SyncConflict>>([]) : read(session, cancellationToken);
    }

    private Task KeepRemoteSyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepRemote,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepRemote(session, operationId, cancellationToken));
    }

    private Task KeepLocalEntrySyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepLocal,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepLocal(session, operationId, cancellationToken));
    }

    private Task KeepLocalNoteSyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepLocal,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepLocal(session, operationId, cancellationToken));
    }

    private Task KeepLocalDocumentSyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepLocal,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepLocal(session, operationId, cancellationToken));
    }

    private Task KeepBothEntrySyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepBoth,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepBoth(session, operationId, cancellationToken));
    }

    private Task KeepBothNoteSyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepBoth,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepBoth(session, operationId, cancellationToken));
    }

    private Task KeepBothDocumentSyncConflictAsync(Func<IVaultSession, Guid, CancellationToken, Task> keepBoth,
        Guid operationId, CancellationToken cancellationToken)
    {
        var session = Session;
        if (session is null) throw new VaultLockedException();
        return ScheduleAfterSyncMutationAsync(keepBoth(session, operationId, cancellationToken));
    }
    private async Task ScheduleAfterSyncMutationAsync(Task mutation)
    {
        await mutation.ConfigureAwait(false);
        if (_automaticBackups is not null) await _automaticBackups.ScheduleAsync().ConfigureAwait(false);
    }
    public ICommand NavigateCommand { get; }
    public ICommand LockCommand { get; }
    public event EventHandler? Locked;
    public bool IsUnlocked => Session?.IsUnlocked == true;
    public bool IsLocked => !IsUnlocked;
    public bool IsCreatingVault { get; private set; }
    private bool _vaultCreatedThisRun;
    /// <summary>O passo obrigatório do kit cobre o cofre aberto até estar concluído; só bloquear a sessão sai dele.</summary>
    public bool ShowRecoveryKitSetup => IsUnlocked && RecoveryKit.IsSetupRequired;
    public bool IsVaultRecoveryMode { get => _isVaultRecoveryMode; private set { if (Set(ref _isVaultRecoveryMode, value)) Changed(nameof(ShowUnlockForm)); } }
    public bool ShowUnlockForm => !IsVaultRecoveryMode && !IsAwaitingSecondFactor;
    public void StartVaultRecovery() { IsVaultRecoveryMode = true; RecoveryKit.ClearSensitiveState(); }
    public void CancelVaultRecovery() { RecoveryKit.ClearSensitiveState(); IsVaultRecoveryMode = false; }
    public string Status { get => _status; private set => Set(ref _status, value); }
    /// <summary>A mensagem de estado de uma ação: vai para a região viva e, com o cofre aberto, também para um aviso breve.</summary>
    internal void SetStatus(string value)
    {
        Status = value;
        if (IsUnlocked) Toasts.ShowStatus(value);
    }

    public ToastPresenter Toasts { get; } = new();

    /// <summary>Revela o cofre; partilhado pelo desbloqueio direto e pelo segundo fator, para não divergirem.</summary>
    private async Task<UnlockOutcome> CompleteUnlockAsync(IVaultSession session, long generation)
    {
        LockNotice = null; UnlockError = null; ConfirmationError = null;
        Session = session; RecoveryKit.NotifySessionChanged(); _navigation.Navigate("Acesso rápido"); Favorites.Scope = "Todas"; _autoLock.NotifyActivity();
        await Security.ReloadFromVaultAsync();
        await RecoveryKit.RefreshAsync();
        RecoveryKit.EvaluateSetupRequirement(_vaultCreatedThisRun);
        Changed(nameof(ShowRecoveryKitSetup));
        var serverConfigurationLoaded = true;
        try { await ServerEndpoint.LoadAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // O endpoint é uma preferência local e opcional. A sua leitura não pode transformar
            // um segundo fator já confirmado numa recusa de password nem impedir o uso local.
            serverConfigurationLoaded = false;
        }
        await ServerEndpoint.LoadConflictsAsync(isCurrent: () => generation == _generation && ReferenceEquals(Session, session) && IsUnlocked);
        await Workspace.ReloadEntriesAsync();
        // A secção sobrevive ao bloqueio; sem recarregar, a página restaurada mostraria estados vazios.
        await LoadCurrentSectionAsync();
        // Mantém a camada bloqueada até a página ativa acabar a primeira leitura; assim o
        // estado vazio não aparece antes de chegarem as entradas ou cópias de segurança.
        NotifyState();
        // Recalculada aqui, e não limpa: um cofre que veio de um restauro incompleto continua
        // incompleto no arranque seguinte, e o aviso só sai quando a incoerência sair.
        await RestoreHealth.RefreshAsync();
        if (ConnectionRenewal is not null) await ConnectionRenewal.RefreshAsync();
        Documents.SweepTemporaryOpenings();
        // E o espaço dos `.pvdoc` que já ninguém referencia. Em segundo plano e sem ser
        // esperado: nada nesta linha pode atrasar ou impedir o desbloqueio.
        Documents.StartOrphanSweep();
        _ = RetryPendingExternalBackupSafelyAsync();
        if (generation == _generation && IsUnlocked)
            Status = serverConfigurationLoaded
                ? "Cofre desbloqueado"
                : "Cofre desbloqueado. Não foi possível carregar a configuração do servidor.";
        // Uma única vez por dispositivo, depois do primeiro desbloqueio; «Saltar» e «Concluir» gravam o estado.
        if (Onboarding is not null) await Onboarding.RefreshModeAsync();
        if (generation == _generation && IsUnlocked && Onboarding is { ShouldShowAutomatically: true }) RequestOnboarding();
        return UnlockOutcome.Unlocked;
    }

    public async Task<UnlockOutcome> UnlockOrCreateAsync(string password, string confirmation)
    {
        var generation = _generation;
        await _transition.WaitAsync();
        byte[]? bytes = null;
        try
        {
            if (IsUnlocked) return UnlockOutcome.Ignored;
            if (generation != _generation) return ReportInterruptedUnlock();
            UnlockError = null; ConfirmationError = null;
            if (string.IsNullOrEmpty(password)) { Status = "Introduz a palavra-passe principal."; UnlockError = "Introduz a palavra-passe principal."; return UnlockOutcome.MissingPassword; }
            if (IsCreatingVault && password != confirmation) { Status = "A confirmação não coincide."; ConfirmationError = "As palavras-passe não coincidem."; return UnlockOutcome.ConfirmationMismatch; }
            bytes = Encoding.UTF8.GetBytes(password);
            if (IsCreatingVault)
            {
                string? recoveryKey = null;
                if (_mfaVaults is not null)
                    recoveryKey = await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultCreate, token => _mfaVaults.CreateWithRecoveryAsync(bytes, token));
                else
                    await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultCreate, token => _vaults.CreateAsync(bytes, token));
                // Dizer o que ela faz e o que não faz. "Recovery Key", num gestor de
                // passwords, lê-se como "isto salva-me se eu esquecer a palavra-passe" — e não
                // salva: a chave do envelope deriva da master key e desta chave juntas.
                if (recoveryKey is not null)
                {
                    await _dialogs.InformAsync(
                        "Chave de recuperação do segundo fator (não é o kit do cofre). Guarda-a num local seguro; só é mostrada uma vez.\n\n" +
                        $"{recoveryKey}\n\n" +
                        "Esta chave permite recuperar o acesso se perderes o segundo fator. " +
                        "Continua a ser necessária a palavra-passe principal e não recupera uma palavra-passe esquecida. " +
                        "A seguir vais criar o kit de recuperação do cofre, que é o que permite definir uma nova palavra-passe.",
                        "Chave de recuperação do segundo fator");
                }
                _vaultCreatedThisRun = true;
                IsCreatingVault = false; Changed(nameof(IsCreatingVault)); Changed(nameof(UnlockTitle)); Changed(nameof(UnlockBusyText)); Changed(nameof(UnlockHeading)); Changed(nameof(UnlockSubtitle));
            }
            if (generation != _generation) return ReportInterruptedUnlock();
            var session = await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultUnlock, token => _sessions.UnlockAsync(bytes, token));
            if (generation != _generation) { await ResetRejectedUnlockAsync(); return ReportInterruptedUnlock(); }

            // A porta do segundo fator. A sessão existe, mas não é revelada: nada de cofre
            // até o código passar. Se o utilizador desistir, é bloqueada.
            if (_totp is not null && await _totp.IsVerificationRequiredAsync(session))
            {
                if (generation != _generation) { await ResetRejectedUnlockAsync(); return ReportInterruptedUnlock(); }
                _pendingSession = session;
                SecondFactorCode = "";
                SecondFactorError = null;
                IsAwaitingSecondFactor = true;
                Status = "Introduz o código de seis dígitos do teu telemóvel.";
                return UnlockOutcome.AwaitingSecondFactor;
            }
            if (generation != _generation) { await ResetRejectedUnlockAsync(); return ReportInterruptedUnlock(); }
            return await CompleteUnlockAsync(session, generation);
        }
        catch (ApplicationShuttingDownException) { return UnlockOutcome.Ignored; }
        catch (OperationCanceledException) when (_operations.IsShuttingDown) { return UnlockOutcome.Ignored; }
        catch (VaultLockedException)
        {
            await ResetRejectedUnlockAsync();
            const string message = "O desbloqueio foi interrompido porque o cofre foi bloqueado. Tenta novamente.";
            Status = message; UnlockError = message;
            return UnlockOutcome.Rejected;
        }
        catch (OperationCanceledException)
        {
            await ResetRejectedUnlockAsync();
            const string message = "O desbloqueio foi interrompido. Tenta novamente.";
            Status = message; UnlockError = message;
            return UnlockOutcome.Rejected;
        }
        // Antes da recusa genérica, e com mensagem própria. «Não foi possível desbloquear o cofre»
        // manda a pessoa procurar um problema que não existe: a password está certa, o cofre está
        // bem, e o que falta é uma versão mais recente desta aplicação.
        catch (VaultSchemaTooNewException tooNew)
        {
            Security.Clear(); Session = null; Workspace.Clear(); Favorites.Clear(); Generator.Clear(); BackupPage.Clear(); ImportPage.Clear(); Notes.Clear(); RestoreHealth.Clear(); ServerEndpoint.ClearConflicts(); Documents.SweepTemporaryOpenings(); Documents.Clear(); NotifyState();
            await _sessions.LockAsync();
            Status = "Atualiza o PocketVault: este cofre foi criado por uma versão mais recente.";
            LockNotice = new LockNotice(NoticeKind.Warning, "Este cofre precisa de uma versão mais recente", "Atualiza o PocketVault com o Creator e volta a tentar.");
            await _dialogs.InformAsync(tooNew.Message, "É preciso atualizar o PocketVault");
            return UnlockOutcome.Rejected;
        }
        catch (Exception ex) when (ex is VaultAuthenticationException or VaultFormatException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await ResetRejectedUnlockAsync();
            Status = "Não foi possível desbloquear o cofre.";
            UnlockError = "Não foi possível desbloquear. Confirma a palavra-passe e tenta outra vez.";
            return UnlockOutcome.Rejected;
        }
        catch (Exception)
        {
            await ResetRejectedUnlockAsync();
            const string message = "Ocorreu um erro inesperado ao desbloquear. O cofre continua bloqueado; tenta novamente.";
            Status = message; UnlockError = message;
            return UnlockOutcome.Rejected;
        }
        finally { if (bytes is not null) CryptographicOperations.ZeroMemory(bytes); _transition.Release(); }
    }

    private UnlockOutcome ReportInterruptedUnlock()
    {
        const string message = "O desbloqueio foi interrompido porque o estado do cofre mudou. Tenta novamente.";
        Status = message; UnlockError = message;
        return UnlockOutcome.Ignored;
    }

    /// <summary>Revoga primeiro qualquer sessão parcial e limpa o estado visível após uma falha de abertura.</summary>
    private async Task ResetRejectedUnlockAsync()
    {
        _sessions.RevokeCurrent();
        Interlocked.Exchange(ref _pendingSession, null)?.Revoke();
        Security.Clear();
        Session = null;
        Workspace.Clear(); Favorites.Clear(); Generator.Clear(); BackupPage.Clear(); ImportPage.Clear();
        Notes.Clear(); RestoreHealth.Clear(); ServerEndpoint.ClearConflicts();
        try
        {
            Documents.SweepTemporaryOpenings();
            Documents.Clear();
        }
        catch (Exception)
        {
            // A limpeza temporária não pode ocultar o erro de desbloqueio; a sessão já foi revogada.
        }
        NotifyState();
        try { await _sessions.LockAsync(); }
        catch (Exception)
        {
            // RevokeCurrent já retirou a chave da sessão; a falha de teardown não deve silenciar o feedback.
        }
    }

    public async Task LockAsync()
    {
        // A chave sai primeiro, em modo síncrono, antes de se anunciar o bloqueio: `Locked` inicia uma animação
        // e sem isto a VEK ficaria em memória durante ela. `RevokeCurrent` não tem gate, await nem I/O; o
        // `_sessions.LockAsync()` que se segue só trata de quiescência e libertação.
        _sessions.RevokeCurrent();
        Sharing?.Lock();
        SynchronizeCommand.Cancel();
        Interlocked.Increment(ref _generation);
        var pendingSession = Interlocked.Exchange(ref _pendingSession, null);
        var interruptedSecondFactor = pendingSession is not null;
        pendingSession?.Revoke();
        IsAwaitingSecondFactor = false;
        SecondFactorCode = "";
        SecondFactorError = null;
        var previousSession = Session;
        Security.Clear(); Session = null; RecoveryKit.ClearSensitiveState(); RecoveryKit.NotifySessionChanged(); _entries.ClearSessionProjection(previousSession); Workspace.Clear(); Favorites.Clear(); Generator.Clear(); BackupPage.Clear(); ImportPage.Clear(); Notes.Clear(); RestoreHealth.Clear(); ServerEndpoint.ClearConflicts(); Documents.SweepTemporaryOpenings(); Documents.Clear(); Toasts.Clear();
        Status = "Cofre bloqueado"; NotifyState(); Locked?.Invoke(this, EventArgs.Empty);
        await _transition.WaitAsync();
        try
        {
            await _sessions.LockAsync();
            // VerifyAsync pode ter validado o código e renovado a confiança dentro da operação
            // antes de a sessão observar o cancelamento. Só um fluxo MFA interrompido revoga
            // essa renovação; locks normais depois de MFA concluído continuam a preservá-la.
            if (interruptedSecondFactor) _totp?.RevokeVerification();
            try { await _clipboard.ClearIfOwnedAsync(); }
            catch { Status = "Cofre bloqueado. Não foi possível confirmar a limpeza do clipboard."; }
        }
        finally { _transition.Release(); }
    }

    public async Task EvaluateAutoLockAsync()
    {
        var hadSession = Session is not null;
        await _autoLock.EvaluateAsync();
        if (hadSession && _sessions.Current is null) await LockAsync();
    }
    public async Task OnActivityAsync() { await EvaluateAutoLockAsync(); if (IsUnlocked) _autoLock.NotifyActivity(); }
    public async Task OnMinimizedAsync() { await _autoLock.NotifyMinimizedAsync(); if (Session is not null && _sessions.Current is null) await LockAsync(); }
    public async Task NavigateAsync(string page)
    {
        if (!IsUnlocked || Workspace.IsBusy || page is not ("Acesso rápido" or "Entradas" or "Favoritos" or "Categorias" or "Gerador" or "Backups" or "Importar" or "Segurança" or "Atalhos" or "Sobre" or "Notas" or "Documentos" or "Conta")) return;
        if (page != Section && page != "Gerador" && !(Section == "Gerador" && page is "Entradas" or "Favoritos") && !await Workspace.ResolveDraftAsync()) return;
        if (!IsUnlocked) return;
        // Uma password revelada não viaja para outra página nem espera lá pelo regresso.
        Favorites.HidePassword();
        if (page is "Favoritos" or "Entradas" or "Acesso rápido") Favorites.Category = "Todos";
        if (page == "Favoritos") Favorites.Scope = "Favoritos";
        else if (page is "Entradas" or "Acesso rápido") Favorites.Scope = "Todas";
        _navigation.Navigate(page);
        Status = page switch
        {
            "Entradas" => "As tuas palavras-passe.",
            "Favoritos" => "As tuas palavras-passe favoritas.",
            "Categorias" => "As tuas pastas.",
            "Gerador" => "A palavra-passe é criada apenas neste dispositivo.",
            "Backups" => "As tuas cópias de segurança.",
            "Importar" => "Traz as tuas palavras-passe de outro gestor.",
            "Segurança" => "As definições que protegem o teu cofre.",
            "Atalhos" => "As teclas que poupam cliques.",
            "Sobre" => "A versão e o que protege o cofre.",
            "Notas" => "As tuas notas cifradas.",
            "Documentos" => "Os teus ficheiros, dentro do cofre.",
            "Conta" => "Gerir a conta e a fotografia de perfil.",
            _ => Status
        };
        RefreshNavigation();
        await LoadCurrentSectionAsync();
    }
    private async Task LoadCurrentSectionAsync()
    {
        if (!IsUnlocked) return;
        if (Section == "Backups") await BackupPage.RefreshAsync();
        else if (ShowFavoritesPage) await Favorites.ReloadSafeAsync();
        else if (Section == "Categorias") await Workspace.ReloadEntriesSafeAsync();
        else if (Section == "Gerador") Generator.EnsurePassword();
        else if (Section == "Segurança") await Security.RefreshTotpAsync();
        else if (Section == "Notas") await Notes.ReloadAsync();
        else if (Section == "Documentos") await Documents.RefreshAsync();
    }
    internal void RefreshNavigation() => NotifyState();
    internal async Task RefreshEntriesAsync()
    {
        await Workspace.ReloadEntriesSafeAsync();
        if (ShowFavoritesPage) await Favorites.ReloadSafeAsync();
    }
    private void NotifyState()
    {
        foreach (var name in new[] { nameof(IsUnlocked), nameof(IsLocked), nameof(ShowRecoveryKitSetup), nameof(Section), nameof(SectionTitle), nameof(SectionSubtitle), nameof(ShowFavoritesPage), nameof(ShowShellHeader), nameof(ShowCategoriesPage), nameof(ShowGeneratorPage), nameof(ShowBackupPage), nameof(ShowImportPage), nameof(ShowSecurityPage), nameof(ShowShortcutsPage), nameof(ShowSettingsPage), nameof(ShowAboutPage), nameof(ShowNotesPage), nameof(ShowDocumentsPage), nameof(ShowAccountPage), nameof(FavoritesSelected), nameof(EntriesSelected), nameof(FavoritesOnlySelected), nameof(SettingsSelected), nameof(CategoriesSelected), nameof(GeneratorSelected), nameof(BackupsSelected), nameof(ImportSelected), nameof(SecuritySelected), nameof(ShortcutsSelected), nameof(NotesSelected), nameof(DocumentsSelected) }) Changed(name);
    }
    /// <summary>Muda a password principal. Devolve true só quando a mudança ficou feita; o porquê de uma recusa vai para <see cref="Status"/>.</summary>
    public async Task<bool> ChangeMasterPasswordAsync(string currentPassword, string newPassword, string confirmation)
    {
        var session = Session;
        if (session is null || !session.IsUnlocked) return false;
        if (string.IsNullOrEmpty(currentPassword)) { SetStatus("Introduz a palavra-passe principal atual."); return false; }
        if (string.IsNullOrEmpty(newPassword)) { SetStatus("Introduz a nova palavra-passe principal."); return false; }
        if (newPassword != confirmation) { SetStatus("A confirmação não coincide."); return false; }
        var currentBytes = Encoding.UTF8.GetBytes(currentPassword);
        var newBytes = Encoding.UTF8.GetBytes(newPassword);
        try { await _entries.ChangeMasterPasswordAsync(session, currentBytes, newBytes); if (ReferenceEquals(session, Session) && IsUnlocked) SetStatus("✓ Palavra-passe principal alterada"); return true; }
        catch (VaultAuthenticationException) { SetStatus("A palavra-passe principal atual está incorreta."); }
        catch (VaultLockedException) { await LockAsync(); }
        catch (Exception ex) when (ex is VaultFormatException or IOException or UnauthorizedAccessException) { SetStatus("Não foi possível alterar a palavra-passe principal."); }
        finally { CryptographicOperations.ZeroMemory(currentBytes); CryptographicOperations.ZeroMemory(newBytes); }
        return false;
    }
    public async ValueTask DisposeAsync()
    {
        Updates.Dispose();
        _updateResources?.Dispose();
        _accountService?.Dispose();
        if (_automaticBackups is IAsyncDisposable automaticBackups) await automaticBackups.DisposeAsync();
        _totp?.RevokeVerification();
        await LockAsync();
        RecoveryKit.Dispose();
        await _clipboard.DisposeAsync();
        await _sessions.DisposeAsync();
    }

    private async Task RetryPendingExternalBackupSafelyAsync()
    {
        if (_automaticBackups is null) return;
        try { await _automaticBackups.RetryPendingAsync().ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }
}
