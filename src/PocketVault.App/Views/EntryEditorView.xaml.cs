// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using System.Windows;
namespace PocketVault.App.Views;
public partial class EntryEditorView : System.Windows.Controls.UserControl
{
 private EntriesWorkspaceViewModel? _shell;
 private bool _clearing;
 public EntryEditorView()
 {
  InitializeComponent();
  IsVisibleChanged += (_, _) => { if (!IsVisible) ClearPassword(); };
  Loaded += (_, _) => Attach();
  Unloaded += (_, _) => { Detach(); ClearPassword(); };
  DataContextChanged += (_, _) => { Detach(); Attach(); };
 }

 /// <summary>O foco entra no nome quando o editor abre; o botão de fechar vem antes na árvore, mas não é por onde se começa.</summary>
 public bool FocusFirstField() => NameBox.Focus();

 private void Attach()
 {
  if (_shell is not null || DataContext is not EntriesWorkspaceViewModel shell) return;
  _shell = shell; shell.EditorChanged += ClearFromEvent; shell.Locked += ClearFromEvent; shell.PasswordGenerated += SetGeneratedPassword;
 }
 private void Detach()
 {
  if (_shell is null) return;
  _shell.EditorChanged -= ClearFromEvent; _shell.Locked -= ClearFromEvent; _shell.PasswordGenerated -= SetGeneratedPassword; _shell = null;
 }
 private void ClearFromEvent(object? sender, EventArgs e) => Dispatcher.Invoke(ClearPassword);
 private void SetGeneratedPassword(string password) => Dispatcher.Invoke(() =>
 {
  _clearing = true;
  try { EntryPasswordBox.SetPassword(password); }
  finally { _clearing = false; }
 });
 private void ClearPassword() { _clearing = true; try { EntryPasswordBox.Clear(); } finally { _clearing = false; } }
 private void Password_Changed(object sender, RoutedEventArgs e)
 {
  if (!_clearing && DataContext is EntriesWorkspaceViewModel shell) shell.CaptureDraftPassword(EntryPasswordBox.Password);
 }
}
