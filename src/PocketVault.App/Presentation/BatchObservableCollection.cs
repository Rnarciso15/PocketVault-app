// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace PocketVault.App.Presentation;

/// <summary>
/// Uma <see cref="ObservableCollection{T}"/> que publica uma lista inteira com uma só
/// notificação.
/// </summary>
/// <remarks>
/// O filtro do acesso rápido reconstrói a lista a cada mudança, e o painel de cartões não
/// virtualiza: com N inserções, o <c>ItemsControl</c> criava o cartão e remedia o painel
/// inteiro N vezes. Com centenas de entradas isso bloqueia a thread da interface o tempo
/// suficiente para se ver. Um único <c>Reset</c> continua a obrigar o WPF a reconstruir os
/// contentores, mas uma vez em vez de N.
/// </remarks>
public sealed class BatchObservableCollection<T> : ObservableCollection<T>
{
    public void Reset(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
