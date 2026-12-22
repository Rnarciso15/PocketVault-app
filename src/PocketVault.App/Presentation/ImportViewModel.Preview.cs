// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.IO;
using PocketVault.App.Localization;
using PocketVault.Core.Import;
using PocketVault.Core.Vaults;
namespace PocketVault.App.Presentation;

/// <summary>Que linhas mostra a pré-visualização.</summary>
public enum ImportPreviewFilter { All, New, Duplicate, Invalid }

/// <summary>Uma linha da pré-visualização para a lista: nome, utilizador e site (ou o motivo, se inválida). Nunca a password.</summary>
public sealed class ImportPreviewItem(ImportPreviewRow row)
{
    public int RecordNumber { get; } = row.RecordNumber;
    public ImportPreviewStatus Status { get; } = row.Status;
    public string Name { get; } = row.Status == ImportPreviewStatus.Invalid ? Loc.Get("ImportPreview_LinhaN", row.RecordNumber) : row.Name;
    public string Username { get; } = row.Username;
    public string Host { get; } = row.Host;
    public string StatusLabel { get; } = Loc.Get(row.Status switch { ImportPreviewStatus.New => "ImportPreview_Nova", ImportPreviewStatus.Duplicate => "ImportPreview_Duplicada", _ => "ImportPreview_Invalida" });

    /// <summary>Nas inválidas, o motivo ocupa o lugar do site.</summary>
    public string Detail { get; } = row.Rejection is null ? row.Host : ImportViewModel.DescribeRejection(row.Rejection);

    public string AccessibleName { get; } = row.Status == ImportPreviewStatus.Invalid
        ? Loc.Get("ImportPreview_AccInvalida", row.RecordNumber, row.Rejection is null ? "" : ImportViewModel.DescribeRejection(row.Rejection))
        : Loc.Get("ImportPreview_AccLinha", row.RecordNumber, row.Status == ImportPreviewStatus.New ? Loc.Get("ImportPreview_Nova") : Loc.Get("ImportPreview_Duplicada"), row.Name, string.IsNullOrEmpty(row.Username) ? "—" : row.Username, string.IsNullOrEmpty(row.Host) ? "—" : row.Host);
}

/// <summary>
/// Pré-visualização das linhas no passo Confirmar. Só lê: não abre transação de escrita, não cria backup (esse continua a
/// ser feito pela importação, depois de o utilizador confirmar) e a lista nunca tem passwords.
/// </summary>
public sealed partial class ImportViewModel
{
 private const int PreviewPageSize = 100;
 private CancellationTokenSource? _previewCancellation;
 private ImportPreview? _preview;
 private IReadOnlyList<ImportPreviewRow> _previewRows = [];
 private bool _isPreviewing;
 private string? _previewError;
 private int _previewShown = PreviewPageSize;
 private ImportPreviewFilter _previewFilter = ImportPreviewFilter.All;

 /// <summary>As linhas visíveis (filtro aplicado, de 100 em 100); a lista é virtualizada.</summary>
 public ObservableCollection<ImportPreviewItem> PreviewRows { get; } = [];

 /// <summary>A tarefa da última pré-visualização; os testes esperam por ela.</summary>
 internal Task PreviewTask { get; private set; } = Task.CompletedTask;

 public bool IsPreviewing { get => _isPreviewing; private set { if (Set(ref _isPreviewing, value)) Changed(nameof(HasPreviewResult)); } }
 public string? PreviewError { get => _previewError; private set { if (Set(ref _previewError, value)) Changed(nameof(HasPreviewError)); } }
 public bool HasPreviewError => !string.IsNullOrEmpty(PreviewError);
 public bool HasPreviewResult => _preview is not null && !IsPreviewing;
 public int PreviewNewCount => _preview?.NewCount ?? 0;
 public int PreviewDuplicateCount => _preview?.DuplicateCount ?? 0;
 public int PreviewInvalidCount => _preview?.InvalidCount ?? 0;
 public string PreviewSummary => _preview is null ? "" : Loc.Get("ImportPreview_Resumo", PreviewNewCount, PreviewDuplicateCount, PreviewInvalidCount);
 public string NewFilterLabel => Loc.Get("ImportPreview_FiltroNovas", PreviewNewCount);
 public string DuplicateFilterLabel => Loc.Get("ImportPreview_FiltroDuplicadas", PreviewDuplicateCount);
 public string InvalidFilterLabel => Loc.Get("ImportPreview_FiltroInvalidas", PreviewInvalidCount);
 public string AllFilterLabel => Loc.Get("ImportPreview_FiltroTodas", PreviewNewCount + PreviewDuplicateCount + PreviewInvalidCount);

 public bool IsAllFilter { get => _previewFilter == ImportPreviewFilter.All; set { if (value) SetPreviewFilter(ImportPreviewFilter.All); } }
 public bool IsNewFilter { get => _previewFilter == ImportPreviewFilter.New; set { if (value) SetPreviewFilter(ImportPreviewFilter.New); } }
 public bool IsDuplicateFilter { get => _previewFilter == ImportPreviewFilter.Duplicate; set { if (value) SetPreviewFilter(ImportPreviewFilter.Duplicate); } }
 public bool IsInvalidFilter { get => _previewFilter == ImportPreviewFilter.Invalid; set { if (value) SetPreviewFilter(ImportPreviewFilter.Invalid); } }

 private IEnumerable<ImportPreviewRow> FilteredPreviewRows => _previewFilter switch
 {
  ImportPreviewFilter.New => _previewRows.Where(row => row.Status == ImportPreviewStatus.New),
  ImportPreviewFilter.Duplicate => _previewRows.Where(row => row.Status == ImportPreviewStatus.Duplicate),
  ImportPreviewFilter.Invalid => _previewRows.Where(row => row.Status == ImportPreviewStatus.Invalid),
  _ => _previewRows
 };

 private int FilteredTotal => _previewFilter switch
 {
  ImportPreviewFilter.New => PreviewNewCount,
  ImportPreviewFilter.Duplicate => PreviewDuplicateCount,
  ImportPreviewFilter.Invalid => PreviewInvalidCount,
  _ => PreviewNewCount + PreviewDuplicateCount + PreviewInvalidCount
 };

 /// <summary>Há mais linhas guardadas do que as mostradas: «Mostrar mais».</summary>
 public bool CanShowMorePreview => FilteredPreviewRows.Count() > PreviewRows.Count;

 /// <summary>Linhas que a lista não guarda (acima do limite por estado): as contagens continuam exatas.</summary>
 public bool HasPreviewTruncation => _preview?.Truncated == true;
 public string PreviewListNote => !HasPreviewTruncation ? "" : Loc.Get("ImportPreview_Limite", ImportRowsStored, FilteredTotal);
 private int ImportRowsStored => FilteredPreviewRows.Count();

 public RelayCommand ShowMorePreviewCommand { get; private set; } = null!;

 private void InitializePreview()
 {
  ShowMorePreviewCommand = new RelayCommand(_ => { _previewShown += PreviewPageSize; RebuildPreviewRows(); }, _ => CanShowMorePreview);
 }

 private void SetPreviewFilter(ImportPreviewFilter filter)
 {
  if (_previewFilter == filter) return;
  _previewFilter = filter;
  _previewShown = PreviewPageSize;
  RebuildPreviewRows();
  foreach (var name in new[] { nameof(IsAllFilter), nameof(IsNewFilter), nameof(IsDuplicateFilter), nameof(IsInvalidFilter) }) Changed(name);
 }

 private void RebuildPreviewRows()
 {
  PreviewRows.Clear();
  foreach (var row in FilteredPreviewRows.Take(_previewShown)) PreviewRows.Add(new ImportPreviewItem(row));
  Changed(nameof(CanShowMorePreview)); Changed(nameof(PreviewListNote));
  ShowMorePreviewCommand?.NotifyCanExecuteChanged();
 }

 /// <summary>Lê o ficheiro escolhido e prepara a pré-visualização. Falhas ficam no próprio bloco: é a importação que recusa o ficheiro.</summary>
 private void StartPreview()
 {
  CancelPreview();
  var session = _session();
  var path = _path;
  if (session is null || path is null || !_unlocked()) return;
  var cancellation = new CancellationTokenSource();
  _previewCancellation = cancellation;
  IsPreviewing = true;
  PreviewTask = RunPreviewAsync(session, path, cancellation);
 }

 private async Task RunPreviewAsync(IVaultSession session, string path, CancellationTokenSource cancellation)
 {
  try
  {
   var preview = await Task.Run(() => _importer.PreviewAsync(session, path, cancellationToken: cancellation.Token), cancellation.Token);
   if (cancellation.IsCancellationRequested || !ReferenceEquals(_previewCancellation, cancellation) || !_unlocked()) return;
   _preview = preview;
   _previewRows = preview.Rows;
   _previewShown = PreviewPageSize;
   RebuildPreviewRows();
   NotifyPreview();
  }
  catch (OperationCanceledException) { }
  catch (VaultLockedException) { }
  catch (Exception ex) when (ReferenceEquals(_previewCancellation, cancellation) && _unlocked())
  {
   // As mensagens destes erros nomeiam só números de registo e limites; os outros ficam genéricos (sem caminho nem valores).
   PreviewError = ex is InvalidDataException ? Loc.Tr(ex.Message) : Loc.Get("ImportPreview_Falhou");
  }
  finally
  {
   if (ReferenceEquals(_previewCancellation, cancellation)) { _previewCancellation = null; IsPreviewing = false; }
   cancellation.Dispose();
  }
 }

 private void CancelPreview()
 {
  var running = _previewCancellation;
  _previewCancellation = null;
  try { running?.Cancel(); } catch (ObjectDisposedException) { }
  IsPreviewing = false;
 }

 private void ClearPreview()
 {
  CancelPreview();
  _preview = null; _previewRows = []; _previewShown = PreviewPageSize; _previewFilter = ImportPreviewFilter.All;
  PreviewError = null;
  PreviewRows.Clear();
  NotifyPreview();
  foreach (var name in new[] { nameof(IsAllFilter), nameof(IsNewFilter), nameof(IsDuplicateFilter), nameof(IsInvalidFilter) }) Changed(name);
 }

 private void NotifyPreview()
 {
  foreach (var name in new[] { nameof(HasPreviewResult), nameof(PreviewNewCount), nameof(PreviewDuplicateCount), nameof(PreviewInvalidCount), nameof(PreviewSummary),
                               nameof(NewFilterLabel), nameof(DuplicateFilterLabel), nameof(InvalidFilterLabel), nameof(AllFilterLabel), nameof(HasPreviewTruncation), nameof(CanShowMorePreview), nameof(PreviewListNote) })
   Changed(name);
  ShowMorePreviewCommand?.NotifyCanExecuteChanged();
 }

 internal static string DescribeRejection(ImportRowRejection rejection) => rejection.Reason switch
 {
  ImportRejectionReason.EmptyName => Loc.Get("Import_Linha0SemNomeURL", rejection.RecordNumber),
  ImportRejectionReason.NotALogin => Loc.Get("Import_Linha0NaoEUm", rejection.RecordNumber),
  _ => Loc.Get("Import_Linha01", rejection.RecordNumber, EntriesWorkspaceViewModel.DescribeLimit(new LoginEntryLimitViolation(rejection.Field!.Value, rejection.Limit, rejection.Actual)))
 };
}
