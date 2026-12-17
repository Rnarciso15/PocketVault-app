// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Recovery;
using PocketVault.Core.Recovery;
namespace PocketVault.UnitTests;
internal sealed class PresentationFixture : IAsyncDisposable
{
 private readonly ApplicationOperationCoordinator _operations = new();
 private int _disposed;
 private int _shellDisposed;
 public NoteOperationGate NotesOperationGate { get; } = new();
 public FakeVault Vault { get; } = new();
 public FakeClock Clock { get; } = new();
 public FeaturePresentationTests.TestDialogs Dialogs { get; } = new();
 public FeaturePresentationTests.TestBackups Backups { get; } = new();
 public FeaturePresentationTests.TestClipboard Clipboard { get; } = new();
 public TestLauncher Launcher { get; } = new();
 public TestCsvFilePicker Picker { get; } = new();
 public TestTotp Totp { get; } = new();
 public DocumentsPresentationTests.FakeGateway Documents { get; } = new();
 /// <summary>O seletor de ficheiros dos documentos. Sem ele o shell abria o diálogo verdadeiro do Windows.</summary>
 public DocumentsPresentationTests.FakePicker DocumentPicker { get; } = new();
 internal Settings SettingsStore { get; } = new();
 public VaultSessionManager Sessions { get; }
 public SessionVaultService Entries { get; }
 public ShellViewModel Shell { get; }
 /// <summary>Permite a um teste fazer a criação do runtime de sync falhar de forma controlada.</summary>
 public Func<PocketVault.Core.Vaults.IVaultSession, CancellationToken, Task<PocketVault.App.DesktopSyncRuntime>>? SyncRuntimeFactory { get; set; }
 public PresentationFixture(
  IDesktopServerEndpointStore? serverEndpoints = null, PocketVault.App.Presentation.OnboardingViewModel? onboarding = null,
  PocketVault.App.Presentation.IRecoveryKitRequirementStore? kitRequirement = null, PocketVault.App.Presentation.IRecoveryKitFileSaver? kitFileSaver = null)
 {
  Sessions = new VaultSessionManager(Vault);
  var sessions = Sessions;
  var settings = new AutoLockSettings(1);
  Entries = new SessionVaultService(Vault, _operations);
  // As notas apontam para uma base de dados temporária: senão o shell usa `data/vault.db` ao lado do executável,
  // `IsVaultMissing()` passa a dizer que há um cofre e os testes de criação veem o ecrã errado.
  var notesDatabase = Path.Combine(AppContext.BaseDirectory, "tmp", "notas", Guid.NewGuid().ToString("N"), "vault.db");
  var recoveryRepository = new PocketVault.Infrastructure.Persistence.SqliteVaultRepository(notesDatabase + ".recovery");
  var recoveryCrypto = new PocketVault.Infrastructure.Cryptography.AesGcmCryptoService();
  var recoveryStore = new EmptyRecoveryKitStore();
  var recoveryService = new RecoveryKitService(recoveryStore,
   new PocketVault.Infrastructure.Cryptography.RecoveryKitCryptography(recoveryCrypto),
   new PocketVault.Infrastructure.Cryptography.Argon2idKeyDerivationService(), recoveryCrypto,
   new VaultPrivateMetadataStore(recoveryRepository, recoveryCrypto),
   new RecoveryKitMigrationService(recoveryStore,
    new PocketVault.Infrastructure.Backups.SqliteBackupService(notesDatabase + ".recovery", notesDatabase + ".backups"),
    new NoRestoreCoordinator()), Clock);
  var notes = new SessionNoteService(new VaultNoteService(
   new PocketVault.Infrastructure.Persistence.SqliteVaultRepository(notesDatabase),
   new PocketVault.Infrastructure.Cryptography.AesGcmCryptoService()),
   new NoteOperationGateCoordinator(_operations, NotesOperationGate));
  Shell = new ShellViewModel(new ShellDependencies(Vault, () => true, sessions, _operations, Entries, notes,
   new PocketVault.Application.Import.CsvVaultImporter(Entries, new PocketVault.Infrastructure.Import.FileImportOpener()),
   Backups, Clipboard, new AutoLockController(sessions, Clock, settings), SettingsStore, settings, null, Totp,
   new NavigationService(), new EntryDraftStore(), Dialogs, Launcher, Picker, DocumentPicker,
   new DisabledWindowsIntegration(), new NoRestoreHealth(), new NoRestoreCoordinator(), Documents, AppVersion.Current,
    serverEndpoints ?? new PocketVault.Infrastructure.Persistence.JsonDesktopServerEndpointStore(), (session, token) => SyncRuntimeFactory?.Invoke(session, token) ?? throw new NotSupportedException(),
   (_, _, _, _) => throw new NotSupportedException(), (_, _) => Task.FromResult<IReadOnlyList<PocketVault.Core.Vaults.SyncConflict>>([]),
   (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(),
   new PocketVault.Application.Notes.NoteExportService(new PocketVault.Infrastructure.Documents.FileDocumentExportWriter()), recoveryService, Onboarding: onboarding, KitRequirement: kitRequirement, KitFileSaver: kitFileSaver));
 }
 private sealed class EmptyRecoveryKitStore : IRecoveryKitStore
 {
  private readonly RecoveryKitState _state = new(new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
   KdfParameters.Recommended, new byte[16], Guid.NewGuid(), [1]), null, null, null);
  public Task<RecoveryKitState> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_state);
  public Task<bool> TryCommitAsync(RecoveryKitState expected, RecoveryKitReplacement replacement, CancellationToken cancellationToken = default) => Task.FromResult(false);
 }
 /// <summary>Um restauro que nunca é pedido: a apresentação que o exercita usa o seu próprio duplo.</summary>
 private sealed class NoRestoreCoordinator : PocketVault.Application.Backups.IVaultRestoreCoordinator
 {
  public Task<PocketVault.Application.Backups.IRestorePreparation> PrepareAsync(string fileName, string masterPassword, IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
   => throw new NotSupportedException();
  public Task<PocketVault.Application.Backups.IRestorePreparation> PrepareForValidationAsync(string fileName, ReadOnlyMemory<byte> masterPassword, PocketVault.Core.Vaults.VaultAccess liveSession, CancellationToken cancellationToken)
   => throw new NotSupportedException();
 }
 /// <summary>Stands in for the TOTP service so the gate can be driven without a phone.</summary>
 internal sealed class TestTotp : PocketVault.Core.Vaults.IVaultTotpService
 {
  public bool Enrolled;
  public bool Trusted;
  public void RevokeVerification() { Trusted = false; }
  public Task<bool> IsVerificationRequiredAsync(PocketVault.Core.Vaults.IVaultSession session, CancellationToken cancellationToken = default) => Task.FromResult(Enrolled && !Trusted);
  public string ExpectedCode = "123456";
  public int Verifications;
  public bool WasDisabled;
  public PocketVault.Core.Vaults.TotpEnrolment? LastEnrolment;
  public PocketVault.Core.Vaults.TotpEnrolment? ConfirmedEnrolment;
  public byte[]? SecretObservedAfterConfirmation;
  public bool HoldConfirmation;
  public bool HonorConfirmationCancellation;
  public TaskCompletionSource ConfirmationEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
  public TaskCompletionSource ReleaseConfirmation { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
  public Task<bool> IsEnrolledAsync(PocketVault.Core.Vaults.IVaultSession session, CancellationToken cancellationToken = default) => Task.FromResult(Enrolled);
  public Task<PocketVault.Core.Vaults.TotpEnrolment> BeginEnrolmentAsync(PocketVault.Core.Vaults.IVaultSession session, CancellationToken cancellationToken = default)
  {
   LastEnrolment = new PocketVault.Core.Vaults.TotpEnrolment(Enumerable.Repeat((byte)0xA5, 20).ToArray(), "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "otpauth://totp/PocketVault", PocketVault.Core.Cryptography.TotpParameters.Default);
   return Task.FromResult(LastEnrolment);
  }
  public async Task<bool> ConfirmEnrolmentAsync(PocketVault.Core.Vaults.IVaultSession session, PocketVault.Core.Vaults.TotpEnrolment enrolment, string? code, CancellationToken cancellationToken = default)
  {
   if (code != ExpectedCode) return false;
   ConfirmedEnrolment = enrolment;
   ConfirmationEntered.TrySetResult();
   if (HoldConfirmation)
   {
    if (HonorConfirmationCancellation) await ReleaseConfirmation.Task.WaitAsync(cancellationToken);
    else await ReleaseConfirmation.Task;
   }
   SecretObservedAfterConfirmation = enrolment.Secret.ToArray();
   Enrolled = true; Trusted = true;
   return true;
  }
   public TaskCompletionSource? VerificationStarted;
   public TaskCompletionSource? VerificationRelease;
   public Exception? VerificationFailure;
   public async Task<bool> VerifyAsync(PocketVault.Core.Vaults.IVaultSession session, string? code, CancellationToken cancellationToken = default)
  {
   Verifications++;
    if (VerificationFailure is not null) throw VerificationFailure;
    if (VerificationRelease is not null)
    {
     return await session.RunAsync(async _ =>
     {
      VerificationStarted?.TrySetResult();
      // Mantém a operação já admitida até ao sinal de teste. Se o lock ganhar a corrida,
      // VaultSession só devolve o resultado depois de verificar novamente o estado revogado.
      await VerificationRelease.Task;
      if (code == ExpectedCode) { Trusted = true; }
      return code == ExpectedCode;
     }, cancellationToken);
    }
    VerificationStarted?.TrySetResult();
   if (code == ExpectedCode) { Trusted = true; }
    return code == ExpectedCode;
  }
  public Task DisableAsync(PocketVault.Core.Vaults.IVaultSession session, CancellationToken cancellationToken = default)
  {
   Enrolled = false; WasDisabled = true; return Task.CompletedTask;
  }
 }

 /// <summary>Stands in for the operating-system dialog, which no test can drive.</summary>
 internal sealed class TestCsvFilePicker : ICsvFilePicker
 {
  public string? NextPath;
  public int Calls;
  public string? PickCsvToImport() { Calls++; return NextPath; }
 }
 public Task UnlockAsync() => Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
 public async ValueTask DisposeAsync()
 {
  if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
  try { await DisposeShellAsync(); }
  finally { _operations.Dispose(); }
 }
 public async Task DisposeShellAsync()
 {
  if (Interlocked.Exchange(ref _shellDisposed, 1) != 0) return;
  await Shell.DisposeAsync();
 }
 public sealed class FakeClock : IClock { public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow; }
 /// <summary>
 /// Guarda o que lhe dão, como o cofre faz.
 /// </summary>
 internal sealed class Settings : ISecuritySettingsStore
 {
  private AutoLockSettings _current = new(1);
  public int Saves;
  public Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_current);
  public Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default)
  {
   _current = settings; Saves++; return Task.CompletedTask;
  }
 }
 public sealed class FakeVault : IVaultService
 {
  public List<LoginEntry> Items { get; } =
  [
   new(Guid.NewGuid(), "Conta de exemplo", "utilizador.demo", "synthetic-only", "https://example.invalid", "Dados sintéticos para validação visual.", "Pessoal", ["demo"], true, 1),
   new(Guid.NewGuid(), "Projeto de exemplo", "equipa.demo", "synthetic-only", "", "", "Trabalho", [], false, 1)
  ];
  public bool FailSave;
  public int? FailUpdateAt;
  private int _updateCount;
  /// <summary>Recusa a password como um cofre verdadeiro recusaria uma errada.</summary>
  public bool RejectOpen;
  public Exception? OpenError;
  public Action? BeforeWrite;
  /// <summary>Chamado depois de cada entrada importada ficar guardada, com o total até aí.</summary>
  public Action<int>? AfterEachImportedEntry;
  public TaskCompletionSource<IReadOnlyList<LoginEntry>>? PendingRead;
  public TaskCompletionSource<LoginEntry?>? PendingEntryRead;
  public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
  public Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) => OpenError is { } openError ? throw openError : RejectOpen ? throw new VaultAuthenticationException() : Task.FromResult(new VaultAccess(new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended, new byte[16], Guid.NewGuid(), [1]), new SensitiveBuffer(new byte[32])));
  public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
  public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) => PendingRead?.Task ?? Task.FromResult<IReadOnlyList<LoginEntry>>(Items.ToArray());
  public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) => PendingEntryRead?.Task ?? Task.FromResult(Items.FirstOrDefault(e => e.Id == entryId));
  public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default)
  {
   BeforeWrite?.Invoke();
   if (FailSave) throw new VaultConcurrencyException();
   var saved = entry with { Id = Guid.NewGuid(), Revision = 1 }; Items.Add(saved); return Task.FromResult(saved);
  }
  public async Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default)
  {
   BeforeWrite?.Invoke();
   if (FailSave) throw new VaultConcurrencyException();
   var count = 0;
   await foreach (var entry in entries.WithCancellation(cancellationToken))
   {
    Items.Add(entry with { Id = Guid.NewGuid(), Revision = 1 });
    written?.Report(++count);
    AfterEachImportedEntry?.Invoke(count);
   }
   return count;
  }
  public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default)
  {
   BeforeWrite?.Invoke();
   if (FailUpdateAt is int failAt && ++_updateCount == failAt) throw new VaultConcurrencyException();
   if (FailSave) throw new VaultConcurrencyException();
   var saved = entry with { Revision = entry.Revision + 1 }; Items.RemoveAll(e => e.Id == entry.Id); Items.Add(saved); return Task.FromResult(saved);
  }
  public Task<IReadOnlyList<LoginEntry>> UpdateEntriesAsync(VaultAccess access, IReadOnlyList<LoginEntry> entries, CancellationToken cancellationToken = default)
  {
   BeforeWrite?.Invoke();
   if (FailSave) throw new VaultConcurrencyException();
   var updated = new List<LoginEntry>(entries.Count);
   foreach (var entry in entries)
   {
    if (FailUpdateAt is int failAt && ++_updateCount == failAt) throw new VaultConcurrencyException();
    var current = Items.FirstOrDefault(item => item.Id == entry.Id && item.Revision == entry.Revision);
    if (current is null) throw new VaultConcurrencyException();
    updated.Add(entry with { Revision = entry.Revision + 1 });
   }
   foreach (var entry in updated)
   {
    Items.RemoveAll(current => current.Id == entry.Id);
    Items.Add(entry);
   }
   return Task.FromResult<IReadOnlyList<LoginEntry>>(updated);
  }
  public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) { Items.RemoveAll(e => e.Id == entryId); return Task.CompletedTask; }
 }
 public sealed class TestLauncher : IExternalUriLauncher { public int Opens; public Uri? LastUri; public void Open(Uri uri) { Opens++; LastUri = uri; } }
}

/// <summary>Adia a entrega de um resultado de operação de notas à view model, sem bloquear o cofre.</summary>
internal sealed class NoteOperationGate
{
 private readonly object _sync = new();
 private PendingOperation? _pending;

 public GateHandle HoldNext(string operationName) => HoldNext(operationName, waitBeforeOperation: false);

 public GateHandle HoldNextBefore(string operationName) => HoldNext(operationName, waitBeforeOperation: true);

 private GateHandle HoldNext(string operationName, bool waitBeforeOperation)
 {
  var pending = new PendingOperation(operationName, waitBeforeOperation);
  lock (_sync)
  {
   if (_pending is not null) throw new InvalidOperationException("Já existe uma operação de notas suspensa.");
   _pending = pending;
  }
  return new GateHandle(pending.Reached.Task, () => pending.Release.TrySetResult());
 }

 public async Task WaitIfRequestedAsync(string operationName, bool beforeOperation)
 {
  PendingOperation? pending;
  lock (_sync)
  {
   pending = _pending?.OperationName == operationName && _pending.WaitBeforeOperation == beforeOperation ? _pending : null;
   if (pending is not null) _pending = null;
  }
  if (pending is null) return;
  pending.Reached.TrySetResult();
  await pending.Release.Task.ConfigureAwait(false);
 }

 private sealed record PendingOperation(string OperationName, bool WaitBeforeOperation)
 {
  public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
  public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
 }

 public sealed record GateHandle(Task Reached, Action Release);
}

internal sealed class NoteOperationGateCoordinator(
 IApplicationOperationCoordinator inner,
 NoteOperationGate gate) : IApplicationOperationCoordinator
{
 public bool IsShuttingDown => inner.IsShuttingDown;

 public async Task ExecuteAsync(ApplicationOperationOptions options, Func<CancellationToken, Task> operation,
  CancellationToken cancellationToken = default)
 {
  await gate.WaitIfRequestedAsync(options.Name, beforeOperation: true).ConfigureAwait(false);
  await inner.ExecuteAsync(options, operation, cancellationToken).ConfigureAwait(false);
  await gate.WaitIfRequestedAsync(options.Name, beforeOperation: false).ConfigureAwait(false);
 }

 public async Task<T> ExecuteAsync<T>(ApplicationOperationOptions options, Func<CancellationToken, Task<T>> operation,
  CancellationToken cancellationToken = default)
 {
  await gate.WaitIfRequestedAsync(options.Name, beforeOperation: true).ConfigureAwait(false);
  var result = await inner.ExecuteAsync(options, operation, cancellationToken).ConfigureAwait(false);
  await gate.WaitIfRequestedAsync(options.Name, beforeOperation: false).ConfigureAwait(false);
  return result;
 }

 public bool BeginShutdown() => inner.BeginShutdown();
 public Task WaitForDrainAsync(CancellationToken cancellationToken = default) => inner.WaitForDrainAsync(cancellationToken);
 public Task ShutdownAsync(Func<Task> releaseSessionAsync, Func<Task> releaseServicesAsync,
  TimeSpan? drainTimeout = null, CancellationToken cancellationToken = default) =>
  inner.ShutdownAsync(releaseSessionAsync, releaseServicesAsync, drainTimeout, cancellationToken);
}
