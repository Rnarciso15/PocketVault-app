// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Application.Security;
namespace PocketVault.App.Presentation;
public sealed partial class SecurityViewModel : ObservableViewModel
{
 private readonly AutoLockController _autoLock;
 private readonly ISecuritySettingsStore _store;
 private readonly Action<string> _status;
 private int _minutes;
 private bool _minimize;
 private int _clipboardSeconds;
 private long _generation;
 public SecurityViewModel(AutoLockController autoLock, ISecuritySettingsStore store, AutoLockSettings initial, Action<string> status, IVaultTotpService? totp = null, Func<IVaultSession?>? session = null, IUiDialogService? dialogs = null)
 {
  _autoLock = autoLock; _store = store; _status = status; _minutes = initial.Minutes; _minimize = initial.LockOnMinimize; _clipboardSeconds = initial.ClipboardSeconds;
  _saved = initial;
  _totp = totp; _session = session ?? (() => null); _dialogs = dialogs;
  ApplyCommand = new AsyncRelayCommand((_, token) => ApplyAsync(token));
  StartEnrolmentCommand = new AsyncRelayCommand((_, token) => StartEnrolmentAsync(token), _ => CanStartEnrolment);
  ConfirmEnrolmentCommand = new AsyncRelayCommand((_, token) => ConfirmEnrolmentAsync(token), _ => IsEnrolling && ConfirmationCode.Length >= 6);
  ConfirmEnrolmentCommand.PropertyChanged += (_, args) =>
  {
   if (args.PropertyName != nameof(AsyncRelayCommand.IsExecuting)) return;
   Changed(nameof(CanStartEnrolment));
   StartEnrolmentCommand.NotifyCanExecuteChanged();
  };
  CancelEnrolmentCommand = new AsyncRelayCommand(_ => CancelEnrolmentAsync(), _ => IsEnrolling);
  DisableTotpCommand = new AsyncRelayCommand((_, token) => DisableTotpAsync(token), _ => IsTotpEnrolled, confirm: _ => ConfirmDisableTotpAsync());
 }
 private readonly IVaultTotpService? _totp;
 private readonly Func<IVaultSession?> _session;
 private TotpEnrolment? _pending;
 private bool _isEnrolled;
 private string _confirmationCode = "";
 private string? _totpMessage;

 /// <summary>
 /// Estado da inscrição TOTP. O segredo só existe em memória entre gerar e confirmar, e
 /// nunca é escrito antes de o telemóvel provar que já o tem.
 /// </summary>
 public bool IsTotpEnrolled { get => _isEnrolled; private set { Set(ref _isEnrolled, value); Changed(nameof(CanStartEnrolment)); Changed(nameof(TotpStateText)); Changed(nameof(TotpDescription)); NotifyTotpCommands(); } }
 public bool IsEnrolling => _pending is not null;
 public bool CanStartEnrolment => !_isEnrolled && !IsEnrolling && !ConfirmEnrolmentCommand.IsExecuting;
 public string? EnrolmentSecret => _pending?.SecretText;
 public string? EnrolmentUri => _pending?.Uri;
 public string ConfirmationCode { get => _confirmationCode; set { Set(ref _confirmationCode, value ?? ""); NotifyTotpCommands(); } }
 public string? TotpMessage { get => _totpMessage; private set { Set(ref _totpMessage, value); Changed(nameof(HasTotpMessage)); Changed(nameof(ShowTotpMessageOnPage)); } }
 public bool HasTotpMessage => !string.IsNullOrEmpty(_totpMessage);
 public bool IsTotpAvailable => _totp is not null;

 public AsyncRelayCommand StartEnrolmentCommand { get; }
 public AsyncRelayCommand ConfirmEnrolmentCommand { get; }
 public AsyncRelayCommand CancelEnrolmentCommand { get; }
 public AsyncRelayCommand DisableTotpCommand { get; }

 public async Task RefreshTotpAsync(CancellationToken cancellationToken = default)
 {
  var session = _session();
  if (_totp is null || session is null || !session.IsUnlocked) return;
  var generation = Volatile.Read(ref _generation);
  try
  {
   var enrolled = await _totp.IsEnrolledAsync(session, cancellationToken);
   if (IsCurrent(generation, session)) IsTotpEnrolled = enrolled;
  }
  catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !IsCurrent(generation, session)) { }
  catch (Exception ex) when (ex is VaultLockedException or VaultFormatException or InvalidOperationException or IOException) { }
 }

 private async Task StartEnrolmentAsync(CancellationToken cancellationToken)
 {
  var session = _session();
  if (_totp is null || session is null) return;
  var generation = Volatile.Read(ref _generation);
  try
  {
   var enrolment = await _totp.BeginEnrolmentAsync(session, cancellationToken);
   if (!IsCurrent(generation, session) || cancellationToken.IsCancellationRequested)
   {
    CryptographicOperations.ZeroMemory(enrolment.Secret);
    return;
   }
   DiscardPendingEnrolment();
   _pending = enrolment;
   ConfirmationCode = "";
   TotpMessage = null;
   NotifyEnrolment();
  }
  catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !IsCurrent(generation, session)) { }
  catch (Exception ex) when (ex is VaultLockedException or VaultFormatException or InvalidOperationException or IOException)
  {
   if (IsCurrent(generation, session)) TotpMessage = "Não foi possível preparar a inscrição.";
  }
 }

 private async Task ConfirmEnrolmentAsync(CancellationToken cancellationToken)
 {
  var session = _session();
  if (_totp is null || session is null || _pending is null) return;
  var generation = Volatile.Read(ref _generation);
  var pending = _pending;
  var code = ConfirmationCode;
  // A inscrição pendente pertence à interface e pode ser apagada em lock/close enquanto o
  // store ainda está à espera de I/O. A confirmação usa uma cópia própria até ficar quiescente.
  var confirmation = new TotpEnrolment(pending.Secret, pending.SecretText, pending.Uri, pending.Parameters);
  try
  {
   // Guardar só depois de o código provar que o telemóvel tem mesmo o segredo. Ao contrário,
   // um segredo mal copiado tranca o utilizador fora do próprio cofre.
   if (!await _totp.ConfirmEnrolmentAsync(session, confirmation, code, cancellationToken))
   {
    if (!IsCurrent(generation, session)) return;
    TotpMessage = "Código errado ou fora do tempo. Confirma a hora do telemóvel e tenta o próximo.";
    return;
   }
   if (!IsCurrent(generation, session))
   {
    await ReconcileEnrollmentAfterInvalidationAsync(session);
    return;
   }
   DiscardPendingEnrolment(); ConfirmationCode = ""; IsTotpEnrolled = true; NotifyEnrolment();
   TotpMessage = null;
   _status("✓ Código do telemóvel ativado");
  }
  catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !IsCurrent(generation, session))
  {
   await ReconcileEnrollmentAfterInvalidationAsync(session);
  }
  catch (VaultFormatException ex) { if (IsCurrent(generation, session)) TotpMessage = ex.Message; }
  catch (Exception ex) when (ex is VaultLockedException or InvalidOperationException or IOException) { if (IsCurrent(generation, session)) TotpMessage = "Não foi possível guardar a inscrição."; }
  finally { CryptographicOperations.ZeroMemory(confirmation.Secret); }
 }

 private Task CancelEnrolmentAsync()
 {
  // A inscrição pendente deixa de ser apresentada e o comando ativo é cancelado. Se a gravação
  // já tiver sido confirmada pelo store, o estado será relido quando a operação terminar.
  Interlocked.Increment(ref _generation);
  ConfirmEnrolmentCommand.Cancel();
  DiscardPendingEnrolment(); ConfirmationCode = ""; TotpMessage = null; NotifyEnrolment();
  return Task.CompletedTask;
 }

 private async Task ReconcileEnrollmentAfterInvalidationAsync(IVaultSession session)
 {
  if (_totp is null || !ReferenceEquals(_session(), session) || !session.IsUnlocked) return;
  try
  {
   var enrolled = await _totp.IsEnrolledAsync(session, CancellationToken.None);
   if (ReferenceEquals(_session(), session) && session.IsUnlocked) IsTotpEnrolled = enrolled;
  }
  catch (Exception exception) when (exception is VaultLockedException or VaultFormatException or InvalidOperationException or IOException) { }
 }

 private async Task DisableTotpAsync(CancellationToken cancellationToken)
 {
  var session = _session();
  if (_totp is null || session is null) return;
  var generation = Volatile.Read(ref _generation);
  try
  {
   await _totp.DisableAsync(session, cancellationToken);
   if (!IsCurrent(generation, session)) return;
   IsTotpEnrolled = false; TotpMessage = null; _status("Código do telemóvel desativado");
  }
  catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || !IsCurrent(generation, session)) { }
  catch (Exception ex) when (ex is VaultLockedException or VaultFormatException or InvalidOperationException or IOException) { if (IsCurrent(generation, session)) TotpMessage = "Não foi possível desativar."; }
 }

 /// <summary>Remove imediatamente o estado TOTP associado à sessão que está a terminar.</summary>
 public void Clear()
 {
  Interlocked.Increment(ref _generation);
  CancelPendingSettingsSave();
  StartEnrolmentCommand.Cancel();
  ConfirmEnrolmentCommand.Cancel();
  DisableTotpCommand.Cancel();
  DiscardPendingEnrolment();
  ConfirmationCode = "";
  TotpMessage = null;
  IsTotpEnrolled = false;
  NotifyEnrolment();
 }

 private void DiscardPendingEnrolment()
 {
  if (_pending is null) return;
  CryptographicOperations.ZeroMemory(_pending.Secret);
  _pending = null;
  NotifyEnrolment();
 }

 private bool IsCurrent(long generation, IVaultSession session) =>
  generation == Volatile.Read(ref _generation) && ReferenceEquals(_session(), session) && session.IsUnlocked;

 private void NotifyEnrolment()
 {
  foreach (var name in new[] { nameof(IsEnrolling), nameof(CanStartEnrolment), nameof(EnrolmentSecret), nameof(EnrolmentUri), nameof(ShowTotpMessageOnPage) }) Changed(name);
  NotifyTotpCommands();
 }

 private void NotifyTotpCommands()
 {
  StartEnrolmentCommand.NotifyCanExecuteChanged();
  ConfirmEnrolmentCommand.NotifyCanExecuteChanged();
  CancelEnrolmentCommand.NotifyCanExecuteChanged();
  DisableTotpCommand.NotifyCanExecuteChanged();
 }

 public IReadOnlyList<int> AllowedMinutes { get; } = [1, 5, 15, 30];
 public int RevealDurationSeconds => 15;
 public IReadOnlyList<int> AllowedClipboardSeconds { get; } = AutoLockSettings.ApprovedClipboardSeconds;
 public int ClipboardClearAfterSeconds { get => _clipboardSeconds; set { if (Set(ref _clipboardSeconds, value)) Changed(nameof(ClipboardDescription)); } }
 public string ClipboardDescription => $"As palavras-passe copiadas são removidas da área de transferência após {ClipboardClearAfterSeconds} segundos.";
 public int Minutes { get => _minutes; set => Set(ref _minutes, value); }
 public bool LockOnMinimize { get => _minimize; set => Set(ref _minimize, value); }
 public AsyncRelayCommand ApplyCommand { get; }
 /// <summary>
 /// Adota as definições guardadas dentro do cofre. Só há como as ler depois do desbloqueio,
 /// portanto a aplicação arranca nos valores por omissão e corrige-se aqui.
 /// </summary>
 public async Task ReloadFromVaultAsync()
 {
  var session = _session();
  if (session is null || !session.IsUnlocked) return;
  var generation = Volatile.Read(ref _generation);
  CancelPendingSettingsSave();
  if (_applying is { } pending)
  {
   try { await pending; }
   catch (OperationCanceledException) { }
  }
  if (generation != Volatile.Read(ref _generation) || !ReferenceEquals(_session(), session) || !session.IsUnlocked) return;
  try
  {
   var settings = await _store.LoadAsync();
   if (generation != Volatile.Read(ref _generation) || !ReferenceEquals(_session(), session) || !session.IsUnlocked) return;
   settings.Validate();
   Minutes = settings.Minutes;
   LockOnMinimize = settings.LockOnMinimize;
   ClipboardClearAfterSeconds = settings.ClipboardSeconds;
   _autoLock.Configure(settings);
   _saved = settings;
   NotifySelections();
  }
  catch (Exception ex) when (ex is VaultLockedException or VaultFormatException or ArgumentOutOfRangeException or IOException or UnauthorizedAccessException) { }
 }

 public async Task ApplyAsync(CancellationToken cancellationToken = default) =>
  await TryApplyAsync(cancellationToken, Volatile.Read(ref _generation));

 public Task<bool> SaveCurrentSettingsAsync(CancellationToken cancellationToken = default) =>
  TryApplyAsync(cancellationToken, Volatile.Read(ref _generation));

 private async Task<bool> TryApplyAsync(CancellationToken cancellationToken = default, long? generation = null)
 {
  var expectedGeneration = generation ?? Volatile.Read(ref _generation);
  try
  {
   cancellationToken.ThrowIfCancellationRequested();
   var settings = new AutoLockSettings(Minutes, LockOnMinimize, ClipboardClearAfterSeconds);
   settings.Validate();
   await _store.SaveAsync(settings, cancellationToken);
   cancellationToken.ThrowIfCancellationRequested();
   if (expectedGeneration != Volatile.Read(ref _generation)) return false;
   _autoLock.Configure(settings); _saved = settings; _status("✓ Definições de bloqueio guardadas"); return true;
  }
  catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
  catch (ArgumentOutOfRangeException ex) { if (IsSettingsSaveCurrent(expectedGeneration, cancellationToken)) _status(ex.ParamName == nameof(AutoLockSettings.ClipboardSeconds) ? "Escolhe 10, 20, 30, 60 ou 120 segundos para a área de transferência." : "Escolhe 1, 5, 15 ou 30 minutos."); }
  catch (VaultLockedException) { if (IsSettingsSaveCurrent(expectedGeneration, cancellationToken)) _status("Desbloqueia o cofre para guardar as definições."); }
  catch (Exception ex) when (ex is VaultFormatException or IOException or UnauthorizedAccessException) { if (IsSettingsSaveCurrent(expectedGeneration, cancellationToken)) _status("Não foi possível guardar as definições."); }
  return false;
 }
}
