// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Runtime.CompilerServices;
namespace PocketVault.App.Presentation;

/// <summary>
/// Raises <see cref="PropertyChanged"/> synchronously on the calling thread. Nothing here
/// marshals to the dispatcher, so every view model in this assembly must mutate its state
/// on the UI thread.
/// </summary>
/// <remarks>
/// UI-facing asynchronous operations preserve the dispatcher context before changing view
/// model state. It became load-bearing when the vault session
/// started running its callbacks on the thread pool: a delayed-loading timer that resumed
/// off the dispatcher could set a spinner flag after the operation's own finally had cleared
/// it, and WPF would apply the two out of order and strand the spinner. The
/// <see cref="System.Collections.ObjectModel.ObservableCollection{T}"/> properties these view
/// models expose throw on a cross-thread mutation, which is what makes a violation loud
/// rather than silent.
/// </remarks>
public abstract class ObservableViewModel : INotifyPropertyChanged
{
 public event PropertyChangedEventHandler? PropertyChanged;
 /// <summary>Avisa todas as ligações de que os textos mudaram (troca de idioma, ADR-0107).</summary>
 public void RefreshAll() => Changed(string.Empty);
 protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
 protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
 {
  if (EqualityComparer<T>.Default.Equals(field, value)) return false;
  field = value; Changed(name); return true;
 }
}
