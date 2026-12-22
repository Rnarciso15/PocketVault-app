// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Windows;
using System.IO;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>A pergunta que um computador novo recebe uma vez, e a forma de a desfazer.</summary>
/// <remarks>
/// Nada acontece em silêncio: o convite só aparece se este computador nunca respondeu e recusar não escreve nada, salvo
/// «não perguntar outra vez». A reparação é a exceção deliberada: corre ao arranque, mas só onde já existe uma decisão
/// de integrar, para nunca criar a integração que ninguém pediu.
/// </remarks>
public sealed class WindowsIntegrationViewModel : ObservableViewModel
{
 private readonly IWindowsIntegration _integration;
 private readonly Action<string>? _status;
 private IntegrationStatus _current;
 private bool _dismissedForSession;
 private bool _desktopShortcut;
 private bool _persistedDesktopShortcut;
 private bool _startupShortcut;
 private bool _persistedStartupShortcut;
 private bool _shortcutToggleBlocked;
 private Task _integrationUpdates = Task.CompletedTask;
 private long _integrationGeneration;
 private bool _busy;
 private string? _message;

 public WindowsIntegrationViewModel(IWindowsIntegration integration, Action<string>? status = null, IUiDialogService? dialogs = null)
 {
  _integration = integration;
  _status = status;
  _dialogs = dialogs;
  _current = Inspect();
  _desktopShortcut = _integration.ReadState()?.DesktopShortcut is not null;
  _persistedDesktopShortcut = _desktopShortcut;
  _startupShortcut = _integration.ReadState()?.StartupShortcut is not null;
  _persistedStartupShortcut = _startupShortcut;
  IntegrateCommand = new AsyncRelayCommand(_ => IntegrateAsync(), _ => !IsBusy);
  // A remoção apaga por nome conhecido além do que criou, portanto pode levar um
  // PocketVault.lnk feito à mão. Quem carrega tem de saber isso antes, não depois.
  RemoveCommand = new AsyncRelayCommand(_ => RemoveAsync(), _ => !IsBusy && IsIntegrated, confirm: _ => ConfirmRemovalAsync());
  DismissCommand = new AsyncRelayCommand(_ => { _dismissedForSession = true; NotifyAll(); return Task.CompletedTask; });
  NeverAskCommand = new AsyncRelayCommand(_ => NeverAskAsync(), _ => !IsBusy);
 }

 private readonly IUiDialogService? _dialogs;

 private Task<bool> ConfirmRemovalAsync() => _dialogs is null
  ? Task.FromResult(true)
  : _dialogs.ConfirmAsync(
    Loc.Get("sIntegration_VaoSerApagadosOAtalho"),
    Loc.Get("sIntegration_RemoverIntegracaoDesteComputador"), Loc.Get("AccountProfilePhoto_Remover"));

 public AsyncRelayCommand IntegrateCommand { get; }
 public AsyncRelayCommand RemoveCommand { get; }
 public AsyncRelayCommand DismissCommand { get; }
 public AsyncRelayCommand NeverAskCommand { get; }

 /// <summary>O convite. Uma vez por computador, e só enquanto ninguém respondeu.</summary>
 public bool ShowOffer => _current.Decision == IntegrationDecision.NotConfigured && !_dismissedForSession && !IsBusy;

 public bool IsIntegrated => _current.IsIntegrated;
 public bool CanChangeDesktopShortcut => IsIntegrated && !_shortcutToggleBlocked;
 public bool CanChangeStartupShortcut => IsIntegrated && !_shortcutToggleBlocked;
 public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) NotifyAll(); } }

 /// <summary>Marcada só quando o utilizador a marcou. Mudá-la aplica logo, incluindo apagar o atalho.</summary>
 public bool DesktopShortcut
 {
  get => _desktopShortcut;
  set
  {
   if (!Set(ref _desktopShortcut, value) || !IsIntegrated) return;
   if (_shortcutToggleBlocked)
   {
    _desktopShortcut = _persistedDesktopShortcut;
    Changed(nameof(DesktopShortcut));
    return;
   }
   var generation = ++_integrationGeneration;
   IsBusy = true;
   _integrationUpdates = ApplySettingsAfterAsync(_integrationUpdates, _desktopShortcut, _startupShortcut, generation);
  }
 }

 public bool StartupShortcut
 {
  get => _startupShortcut;
  set
  {
   if (!Set(ref _startupShortcut, value) || !IsIntegrated) return;
   if (_shortcutToggleBlocked)
   {
    _startupShortcut = _persistedStartupShortcut;
    Changed(nameof(StartupShortcut));
    return;
   }
   var generation = ++_integrationGeneration;
   IsBusy = true;
   _integrationUpdates = ApplySettingsAfterAsync(_integrationUpdates, _desktopShortcut, _startupShortcut, generation);
  }
 }

 public string? Message { get => _message; private set { if (Set(ref _message, value)) Changed(nameof(HasMessage)); } }
 public bool HasMessage => !string.IsNullOrWhiteSpace(_message);

 /// <summary>A resposta curta. «Recusado» e «nunca perguntado» são a mesma coisa para quem olha (nada do PocketVault neste computador).</summary>
 public string StateBadge => IsIntegrated ? Loc.Get("sIntegration_IntegradoNesteComputador") : Loc.Get("Settings_NaoIntegrado");

 /// <summary>O que este computador tem, em vez de um sim/não sem contexto.</summary>
 public string StateText => _current.Decision switch
 {
  IntegrationDecision.UpToDate or IntegrationDecision.NeedsRepair =>
   Loc.Get("sIntegration_Integrated", Loc.Get(_integration.ReadState()?.DesktopShortcut is not null ? "sIntegration_ShortcutsBoth" : "sIntegration_ShortcutsStart"), Loc.Get(_integration.ReadState()?.StartupShortcut is not null ? "sIntegration_WithStartup" : "sIntegration_NoStartup")),
  IntegrationDecision.Declined => Loc.Get("sIntegration_RecusadoNesteComputadorNadaFoi"),
  _ => Loc.Get("sIntegration_NaoIntegradoOPocketVaultNao")
 };

 public string ActionCaption => IsIntegrated ? Loc.Get("sIntegration_RepararAgora") : Loc.Get("Main_IntegrarComOWindowsNeste");

 /// <summary>Repara sozinha uma integração que já existe (p. ex. a pen mudou de letra), e nunca cria uma que não exista.</summary>
 public async Task RepairIfNeededAsync(CancellationToken cancellationToken = default)
 {
  if (_current.Decision != IntegrationDecision.NeedsRepair) return;
  SetShortcutToggleBlocked(true);
  IsBusy = true;
  try
  {
   var outcome = await _integration.RepairAsync(cancellationToken);
   _current = Inspect();
   if (outcome.Succeeded) _status?.Invoke(Loc.Get("sIntegration_AtalhoDoWindowsAtualizadoPara"));
   NotifyAll();
  }
  finally { IsBusy = false; SetShortcutToggleBlocked(false); }
 }

 private Task IntegrateAsync() => ApplyAsync(_desktopShortcut, _startupShortcut);

 private async Task ApplyAsync(bool desktopShortcut, bool startupShortcut)
 {
  SetShortcutToggleBlocked(true);
  IsBusy = true;
  try
  {
   var outcome = await _integration.ApplyAsync(new IntegrationRequest(desktopShortcut, startupShortcut));
   Message = Loc.Tr(outcome.Message);
   if (outcome.Succeeded)
   {
    _persistedDesktopShortcut = desktopShortcut;
    _persistedStartupShortcut = startupShortcut;
    _status?.Invoke(Loc.Tr(outcome.Message));
   }
   _current = Inspect();
  }
  finally { IsBusy = false; SetShortcutToggleBlocked(false); }
 }

 private async Task ApplySettingsAfterAsync(Task previous, bool desktopShortcut, bool startupShortcut, long generation)
 {
  await previous;
  try
  {
   var outcome = await _integration.ApplyAsync(new IntegrationRequest(desktopShortcut, startupShortcut));
   if (generation != _integrationGeneration) return;
   if (outcome.Succeeded)
   {
    _persistedDesktopShortcut = desktopShortcut;
    _persistedStartupShortcut = startupShortcut;
   }
   Message = Loc.Tr(outcome.Message);
   if (outcome.Succeeded) _status?.Invoke(Loc.Tr(outcome.Message));
   _current = Inspect();
  }
  catch (Exception)
  {
   if (generation == _integrationGeneration)
    Message = Loc.Get("sIntegration_NaoFoiPossivelAtualizarA");
  }
  finally
  {
   if (generation == _integrationGeneration) IsBusy = false;
  }
 }

 private async Task RemoveAsync()
 {
  SetShortcutToggleBlocked(true);
  IsBusy = true;
  try
  {
   var outcome = await _integration.RemoveAsync();
   Message = Loc.Tr(outcome.Message);
   if (outcome.Succeeded) _status?.Invoke(Loc.Tr(outcome.Message));
   _desktopShortcut = false;
   _persistedDesktopShortcut = false;
   _startupShortcut = false;
   _persistedStartupShortcut = false;
   // Removida deixa de existir estado, logo o convite voltaria a aparecer. Não deve: quem
   // acabou de remover não quer a pergunta outra vez no mesmo arranque.
   _dismissedForSession = true;
   _current = Inspect();
  }
  finally { IsBusy = false; SetShortcutToggleBlocked(false); }
 }

 private async Task NeverAskAsync()
 {
  SetShortcutToggleBlocked(true);
  IsBusy = true;
  try
  {
   var outcome = await _integration.DeclineAsync();
   Message = Loc.Tr(outcome.Message);
   _current = Inspect();
  }
  finally { IsBusy = false; SetShortcutToggleBlocked(false); }
 }

 private void SetShortcutToggleBlocked(bool blocked)
 {
  if (_shortcutToggleBlocked == blocked) return;
  _shortcutToggleBlocked = blocked;
  Changed(nameof(CanChangeDesktopShortcut));
  Changed(nameof(CanChangeStartupShortcut));
  Changed(nameof(DesktopShortcut));
  Changed(nameof(StartupShortcut));
 }

 private IntegrationStatus Inspect()
 {
  try { return _integration.Inspect(); }
  catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
  {
   return new IntegrationStatus(IntegrationDecision.Declined);
  }
 }

 private void NotifyAll()
 {
  foreach (var name in new[] { nameof(ShowOffer), nameof(IsIntegrated), nameof(CanChangeDesktopShortcut), nameof(CanChangeStartupShortcut), nameof(StateBadge), nameof(StateText), nameof(ActionCaption), nameof(DesktopShortcut), nameof(StartupShortcut) })
   Changed(name);
  IntegrateCommand.NotifyCanExecuteChanged();
  RemoveCommand.NotifyCanExecuteChanged();
  NeverAskCommand.NotifyCanExecuteChanged();
 }
}
