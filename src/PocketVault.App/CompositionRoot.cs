// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.App.Presentation;
using PocketVault.Application.Accounts;
using PocketVault.Application.Backups;
using PocketVault.Application.Import;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Onboarding;
using PocketVault.Application.Recovery;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.Application.Updates;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Persistence;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Accounts;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Import;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Infrastructure.Security;
using PocketVault.Infrastructure.Windows;
using PocketVault.Infrastructure.Updates;
using PocketVault.Sync;
using PocketVault.App.Localization;

namespace PocketVault.App;

/// <summary>O único sítio onde os casos de uso do <c>Application</c> se ligam aos adaptadores da <c>Infrastructure</c>; composição manual e explícita, e o shell recebe portas.</summary>
internal static class CompositionRoot
{
    internal static bool IsVaultDatabaseMissing(string databasePath, Func<string, FileAttributes>? getAttributes = null)
    {
        try { _ = (getAttributes ?? File.GetAttributes)(databasePath); return false; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <param name="operations">O coordenador de operações, que o arranque também usa para fechar.</param>
    /// <param name="session">A sessão viva (o armazém de definições e as pontes precisam dela, mas ela vive no shell criado a seguir); antes do desbloqueio o arranque usa os valores por omissão.</param>
    /// <param name="openIconStream">O ícone da aplicação, para a integração com o Windows.</param>
    /// <summary>As preferências locais do editor de notas (zoom, tipografia): JSON em config, por AppDataVaultPaths.</summary>
    public static PocketVault.Application.Notes.INoteEditorPreferencesStore NoteEditorPreferences() =>
        new PocketVault.Infrastructure.Notes.JsonNoteEditorPreferencesFile(AppDataVaultPaths.ResolveUnderRoot("config", "note-editor.json"));

    /// <summary>O estado local do assistente inicial (concluído/saltado): JSON em config, por AppDataVaultPaths.</summary>
    public static PocketVault.Application.Onboarding.IOnboardingStateStore OnboardingState() =>
        new PocketVault.Infrastructure.Onboarding.JsonOnboardingStateFile(AppDataVaultPaths.ResolveUnderRoot("config", "onboarding.json"));
    /// <summary>A escolha «mostrar os logos dos sites» (só a definição, por dispositivo, desligada por omissão).</summary>
    /// <summary>Idioma da interface (ADR-0107): <c>config\language.json</c> sob a raiz de dados; nunca no Registry.</summary>
    public static PocketVault.Application.Localization.ILanguagePreferenceStore LanguagePreference() =>
        new PocketVault.Infrastructure.Localization.JsonLanguagePreferenceFile(AppDataVaultPaths.ResolveUnderRoot("config", "language.json"));

    /// <summary>A opção «Reduzir animações»: <c>config\motion.json</c> sob a raiz de dados; nunca no Registry.</summary>
    public static PocketVault.App.Presentation.IMotionPreferenceStore MotionPreference() =>
        new PocketVault.App.Presentation.JsonMotionPreferenceFile(AppDataVaultPaths.ResolveUnderRoot("config", "motion.json"));

    public static PocketVault.Application.Privacy.ISiteLogosPreferenceStore SiteLogosPreference() =>
        new PocketVault.Infrastructure.Privacy.JsonSiteLogosPreferenceFile(AppDataVaultPaths.ResolveUnderRoot("config", "site-logos.json"));

    /// <summary>
    /// Conta do Desktop e ativação (ADR-0062, adenda de 2026-11-17), partilhadas pelo ecrã de ativação e pelo shell para
    /// haver uma só loja de credenciais por processo. Não toca no cofre nem na sua base de dados.
    /// </summary>
    public static AccountComposition ComposeAccount()
    {
        var endpoints = new OfficialDesktopEndpointStore();
#if POCKETVAULT_PORTABLE
        // Canal Portable (ADR-0104): sem DPAPI nem token em disco; a ligação à conta só vive na memória desta execução.
        var account = new DesktopAccountService(endpoints, new MemoryDesktopAccountCredentialStore(), new DesktopAccountGateway(endpoints));
        return new AccountComposition(account, endpoints, new DesktopActivationService(account, new MemoryDesktopActivationStore()));
#else
        var account = new DesktopAccountService(endpoints, new WindowsDpapiDesktopAccountCredentialStore(OfficialDesktopEndpointStore.Origin), new DesktopAccountGateway(endpoints));
        return new AccountComposition(account, endpoints,
            new DesktopActivationService(account, new WindowsDpapiDesktopActivationStore(OfficialDesktopEndpointStore.Origin)));
#endif
    }

    public static ShellDependencies Compose(ApplicationOperationCoordinator operations, Func<IVaultSession?> session,
        Func<IntPtr> clipboardOwnerWindowHandle, Func<Stream> openIconStream, Func<Task> exitApplication,
        Func<Task<bool>> resolveUpdateEntryDraft, AccountComposition? accountComposition = null)
    {
        var repository = new SqliteVaultRepository();
        var keyDerivation = new Argon2idKeyDerivationService();
        var crypto = new AesGcmCryptoService();
        var vaultService = new VaultService(repository, keyDerivation, crypto);
        var recoveryKeys = new RecoveryKeyService();
        var security = new VaultSecurityService(repository, keyDerivation, crypto, new MfaKeyDerivationService(), recoveryKeys);
        var clock = new SystemClock();
        var updateKeys = CreateUpdateSigningKeyRing();
        var updateServices = DesktopUpdateServices.Create(updateKeys, new WindowsUpdateProcessHost(), exitApplication);
        var mfaVaults = new MfaVaultService(vaultService, repository, keyDerivation, security, recoveryKeys);
        var totp = new SessionTotpService(repository, security, clock);
        var backups = new CoordinatedBackupService(new SqliteBackupService(repository.DatabasePath), operations);
        var syncMigration = new SyncSchemaMigrationService(repository, backups);
        var sharedAccount = accountComposition ?? ComposeAccount();
        var serverEndpoints = sharedAccount.Endpoints;
        var desktopAccount = sharedAccount.Account;
        var syncConflicts = new SyncConflictService(repository);
        var entrySyncConflicts = new EntrySyncConflictResolutionService(repository, vaultService);
        var vaultNotes = new VaultNoteService(repository, crypto);
        var noteSyncConflicts = new NoteSyncConflictResolutionService(repository, vaultNotes);
        var sessions = new VaultSessionManager(vaultService, syncMigration);
        var backupDirectory = AppDataVaultPaths.ResolveUnderRoot("backups");
        var contentRoot = AppDataVaultPaths.ResolveUnderRoot("data", "documents");
        var documentStore = new DocumentContentStore(contentRoot, crypto);
        // O backup completo corre dentro da sessão e do coordenador; a sessão resolve-se no clique, porque o shell que a guarda nasce a seguir.
        var fullBackup = new Presentation.SessionFullBackupGateway(
            new PocketVault.Application.Backups.SessionFullBackupService(
                new FullBackupWriter(new FullBackupService(repository.DatabasePath, contentRoot, backupDirectory, crypto), backupDirectory),
                operations),
            session);
        var externalBackupDestinationStore = new JsonExternalBackupDestinationStore();
        var automaticBackup = new AutomaticBackupScheduler(new JsonAutomaticBackupStateStore(), externalBackupDestinationStore, fullBackup);
        var backupDestinationPicker = new WpfBackupDestinationPicker();
        var entries = new SessionVaultService(vaultService, operations, automaticBackup);
        var notes = new SessionNoteService(vaultNotes, operations, automaticBackup);
        var importer = new CsvVaultImporter(entries, new FileImportOpener());
        var settingsStore = new CoordinatedSecuritySettingsStore(
            new VaultSecuritySettingsStore(repository, security, session,
                new JsonLegacySecuritySettingsFile(AppDataVaultPaths.ResolveUnderRoot("config", "security.json"))), operations,
            automaticBackup);
        var settings = new AutoLockSettings();
        // O restauro por preparação e a marca que ele deixa. A pasta de preparação nasce ao lado
        // da base de dados, no mesmo volume, para que promover seja um rename.
        var restore = new VaultRestoreCoordinator(
            new VaultRestoreService(repository.DatabasePath, contentRoot, backupDirectory, keyDerivation, crypto,
                postCommitBackup: automaticBackup), backupDirectory);
        var recoveryKit = new RecoveryKitService(repository, new RecoveryKitCryptography(crypto), keyDerivation, crypto,
            new VaultPrivateMetadataStore(repository, crypto),
            new RecoveryKitMigrationService(repository, new SqliteBackupService(repository.DatabasePath, backupDirectory), restore, automaticBackup), clock);
        var exports = new FileDocumentExportWriter();
        var vaultDocuments = new VaultDocumentService(repository, documentStore, crypto, exports);
        var documentSyncConflicts = new DocumentSyncConflictResolutionService(repository, vaultDocuments);
        var syncRuntime = new DesktopSyncRuntimeFactory(repository, new VaultSyncCredentialStore(security), serverEndpoints,
            desktopAccount, documentStore, vaultDocuments, automaticBackup);

        // O caminho é local ao Windows e estável perante mudanças da letra da pen. A ACL só é
        // preparada quando a pasta é usada; se o volume temporário não suportar ACL, a abertura
        // externa falha em segurança sem impedir o uso do cofre.
        var legacyTemporaryOpen = AppDataVaultPaths.ResolveUnderRoot("data", ".open");
#if POCKETVAULT_PORTABLE
        // Canal Portable: o claro decifrado nunca vai para o %TEMP% do computador anfitrião; fica sob a raiz portátil (NTFS, ACL).
        var temporaryOpen = new TemporaryOpenStore(AppDataVaultPaths.ResolveUnderRoot("tmp", "open"), legacyTemporaryOpen);
#else
        var temporaryOpen = new TemporaryOpenStore(
            TemporaryOpenStore.ResolveDefaultRoot(AppContext.BaseDirectory), legacyTemporaryOpen);
#endif
        try { temporaryOpen.Sweep(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }

        var documents = new VaultDocumentGateway(
            new SessionDocumentService(vaultDocuments, new VaultDocumentActivation(repository, keyDerivation, crypto, backups, restore), operations, automaticBackup),
            temporaryOpen, new WindowsExternalFileLauncher(), session);

        var restoreHealth = new SessionRestoreHealthGateway(
            new SessionRestoreHealthService(
                new VaultRestoreHealthService(new VaultPrivateMetadataStore(repository, crypto), vaultDocuments, documentStore),
                operations),
            session);

        return new ShellDependencies(
            vaultService, () => IsVaultDatabaseMissing(repository.DatabasePath), sessions, operations, entries, notes, importer, backups,
            new ClipboardOwnershipService(new WindowsClipboardBackend(clipboardOwnerWindowHandle)),
            new AutoLockController(sessions, clock, settings), settingsStore, settings, mfaVaults, totp,
            new NavigationService(), new EntryDraftStore(), new WpfUiDialogService(),
            new WindowsExternalUriLauncher(), new WindowsCsvFilePicker(), new WindowsDocumentFilePicker(),
            // O ícone tem de ficar no computador, não na pen: é o que faz a entrada da pesquisa
            // manter nome e marca com a pen desligada.
#if POCKETVAULT_PORTABLE
            // Canal Portable (ADR-0104): nunca cria atalhos nem estado no computador anfitrião; nunca convida a integrar.
            new StorePackagedWindowsIntegration(),
#else
            PackagedApp.IsPackaged ? new StorePackagedWindowsIntegration() : new WindowsIntegration(openIconStream),
#endif
            restoreHealth, restore, documents, AppVersion.Current, serverEndpoints, syncRuntime.CreateAsync,
            syncRuntime.RegisterAsync, syncConflicts.ReadAsync, syncConflicts.KeepRemoteAsync,
            entrySyncConflicts.KeepLocalAsync, noteSyncConflicts.KeepLocalAsync, documentSyncConflicts.KeepLocalAsync,
            entrySyncConflicts.KeepBothAsync,
            noteSyncConflicts.KeepBothAsync, documentSyncConflicts.KeepBothAsync,
            new PocketVault.Application.Notes.NoteExportService(exports), recoveryKit,
            // Instalado pela Store: o Windows gere as atualizações; o atualizador interno não é composto.
            PackagedApp.IsPackaged ? null : updateServices.Feed, PackagedApp.IsPackaged ? null : updateServices.Downloader,
            PackagedApp.IsPackaged ? null : updateServices.InstallerHandoff, resolveUpdateEntryDraft, updateServices, fullBackup,
            new OnboardingViewModel(OnboardingState(), SiteLogosPreference()),

            desktopAccount, externalBackupDestinationStore, backupDestinationPicker,
            automaticBackup,
            sharedAccount is { } shared ? new ConnectionRenewalViewModel(shared.Activation) : null,
            ComposeSharing(serverEndpoints, desktopAccount, operations, session),
            new FileRecoveryKitRequirementStore(AppDataVaultPaths.ResolveUnderRoot("config", "recovery-kit-pending.flag")),
            new WpfRecoveryKitFileSaver(),
            new WpfRecoveryKitPrinter(),
            TimeSpan.FromSeconds(8),
            new PocketVault.Application.Export.PasswordExportService(entries, recoveryKit),
            new WindowsCsvExportPicker(),
            new Presentation.ScreenShareViewModel(),
            // Verificação de passwords expostas (ADR-0113): só envia 5 caracteres do hash, e só quando o utilizador a pede.
            new PocketVault.Application.Security.PwnedPasswordChecker(new PocketVault.Sync.PwnedRangeClient()));
    }

    /// <summary>Partilha direta entre contas (ADR-0100): transporte HTTPS com bearer próprio, confiança de contactos local e chave de embrulho derivada dentro da sessão do cofre.</summary>
    private static PocketVault.Application.Sharing.DesktopSharingService ComposeSharing(IDesktopServerEndpointStore endpoints,
        DesktopAccountService account, ApplicationOperationCoordinator operations, Func<IVaultSession?> session)
    {
        var keys = new PocketVault.Application.Vaults.SessionSharingKeyProvider(operations, session);
        return new PocketVault.Application.Sharing.DesktopSharingService(
            new PocketVault.Sync.DesktopSharingGateway(endpoints),
            new PocketVault.Infrastructure.Sharing.FileContactTrustStore(),
            account.GetCurrentCredentialAsync,
            keys.DeriveWrapKeyAsync);
    }

    internal static UpdateSigningKeyRing CreateUpdateSigningKeyRing() => UpdateSigningKeyConfiguration.CreateKeyRing();
}
