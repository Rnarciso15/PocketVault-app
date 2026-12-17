// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.Application.Accounts;
using PocketVault.Application.Backups;
using PocketVault.Application.Import;
using PocketVault.Application.Recovery;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.Application.Windows;
using PocketVault.Application.Updates;
using PocketVault.Core.Backups;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;

namespace PocketVault.App;

/// <summary>
/// Tudo o que o shell precisa para existir, já construído. É a raiz de composição que decide qual
/// adaptador entra em cada lugar; o shell só conhece as portas, e por isso não há valores por
/// omissão a esconder um <c>new</c> de um tipo concreto.
/// </summary>
public sealed record ShellDependencies(
    IVaultService Vaults,
    Func<bool> IsVaultMissing,
    IVaultSessionManager Sessions,
    IApplicationOperationCoordinator Operations,
    SessionVaultService Entries,
    SessionNoteService Notes,
    CsvVaultImporter Importer,
    IBackupService Backups,
    IClipboardService Clipboard,
    AutoLockController AutoLock,
    ISecuritySettingsStore SettingsStore,
    AutoLockSettings InitialSettings,
    IMfaVaultService? MfaVaults,
    IVaultTotpService? Totp,
    INavigationService Navigation,
    IEntryDraftStore Drafts,
    IUiDialogService Dialogs,
    IExternalUriLauncher UriLauncher,
    ICsvFilePicker CsvPicker,
    IDocumentFilePicker DocumentPicker,
    IWindowsIntegration WindowsIntegration,
    IRestoreHealthGateway RestoreHealth,
    IVaultRestoreCoordinator Restore,
    IDocumentGateway Documents,
    AppVersion Version,
    IDesktopServerEndpointStore ServerEndpoints,
    Func<IVaultSession, CancellationToken, Task<DesktopSyncRuntime>> CreateSyncRuntime,
    Func<IVaultSession, string, string, CancellationToken, Task> RegisterSync,
    Func<IVaultSession, CancellationToken, Task<IReadOnlyList<SyncConflict>>> ReadSyncConflicts,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepRemoteSyncConflict,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepLocalEntrySyncConflict,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepLocalNoteSyncConflict,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepLocalDocumentSyncConflict,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepBothEntrySyncConflict,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepBothNoteSyncConflict,
    Func<IVaultSession, Guid, CancellationToken, Task> KeepBothDocumentSyncConflict,
    PocketVault.Application.Notes.NoteExportService NoteExports,
    RecoveryKitService RecoveryKit,
    IUpdateFeed? UpdateFeed = null,
    IUpdatePackageDownloader? UpdatePackageDownloader = null,
    IUpdateInstallerHandoff? UpdateInstallerHandoff = null,
    Func<Task<bool>>? ResolveUpdateEntryDraft = null,
    IDisposable? UpdateResources = null,
    IFullBackupCreation? FullBackup = null,
    OnboardingViewModel? Onboarding = null,
    DesktopAccountService? AccountService = null,
    IExternalBackupDestinationStore? ExternalBackupDestinationStore = null,
    IBackupDestinationPicker? BackupDestinationPicker = null,
    IPostCommitBackupScheduler? AutomaticBackupScheduler = null,
    Presentation.ConnectionRenewalViewModel? ConnectionRenewal = null,
    PocketVault.Application.Sharing.DesktopSharingService? Sharing = null,
    Presentation.IRecoveryKitRequirementStore? KitRequirement = null,
    Presentation.IRecoveryKitFileSaver? KitFileSaver = null,
    Presentation.IRecoveryKitPrinter? KitPrinter = null,
    TimeSpan? DeleteUndoWindow = null,
    PocketVault.Application.Export.IPasswordExportService? PasswordExport = null,
    ICsvExportPicker? ExportPicker = null,
    Presentation.ScreenShareViewModel? ScreenShare = null,
    PocketVault.Application.Security.PwnedPasswordChecker? PwnedChecker = null);
