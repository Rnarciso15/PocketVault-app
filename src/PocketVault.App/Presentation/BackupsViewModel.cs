// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Persistence;
using PocketVault.Application.Backups;
using PocketVault.Core.Vaults;
namespace PocketVault.App.Presentation;
public sealed partial class BackupsViewModel : ObservableViewModel
{
 private readonly IBackupService _service;
 private readonly Func<bool> _unlocked;
 private readonly Func<Task> _lock;
 private readonly IUiDialogService _dialogs;
 private readonly Action<string> _status;
 private int _generation;
 private int _busy;
  private CancellationTokenSource? _operationCancellation;
 private bool _isLoadingVisible;
 private string? _loadError;
 private BackupDescriptor? _selected;
 private readonly IVaultRestoreCoordinator? _restore;
 /// <summary>O backup completo ligado ao botão. Sem ele a página cria o rápido, como antes.</summary>
 private readonly IFullBackupCreation? _full;
 private readonly IExternalBackupDestinationStore? _destinationStore;
 private readonly IBackupDestinationPicker? _destinationPicker;
 private readonly IPostCommitBackupScheduler? _automaticBackup;
 private readonly Func<PocketVault.Core.Vaults.IVaultSession?>? _sessionOf;
 private readonly PocketVault.Application.Export.IPasswordExportService? _export;
 private readonly ICsvExportPicker? _exportPicker;
 private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
 private AutomaticBackupState _automaticBackupState = AutomaticBackupState.Empty;
 private string? _externalDestination;
 private string? _externalBackupError;
 /// <summary>O relógio de «há 2 dias». Os testes passam o seu.</summary>
 private readonly Func<DateTimeOffset> _now;
 public BackupsViewModel(IBackupService service, Func<bool> unlocked, Func<Task> lockVault, IUiDialogService dialogs, Action<string> status, IVaultRestoreCoordinator? restore = null, Func<DateTimeOffset>? now = null, IFullBackupCreation? full = null, IExternalBackupDestinationStore? destinationStore = null, IBackupDestinationPicker? destinationPicker = null, IPostCommitBackupScheduler? automaticBackup = null,
  Func<PocketVault.Core.Vaults.IVaultSession?>? session = null, PocketVault.Application.Export.IPasswordExportService? passwordExport = null, ICsvExportPicker? exportPicker = null)
 {
  _sessionOf = session; _export = passwordExport; _exportPicker = exportPicker;
  _full = full;
  _destinationStore = destinationStore;
  _destinationPicker = destinationPicker;
  _automaticBackup = automaticBackup;
  if (_automaticBackup is not null) _automaticBackup.StateChanged += OnAutomaticBackupStateChanged;
  _service = service; _unlocked = unlocked; _lock = lockVault; _dialogs = dialogs; _status = status; _restore = restore;
  _now = now ?? (() => DateTimeOffset.Now);
  RefreshCommand = new AsyncRelayCommand(_ => RefreshAsync(), _ => CanStart);
  CreateCommand = new AsyncRelayCommand(_ => CreateAsync(), _ => CanStart);
  CreateExternalCommand = new AsyncRelayCommand(_ => CreateExternalBackupAsync(), _ => CanStart && CanUseExternalBackup);
  ChangeExternalDestinationCommand = new AsyncRelayCommand(_ => ChangeExternalDestinationAsync(), _ => CanStart && _destinationStore is not null && _destinationPicker is not null);
  ExportCommand = new AsyncRelayCommand(_ => ExportAsync(), _ => CanStart && CanExport);
  CancelCreateCommand = new RelayCommand(_ => _operationCancellation?.Cancel(), _ => IsCreating);
  RestoreCommand = new AsyncRelayCommand(_ => RestoreAsync(), _ => CanStart && HasSelection, confirm: _ => ConfirmRestoreAsync());
  InitializePresentation();
 }
 public ObservableCollection<BackupDescriptor> Items { get; } = [];
 public BackupDescriptor? Selected { get => _selected; set { Set(ref _selected, value); Changed(nameof(HasSelection)); NotifyCommands(); } }
 public bool HasSelection => Selected is not null;
 public bool IsBusy => _busy != 0;
 public bool IsLoadingVisible { get => _isLoadingVisible; private set { if (Set(ref _isLoadingVisible, value)) Changed(nameof(ShowInitialLoading)); } }
 public string? LoadError { get => _loadError; private set { Set(ref _loadError, value); Changed(nameof(HasLoadError)); Changed(nameof(IsEmptyState)); } }
 public bool HasLoadError => !string.IsNullOrEmpty(LoadError);
 public bool HasItems => Items.Count > 0;
 public bool IsEmptyState => !IsLoadingVisible && !HasLoadError && !HasItems;
 private bool CanStart => !IsBusy;
 private bool CanUseExternalBackup => _full is not null && _destinationStore is not null && _destinationPicker is not null;
 public string? ExternalDestination { get => _externalDestination; private set { if (Set(ref _externalDestination, value)) Changed(nameof(ExternalDestinationLabel)); } }
 public string ExternalDestinationLabel => string.IsNullOrWhiteSpace(ExternalDestination)
  ? "Ainda não escolheste uma pasta externa."
  : Directory.Exists(ExternalDestination) ? ExternalDestination : "Destino indisponível: " + ExternalDestination;
 public string? ExternalBackupError { get => _externalBackupError; private set { Set(ref _externalBackupError, value); Changed(nameof(HasExternalBackupError)); } }
 public bool HasExternalBackupError => !string.IsNullOrWhiteSpace(ExternalBackupError);
 public bool CanCreateExternalBackup => CanUseExternalBackup;
 public bool HasPendingAutomaticBackup => _automaticBackupState.HasPendingBackup;
 public bool CanRetryAutomaticBackup => HasPendingAutomaticBackup && !IsBusy;
 public string AutomaticBackupStatus => HasPendingAutomaticBackup
  ? "Há alterações à espera de uma cópia externa. O cofre continua disponível."
  : "As alterações recentes estão guardadas na cópia externa.";
 public string Location => AppDataVaultPaths.ResolveUnderRoot("backups");
 public string Latest => Items.Count == 0 ? "Ainda não existem cópias de segurança." : Items.OrderByDescending(b => b.CreatedUtc).First().CreatedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
 /// <summary>Exportar as palavras-passe para outro gestor.</summary>
 public AsyncRelayCommand ExportCommand { get; }
 private PocketVault.Application.Export.ExportFormat _exportFormat;
 /// <summary>Formato escolhido para o CSV exportado (omissão: Google, o mais aceite).</summary>
 public PocketVault.Application.Export.ExportFormat ExportFormat { get => _exportFormat; set => Set(ref _exportFormat, value); }
 public bool IsGoogleExport { get => ExportFormat == PocketVault.Application.Export.ExportFormat.Google; set { if (value) SetExportFormat(PocketVault.Application.Export.ExportFormat.Google); } }
 public bool IsBitwardenExport { get => ExportFormat == PocketVault.Application.Export.ExportFormat.Bitwarden; set { if (value) SetExportFormat(PocketVault.Application.Export.ExportFormat.Bitwarden); } }
 public bool IsKeePassExport { get => ExportFormat == PocketVault.Application.Export.ExportFormat.KeePassXc; set { if (value) SetExportFormat(PocketVault.Application.Export.ExportFormat.KeePassXc); } }
 private void SetExportFormat(PocketVault.Application.Export.ExportFormat format)
 { if (Set(ref _exportFormat, format, nameof(ExportFormat))) { Changed(nameof(IsGoogleExport)); Changed(nameof(IsBitwardenExport)); Changed(nameof(IsKeePassExport)); } }
 public bool CanExport => _export is not null && _exportPicker is not null && _sessionOf is not null;

 /// <summary>
 /// Exportar para CSV: o ficheiro sai SEM cifragem. Por isso: aviso claro, palavra-passe principal pedida outra vez, e a pasta
 /// é escolhida pela pessoa. Nada é registado nem guardado: nem o caminho, nem o conteúdo.
 /// </summary>
 private async Task ExportAsync()
 {
  if (!_unlocked() || !CanExport || _sessionOf?.Invoke() is not { IsUnlocked: true } session) return;
  if (!await _dialogs.ConfirmAsync(
    "O ficheiro CSV não é cifrado: quem o abrir lê todas as tuas palavras-passe. Não o abras numa folha de cálculo (pode alterar valores). Guarda-o num sítio de confiança e apaga-o depois de importar no outro gestor.",
    title: "Exportar as palavras-passe?", confirmLabel: "Continuar")) return;
  var password = await _dialogs.RequestMasterPasswordAsync("Para exportar é preciso a palavra-passe principal do cofre.");
  if (string.IsNullOrEmpty(password)) { _status("Exportação cancelada."); return; }
  if (!BeginBusy()) return;
  try
  {
   if (!await _export!.VerifyPasswordAsync(session, password)) { _status("Palavra-passe principal incorreta. Nada foi exportado."); return; }
   var path = _exportPicker!.PickCsvToSave();
   if (string.IsNullOrWhiteSpace(path)) { _status("Exportação cancelada."); return; }
   int count;
   await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 16 * 1024, FileOptions.Asynchronous))
    count = await _export.ExportAsync(session, file, ExportFormat);
   _status(count == 1 ? "1 palavra-passe exportada. O ficheiro não está cifrado: apaga-o depois de importar." : $"{count} palavras-passe exportadas. O ficheiro não está cifrado: apaga-o depois de importar.");
  }
  catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PocketVault.Core.Vaults.VaultLockedException)
  { _status("Não foi possível exportar. Nada foi alterado no cofre."); }
  finally { EndBusy(); }
 }
 public AsyncRelayCommand RefreshCommand { get; }
 public AsyncRelayCommand CreateCommand { get; }
 public AsyncRelayCommand CreateExternalCommand { get; }
 public AsyncRelayCommand ChangeExternalDestinationCommand { get; }
 public AsyncRelayCommand RetryAutomaticBackupCommand { get; private set; } = null!;
 /// <summary>Cancela o backup em curso. Só faz sentido enquanto ele corre.</summary>
 public RelayCommand CancelCreateCommand { get; }
 public AsyncRelayCommand RestoreCommand { get; }
 public async Task RefreshAsync()
 {
  if (!BeginBusy()) return;
   using var cancellation = BeginCancellation();
   try { await RefreshCoreAsync(cancellation.Token); }
   catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
   finally { EndCancellation(cancellation); EndBusy(); }
 }
 public async Task CreateAsync()
 {
  if (!BeginBusy()) return;
   using var cancellation = BeginCancellation();
   try
   {
    if (_full is null)
    {
     await _service.CreateAsync(cancellation.Token); if (!_unlocked()) return; CreateError = null; await RefreshCoreAsync(cancellation.Token); _status("✓ Backup criado");
    }
    else await CreateFullAsync(_full, cancellation.Token);
   }
   catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { _status("Criação da cópia cancelada."); }
  catch (InsufficientBackupSpaceException space)
  {
   CreateError = $"Não há espaço livre suficiente na pasta dos backups: este backup precisa de cerca de {DocumentAppearances.Size(space.RequiredBytes)} e há {DocumentAppearances.Size(space.AvailableBytes)} disponíveis. Liberta espaço ou apaga backups antigos e tenta outra vez.";
   _status("Não foi possível criar o backup.");
  }
  catch (VaultLockedException) { _status("O cofre foi bloqueado. O backup não foi criado."); }
  catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { CreateError = "Confirma que há espaço livre e permissões na pasta de backups, e tenta outra vez."; _status("Não foi possível criar o backup."); }
   finally { EndCreateProgress(); EndCancellation(cancellation); EndBusy(); }
 }
 private async Task ChangeExternalDestinationAsync()
 {
  if (!CanUseExternalBackup || !BeginBusy()) return;
  using var cancellation = BeginCancellation();
  try
  {
   var selected = await _destinationPicker!.PickDirectoryAsync(cancellation.Token);
   if (selected is null) return;
   await _destinationStore!.SaveAsync(selected, cancellation.Token);
   ExternalDestination = Path.GetFullPath(selected);
   ExternalBackupError = null;
   if (_automaticBackup is not null) await _automaticBackup.RetryPendingAsync().ConfigureAwait(true);
   _status("Pasta externa guardada.");
  }
  catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
  catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
  {
   ExternalBackupError = "Não foi possível guardar essa pasta. Confirma que a unidade está disponível e escolhe outra.";
   _status("Não foi possível guardar a pasta externa.");
  }
  finally { EndCancellation(cancellation); EndBusy(); }
 }

 private async Task CreateExternalBackupAsync()
 {
  if (!CanUseExternalBackup || !BeginBusy()) return;
  using var cancellation = BeginCancellation();
  try
  {
   var destination = await _destinationStore!.LoadAsync(cancellation.Token);
   ExternalDestination = destination;
   if (destination is null)
   {
    destination = await _destinationPicker!.PickDirectoryAsync(cancellation.Token);
    if (destination is null) return;
    await _destinationStore.SaveAsync(destination, cancellation.Token);
    destination = Path.GetFullPath(destination);
    ExternalDestination = destination;
   }
   else if (!Directory.Exists(destination))
   {
    ExternalBackupError = "A unidade escolhida não está disponível. Liga-a ou escolhe outra pasta.";
    _status("O destino externo não está disponível.");
    return;
   }

   ExternalBackupError = null;
   var observedAutomaticState = _automaticBackup is null
    ? AutomaticBackupState.Empty
    : await _automaticBackup.GetStateAsync(cancellation.Token);
   var summary = await CreateFullAsync(_full!, cancellation.Token, destination);
   if (summary is not null && _automaticBackup is not null)
   {
    await _automaticBackup.MarkExternalBackupCompletedAsync(observedAutomaticState);
    SetAutomaticBackupState(await _automaticBackup.GetStateAsync());
   }
  }
  catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { _status("Criação da cópia externa cancelada."); }
  catch (InsufficientBackupSpaceException space)
  {
   ExternalBackupError = $"A pasta externa não tem espaço suficiente: são necessários cerca de {DocumentAppearances.Size(space.RequiredBytes)} e há {DocumentAppearances.Size(space.AvailableBytes)} disponíveis.";
   _status("Não foi possível criar a cópia externa.");
  }
  catch (VaultLockedException) { ExternalBackupError = "O cofre foi bloqueado. A cópia externa não foi criada."; }
  catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
  {
   ExternalBackupError = "Não foi possível criar a cópia externa. Confirma que a unidade está ligada e tem espaço e permissões.";
   _status("Não foi possível criar a cópia externa.");
  }
  finally { EndCreateProgress(); EndCancellation(cancellation); EndBusy(); }
 }

 private Task<bool> ConfirmRestoreAsync()
 {
  if (!_unlocked() || Selected is null) return Task.FromResult(false);
  return _dialogs.ConfirmAsync(
   "O cofre é bloqueado e os dados atuais são substituídos por este backup. Antes, o PocketVault guarda um backup do estado atual.",
   title: $"Restaurar o backup de {LongDate(Selected.CreatedUtc).ToLowerInvariant()}?",
   confirmLabel: "Restaurar");
 }
 /// <summary>Restaurar: preparar ao lado, olhar, perguntar, e só então promover.</summary>
 /// <remarks>
 /// Pede a Master Password (sem ela não há como autenticar os documentos nem marcar o cofre se o restauro ficar incompleto).
 /// Desistir em qualquer ponto descarta a preparação e não promove nada. O cofre é bloqueado <b>depois</b> de a decisão
 /// estar tomada e antes de a base de dados ser trocada: preparar e validar não tocam no cofre em uso.
 /// </remarks>
 private async Task RestoreAsync()
 {
  if (!BeginBusy()) return;
  var backup = Selected;
  try
  {
   if (!_unlocked() || backup is null) return;
   if (_restore is null) { await LegacyRestoreAsync(backup); return; }

   var password = await _dialogs.RequestMasterPasswordAsync(
    $"Para restaurar «{backup.FileName}» é preciso a palavra-passe principal do cofre que está nessa cópia.");
   if (string.IsNullOrEmpty(password)) { _status("Restauro cancelado."); return; }

   using var cancellation = BeginCancellation();
   var progress = new Progress<RestoreProgress>(Report);
   await using var preparation = await _restore.PrepareAsync(backup.FileName, password, progress, cancellation.Token);

   if (!await DecideAsync(preparation)) { _status("Restauro cancelado. Nada foi alterado."); return; }

   // Soltar o token antes de bloquear: o bloqueio faz `Clear()`, que cancela `_operationCancellation`, e esse era o token
   // deste restauro; o bloqueio cancelava aquilo que ele próprio prepara e o rodapé dizia «Restauro cancelado.».
   _operationCancellation = null;
   await _lock();
   // Promover e trocar são o passo atómico do restauro: a decisão está tomada e o cofre fechado, não há nada que o deva interromper.
   var outcome = await preparation.CompleteAsync(!preparation.Plan.IsComplete, CancellationToken.None);
   var discarded = outcome.DocumentsReclaimed > 0 ? $" {outcome.DocumentsReclaimed} documento(s) mais recente(s) foram apagados." : "";
   _status(outcome.WasPartial
    ? $"✓ Cópia restaurada sem {outcome.Missing.Count} documento(s).{discarded} Desbloqueia novamente o cofre."
    : $"✓ Cópia restaurada.{discarded} Desbloqueia novamente o cofre.");
  }
  catch (OperationCanceledException) when (_operationCancellation?.IsCancellationRequested == true) { _status("Restauro cancelado."); }
  catch (RestoreRefusedException refusal) { _status(refusal.Message); }
  catch (Exception ex) when (ex is BackupIntegrityException or FullBackupFormatException) { _status(DamagedBackupMessage); }
  catch (VaultAuthenticationException) { _status("A palavra-passe principal não abre o cofre desta cópia."); }
  catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { _status("Não foi possível restaurar a cópia de segurança."); }
  finally { if (_operationCancellation is not null) { var cancellation = _operationCancellation; _operationCancellation = null; cancellation.Dispose(); } EndBusy(); }
 }

 public const string DamagedBackupMessage = "Esta cópia de segurança está danificada e não pode ser restaurada. O cofre atual não foi alterado.";

 /// <summary>Devolve true se o restauro deve prosseguir. Perguntas separadas, nenhuma automática.</summary>
 private async Task<bool> DecideAsync(IRestorePreparation preparation)
 {
  // Recuar no tempo deixa sem dono os documentos importados depois desta cópia, e apagá-los é
  // definitivo. A pergunta existe porque há uma resposta possível: cancelar, exportar o que
  // interessa, e restaurar a seguir.
  if (preparation.Plan.DocumentsToReclaim > 0 && !await _dialogs.ConfirmAsync(
   $"Esta cópia não contém {preparation.Plan.DocumentsToReclaim} documento(s) que estão agora no cofre. Restaurar apaga-os do dispositivo, e não há como os recuperar depois.",
   title: "Restaurar apaga documentos mais recentes?",
   confirmLabel: "Restaurar mesmo assim")) return false;

  if (preparation.Plan.IsComplete) return true;

  if (!await _dialogs.AskAboutMissingDocumentsAsync(preparation.Plan.Missing)) return false;

  if (!preparation.CanRecordPartialRestore)
  {
   // Um restauro incompleto sem registo é o que ficou proibido: o utilizador descobriria a
   // falta ao abrir um anexo, meses depois, sem nada no cofre a avisá-lo.
   await _dialogs.InformAsync("Este cofre não tem onde registar um restauro incompleto, e um restauro incompleto sem registo não é feito.");
   return false;
  }

  return await _dialogs.ConfirmAsync(
   $"Estes {preparation.Plan.Missing.Count} documento(s) não são recuperados desta cópia. O cofre fica marcado como incompleto até isso ser resolvido.",
   title: "Restaurar sem os documentos em falta?",
   confirmLabel: "Restaurar parcialmente");
 }

 internal Task<bool> ConfirmPreparedRestoreAsync(IRestorePreparation preparation) => DecideAsync(preparation);

 private void Report(RestoreProgress progress) => _status(progress.Phase switch
 {
  RestorePhase.Verifying when progress.CurrentDocument is { } name =>
   $"A verificar {progress.DocumentsDone + 1}/{progress.DocumentsTotal}: {name} ({progress.Fraction:P0})",
  RestorePhase.Verifying => "A verificar a cópia de segurança...",
  _ => $"A preparar o restauro... ({progress.Fraction:P0})"
 });

 /// <summary>O caminho antigo, para quando o restauro por preparação não está ligado.</summary>
 private async Task LegacyRestoreAsync(BackupDescriptor backup)
 {
  // O caminho antigo só sabe de `.pvbak`; um completo precisa do restauro por preparação.
  if (backup.IsFull) { _status("Esta cópia completa precisa do restauro com verificação, que não está disponível."); return; }
  await _lock();
  using var cancellation = BeginCancellation();
  await _service.RestoreAsync(backup.FileName, true, cancellation.Token);
  _status("✓ Cópia restaurada. Desbloqueia novamente o cofre.");
 }
  private async Task RefreshCoreAsync(CancellationToken cancellationToken = default)
 {
  if (!_unlocked()) return;
  var generation = ++_generation;
  LoadError = null;
  if (_destinationStore is not null)
  {
   try { ExternalDestination = await _destinationStore.LoadAsync(cancellationToken); }
   catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ExternalBackupError = "Não foi possível ler a pasta externa guardada."; }
  }
  if (_automaticBackup is not null)
   SetAutomaticBackupState(await _automaticBackup.GetStateAsync(cancellationToken));
  using var loading = new CancellationTokenSource();
  _ = ShowLoadingAfterDelayAsync(generation, loading.Token);
  try
  {
    var list = await _service.ListAsync(cancellationToken);
   if (generation != _generation || !_unlocked()) return;
   Items.Clear(); foreach (var item in list.OrderByDescending(b => b.CreatedUtc)) Items.Add(item);
   Selected = null; Changed(nameof(Latest)); Changed(nameof(HasItems)); Changed(nameof(IsEmptyState)); NotifyPresentation();
   await RefreshSizeNoteAsync(generation, cancellationToken);
  }
  catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
  {
   if (generation == _generation && _unlocked()) { LoadError = "Não foi possível carregar os backups."; _status(LoadError); }
  }
  finally { loading.Cancel(); if (generation == _generation) { IsLoadingVisible = false; Changed(nameof(IsEmptyState)); } }
 }
 private async Task ShowLoadingAfterDelayAsync(int generation, CancellationToken cancellation)
 {
  try { await Task.Delay(LoadingGate.DelayMs, cancellation); }
  catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
  if (!cancellation.IsCancellationRequested && generation == _generation && _unlocked()) { IsLoadingVisible = true; Changed(nameof(IsEmptyState)); }
 }
 private bool BeginBusy() { if (!_unlocked() || Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false; Changed(nameof(IsBusy)); NotifyCommands(); return true; }
 private void EndBusy() { Interlocked.Exchange(ref _busy, 0); Changed(nameof(IsBusy)); NotifyCommands(); }
 private void NotifyCommands() { RefreshCommand.NotifyCanExecuteChanged(); CreateCommand.NotifyCanExecuteChanged(); CreateExternalCommand.NotifyCanExecuteChanged(); ChangeExternalDestinationCommand.NotifyCanExecuteChanged(); RestoreCommand.NotifyCanExecuteChanged(); RestoreItemCommand?.NotifyCanExecuteChanged(); CancelCreateCommand?.NotifyCanExecuteChanged(); RetryAutomaticBackupCommand?.NotifyCanExecuteChanged(); }
  public void Clear() { _operationCancellation?.Cancel(); ++_generation; Selected = null; Items.Clear(); IsLoadingVisible = false; LoadError = null; CreateError = null; CreateWarning = null; ExternalDestination = null; ExternalBackupError = null; EndCreateProgress(); Changed(nameof(Latest)); Changed(nameof(HasItems)); Changed(nameof(IsEmptyState)); NotifyPresentation(); NotifyCommands(); }
  private CancellationTokenSource BeginCancellation()
  {
   var cancellation = new CancellationTokenSource();
   _operationCancellation = cancellation;
   return cancellation;
  }
  private void EndCancellation(CancellationTokenSource cancellation)
  {
   if (ReferenceEquals(_operationCancellation, cancellation)) _operationCancellation = null;
   cancellation.Dispose();
  }
}
