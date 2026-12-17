// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Import;
using PocketVault.Core.Vaults;
using PocketVault.Application.Import;
namespace PocketVault.App.Presentation;

/// <summary>Uma linha saltada por já existir, com a decisão do utilizador. Carrega o número do registo (a segunda passagem encontra a linha por ele), nunca a password.</summary>
public sealed class ImportConflictItem(int recordNumber, string host, string username) : ObservableViewModel
{
 private bool _isSelected;
 public int RecordNumber { get; } = recordNumber;
 public string Host { get; } = host;
 public string Username { get; } = username;
 public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
 public string Label => string.IsNullOrEmpty(Username) ? $"Linha {RecordNumber}: {Host}" : $"Linha {RecordNumber}: {Host} · {Username}";
}

/// <summary>
/// Brings passwords in from a Google Password Manager or iCloud export. The chosen path is
/// held only for the duration of one import and only its file name is ever shown: a full
/// path can carry the user's real name and tends to end up in screenshots.
/// </summary>
public sealed partial class ImportViewModel : ObservableViewModel
{
 private const int MaximumListedRejections = 20;
 private readonly CsvVaultImporter _importer;
 private readonly IBackupService _backups;
 private readonly Func<IVaultSession?> _session;
 private readonly Func<bool> _unlocked;
 private readonly Func<Task> _lock;
 private readonly ICsvFilePicker _picker;
 private readonly IUiDialogService _dialogs;
 private readonly Action<string> _status;
 private readonly Func<Task> _reloadEntries;
 private CancellationTokenSource? _cancellation;
 private string? _path;
 private string? _selectedFileName;
 private string? _resultSummary;
 private string? _loadError;
 private bool _isImporting;
 private int _progressPercent;
 private int _imported;
 private int _skippedDuplicates;
 private int _totalInFile;
 private bool _resultSucceeded;
 private string _progressText = "";
 private int _generation;
 private int _busy;

 public ImportViewModel(CsvVaultImporter importer, IBackupService backups, Func<IVaultSession?> session,
                        Func<bool> unlocked, Func<Task> lockVault, ICsvFilePicker picker, IUiDialogService dialogs,
                        Action<string> status, Func<Task> reloadEntries)
 {
  _importer = importer; _backups = backups; _session = session; _unlocked = unlocked; _lock = lockVault;
  _picker = picker; _dialogs = dialogs; _status = status; _reloadEntries = reloadEntries;
  ChooseFileCommand = new RelayCommand(_ => ChooseFile(), _ => !IsBusy);
  ImportCommand = new AsyncRelayCommand(_ => ImportAsync(), _ => !IsBusy && HasFile && IsConfirmStep);
  CancelCommand = new RelayCommand(_ => _cancellation?.Cancel(), _ => IsImporting);
  ResolveConflictsCommand = new AsyncRelayCommand(_ => ResolveConflictsAsync(), _ => !IsBusy && Conflicts.Any(item => item.IsSelected), confirm: _ => ConfirmResolveAsync());
  InitializeSteps();
 }

 public string? SelectedFileName { get => _selectedFileName; private set { Set(ref _selectedFileName, value); Changed(nameof(HasFile)); NotifyCommands(); } }
 public bool HasFile => !string.IsNullOrEmpty(_path);
 public bool IsBusy => _busy != 0;
 public bool IsImporting { get => _isImporting; private set { Set(ref _isImporting, value); NotifyCommands(); } }
 public int ProgressPercent { get => _progressPercent; private set => Set(ref _progressPercent, value); }
 public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
 public string? ResultSummary { get => _resultSummary; private set { Set(ref _resultSummary, value); Changed(nameof(HasResult)); } }
 public bool HasResult => !string.IsNullOrEmpty(ResultSummary);
 public string? LoadError { get => _loadError; private set { Set(ref _loadError, value); Changed(nameof(HasLoadError)); } }
 public bool HasLoadError => !string.IsNullOrEmpty(LoadError);
 public ObservableCollection<string> Rejections { get; } = [];

 /// <summary>
 /// As linhas saltadas por já existirem: número do registo, host e utilizador, nunca a password. Cada uma traz uma caixa
 /// para pedir que fique antes a password do ficheiro.
 /// </summary>
 public ObservableCollection<ImportConflictItem> Conflicts { get; } = [];
 public bool HasConflicts => Conflicts.Count > 0;
 public bool HasRejections => Rejections.Count > 0;

 /// <summary>As contagens do último relatório (importadas mais duplicadas mais rejeitadas), à parte do resumo em texto; nunca uma segunda leitura do ficheiro.</summary>
 public int Imported { get => _imported; private set => Set(ref _imported, value); }
 public int SkippedDuplicates { get => _skippedDuplicates; private set => Set(ref _skippedDuplicates, value); }
 public int TotalInFile { get => _totalInFile; private set => Set(ref _totalInFile, value); }
 public bool ResultSucceeded { get => _resultSucceeded; private set => Set(ref _resultSucceeded, value); }

 /// <summary>Como terminou a última importação: concluída, cancelada ou falhada. Nenhuma enquanto não houver uma.</summary>
 public ImportOutcome Outcome { get => _outcome; private set => Set(ref _outcome, value); }
 private ImportOutcome _outcome;

 public RelayCommand ChooseFileCommand { get; }
 public AsyncRelayCommand ImportCommand { get; }
 public RelayCommand CancelCommand { get; }
 public AsyncRelayCommand ResolveConflictsCommand { get; }

 /// <summary>Aceita um ficheiro largado na zona de importação; guarda o caminho em privado e mostra só o nome. Vários ficheiros são recusados.</summary>
 public void AcceptDroppedFiles(string[]? paths)
 {
  if (IsBusy || paths is null || paths.Length == 0) return;
  if (paths.Length > 1) { LoadError = "Larga um ficheiro de cada vez."; return; }
  var dropped = paths[0];
  if (!string.Equals(Path.GetExtension(dropped), ".csv", StringComparison.OrdinalIgnoreCase))
  {
   LoadError = "Só são aceites ficheiros CSV exportados do Google Password Manager, do iCloud, do Bitwarden ou do KeePassXC.";
   return;
  }
  if (!File.Exists(dropped)) { LoadError = "Esse ficheiro já não está disponível."; return; }
  _path = dropped;
  SelectedFileName = Path.GetFileName(dropped);
  ClearResult();
 }

 /// <summary>Um resultado antigo ao lado de um ficheiro novo lê-se como sendo desse ficheiro.</summary>
 private void ClearResult()
 {
  ResultSummary = null; LoadError = null;
  Rejections.Clear(); Changed(nameof(HasRejections));
  Conflicts.Clear(); Changed(nameof(HasConflicts));
  Imported = 0; SkippedDuplicates = 0; TotalInFile = 0; ResultSucceeded = false; RejectedCount = 0; CarriedTotp = 0; Outcome = ImportOutcome.None;
  NotifyResultPresentation();
 }

 private void ChooseFile()
 {
  if (IsBusy) return;
  var chosen = _picker.PickCsvToImport();
  if (string.IsNullOrWhiteSpace(chosen)) return;
  _path = chosen;
  SelectedFileName = Path.GetFileName(chosen);
  ClearResult();
 }

 private async Task ImportAsync()
 {
  if (!_unlocked()) { _status("O cofre foi bloqueado. Desbloqueia-o e tenta outra vez."); return; }
  if (!BeginBusy()) { _status("Há outra operação em curso. Tenta daqui a um instante."); return; }
  var generation = ++_generation;
  var path = _path;
  using var cancellation = new CancellationTokenSource();
  _cancellation = cancellation;
  try
  {
   var session = _session();
   if (session is null || path is null)
   {
    LoadError = "O cofre não está aberto. Desbloqueia-o e escolhe outra vez o ficheiro.";
    _status(LoadError);
    return;
   }
   ClearResult();
   IsImporting = true; ProgressPercent = 0; ProgressText = "A preparar…";

   // Before the first write, always. A bad import is then undoable, and the backup takes
   // its own coordinator operation, so it must not run inside the import's session gate.
   await _backups.CreateAsync(cancellation.Token);
   if (generation != _generation || !_unlocked()) return;

   ProgressText = "A ler o ficheiro…";
   var progress = new Progress<ImportProgress>(value =>
   {
    if (generation != _generation || !_unlocked()) return;
    ProgressPercent = value.Percent;
    ProgressText = $"A importar… {value.Processed} linhas lidas";
   });

   var report = await _importer.ImportAsync(session, path, progress, CsvVaultImporter.DefaultBatchSize, cancellation.Token);
   if (generation != _generation || !_unlocked()) return;

   ProgressPercent = 100;
   ShowRejections(report);
   foreach (var duplicate in report.Duplicates)
   {
    var item = new ImportConflictItem(duplicate.RecordNumber, duplicate.Host, duplicate.Username);
    item.PropertyChanged += (_, _) => NotifyCommands();
    Conflicts.Add(item);
   }
   Changed(nameof(HasConflicts));
   Imported = report.Imported;
   SkippedDuplicates = report.SkippedDuplicates;
   TotalInFile = report.Processed;
   RejectedCount = report.Rejected;
   CarriedTotp = report.CarriedTotp;
   ResultSucceeded = !report.Cancelled;
   Outcome = report.Cancelled ? ImportOutcome.Cancelled : ImportOutcome.Completed;
   ResultSummary = Describe(report);
   NotifyResultPresentation();
   _status(ResultSummary);
   await _reloadEntries();
  }
  catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
  {
   // A limpeza/bloqueio invalida a geração; nesse caso, não voltar a preencher a página já
   // limpa. Se a operação ainda pertence à página ativa, comunicar o cancelamento explicitamente.
   if (generation == _generation && _unlocked())
   {
    Outcome = ImportOutcome.Cancelled;
    ResultSucceeded = false;
    ResultSummary = "Importação cancelada. Nenhuma palavra-passe foi importada.";
    NotifyResultPresentation();
    _status(ResultSummary);
   }
  }
   catch (OperationCanceledException) when (generation != _generation) { }
   catch (VaultLockedException) when (generation != _generation) { }
   catch (VaultLockedException) when (generation == _generation) { await _lock(); }
   catch (InvalidDataException ex) when (generation == _generation && _unlocked())
  {
   // Safe to surface: by construction these messages name record numbers and limits only.
   LoadError = ex.Message; Outcome = ImportOutcome.Failed; _status("Não foi possível importar este ficheiro.");
  }
   catch (Exception ex) when (generation == _generation && _unlocked() && (ex is IOException or UnauthorizedAccessException))
  {
   LoadError = "Não foi possível ler o ficheiro. Confirma que ainda existe e que não está aberto noutra aplicação.";
   Outcome = ImportOutcome.Failed;
   _status(LoadError);
  }
   catch (VaultFormatException) when (generation == _generation && _unlocked())
  {
   LoadError = "A importação foi interrompida por uma linha que o cofre não aceita.";
   Outcome = ImportOutcome.Failed;
   _status(LoadError);
  }
   catch (Exception) when (generation == _generation && _unlocked())
  {
   Outcome = ImportOutcome.Failed;
   // Last resort. Anything that escapes here reaches AsyncRelayCommand, which swallows
   // every exception, and the user is left pressing a button that does nothing and says
   // nothing. A sanitised message is the minimum; it names no path and no field value.
   LoadError = "A importação falhou por uma razão inesperada. Nada foi escrito no cofre.";
   _status(LoadError);
  }
  finally
  {
    if (ReferenceEquals(_cancellation, cancellation)) _cancellation = null;
   if (generation == _generation) { IsImporting = false; ProgressText = ""; }
   EndBusy();
   if (generation == _generation && _unlocked()) SettleStepAfterImport();
  }
 }

 private async Task<bool> ConfirmResolveAsync()
 {
  if (!_unlocked()) { _status("Desbloqueia o cofre antes de aplicar."); return false; }
  var chosen = Conflicts.Count(item => item.IsSelected);
  if (chosen == 0) { _status("Escolhe primeiro que linhas queres."); return false; }
  if (_path is null || !File.Exists(_path))
  {
   LoadError = "O ficheiro já não está onde estava. Escolhe-o outra vez para poderes aplicar estas palavras-passe.";
   _status(LoadError);
   return false;
  }
  try
  {
   var confirmed = await _dialogs.ConfirmAsync(
    $"Vais atualizar {chosen} palavra(s)-passe com a que está em “{SelectedFileName}”. " +
    "A palavra-passe que lá está agora perde-se. Continuar?",
    confirmLabel: "Substituir");
   if (!confirmed) _status("Nada foi alterado.");
   return confirmed;
  }
  catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException or ObjectDisposedException)
  {
   LoadError = "Não foi possível mostrar a confirmação.";
   _status(LoadError);
   return false;
  }
 }

 /// <summary>
 /// Relê do ficheiro só as linhas escolhidas. As passwords não ficaram em memória desde a
 /// importação à espera desta decisão: é essa a razão de haver uma segunda passagem.
 /// </summary>
 private async Task ResolveConflictsAsync()
 {
  if (!_unlocked()) { _status("O cofre foi bloqueado. Desbloqueia-o e tenta outra vez."); return; }
  if (!BeginBusy()) { _status("Há outra operação em curso. Tenta daqui a um instante."); return; }
  var generation = ++_generation;
  var path = _path;
  using var cancellation = new CancellationTokenSource();
  _cancellation = cancellation;
  try
  {
   var session = _session();
   if (session is null || path is null) { LoadError = "O cofre não está aberto."; _status(LoadError); return; }
   var chosen = Conflicts.Where(item => item.IsSelected).Select(item => item.RecordNumber).ToHashSet();

   var result = await _importer.ApplyChosenRowsAsync(session, path, chosen, cancellation.Token);
   if (generation != _generation || !_unlocked()) return;

   var unresolved = result.MissingRecordNumbers ?? new HashSet<int>();
   foreach (var item in Conflicts.Where(item => item.IsSelected && !unresolved.Contains(item.RecordNumber)).ToArray()) Conflicts.Remove(item);
   Changed(nameof(HasConflicts));
   NotifyResultPresentation();
   ResultSummary = Describe(result);
   _status(ResultSummary);
   await _reloadEntries();
  }
   catch (OperationCanceledException) when (generation != _generation) { }
   catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
   {
    if (generation == _generation && _unlocked())
    {
     LoadError = "Aplicação cancelada. As alterações já guardadas no cofre foram preservadas.";
     _status("Aplicação de palavras-passe cancelada.");
    }
   }
   catch (VaultLockedException) when (generation != _generation) { }
   catch (VaultLockedException) when (generation == _generation) { await _lock(); }
   catch (InvalidDataException ex) when (generation == _generation && _unlocked()) { LoadError = ex.Message; _status(LoadError); }
   catch (Exception ex) when (generation == _generation && _unlocked() && (ex is IOException or UnauthorizedAccessException))
  {
   LoadError = "Não foi possível ler o ficheiro. Confirma que ainda existe e que não está aberto noutra aplicação.";
   _status(LoadError);
  }
   catch (Exception) when (generation == _generation && _unlocked())
  {
   LoadError = "Não foi possível aplicar estas palavras-passe. O cofre não ficou a meio.";
   _status(LoadError);
  }
  finally
  {
    if (ReferenceEquals(_cancellation, cancellation)) _cancellation = null;
   EndBusy();
  }
 }

 private static string Describe(ImportConflictResolution result)
 {
  var parts = new List<string> { $"Substituídas {result.Applied}" };
  if (result.Unchanged > 0) parts.Add($"{result.Unchanged} já tinham a mesma palavra-passe");
  if (result.Missing > 0) parts.Add($"{result.Missing} não foram encontradas");
  return string.Join(", ", parts) + ".";
 }


 private void ShowRejections(ImportReport report)
 {
  foreach (var rejection in report.Rejections.Take(MaximumListedRejections))
   Rejections.Add(rejection.Reason switch
   {
    ImportRejectionReason.EmptyName => $"Linha {rejection.RecordNumber}: sem nome, URL ou utilizador que permitisse identificá-la.",
    ImportRejectionReason.NotALogin => $"Linha {rejection.RecordNumber}: não é um início de sessão (nota, cartão ou identidade); não foi importada.",
    _ => $"Linha {rejection.RecordNumber}: {EntriesWorkspaceViewModel.DescribeLimit(new LoginEntryLimitViolation(rejection.Field!.Value, rejection.Limit, rejection.Actual))}"
   });
  if (report.Rejections.Count > MaximumListedRejections)
   Rejections.Add($"e mais {report.Rejections.Count - MaximumListedRejections} linhas.");
  Changed(nameof(HasRejections));
 }

 private static string Describe(ImportReport report)
 {
  if (report.Cancelled) return $"Importação cancelada. {ImportedBeforeCancelling(report.Imported)}";
  var parts = new List<string> { $"importadas {report.Imported}" };
  if (report.SkippedDuplicates > 0) parts.Add($"saltadas {report.SkippedDuplicates} duplicadas");
  if (report.Rejected > 0) parts.Add($"{report.Rejected} linhas ignoradas");
  if (report.CarriedTotp > 0) parts.Add($"{report.CarriedTotp} com TOTP guardado nas notas");
  var summary = string.Join(", ", parts);
  return $"{char.ToUpperInvariant(summary[0])}{summary[1..]}";
 }

 /// <summary>O que ficou no cofre antes de cancelar, dito com o número real.</summary>
 internal static string ImportedBeforeCancelling(int imported) => imported switch
 {
  0 => "Nenhuma palavra-passe foi importada.",
  1 => "Foi importada 1 palavra-passe antes do cancelamento.",
  _ => $"Foram importadas {imported} palavras-passe antes do cancelamento."
 };

 private bool BeginBusy() { if (!_unlocked() || Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false; Changed(nameof(IsBusy)); NotifyCommands(); return true; }
 private void EndBusy() { Interlocked.Exchange(ref _busy, 0); Changed(nameof(IsBusy)); NotifyCommands(); }
 private void NotifyCommands() { ChooseFileCommand.NotifyCanExecuteChanged(); ImportCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged(); ResolveConflictsCommand.NotifyCanExecuteChanged(); NotifyStepCommands(); Changed(nameof(SelectedConflictCount)); Changed(nameof(ResolveLabel)); }

 public void Clear()
 {
   _cancellation?.Cancel();
   ++_generation;
  _path = null; SelectedFileName = null; ClearResult();
  IsImporting = false; ProgressPercent = 0; ProgressText = "";
  IsRejectionsExpanded = false; Step = ImportStep.Origin; Source = ImportSource.Google;
  NotifyCommands();
 }
}
