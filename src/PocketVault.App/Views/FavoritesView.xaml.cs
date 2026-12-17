// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using PocketVault.App.Presentation;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBoxItem = System.Windows.Controls.ListBoxItem;

namespace PocketVault.App.Views;

public partial class FavoritesView : System.Windows.Controls.UserControl
{
    private FavoritesViewModel? _favorites;

    public FavoritesView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is FavoritesViewModel old) old.PropertyChanged -= OnFavoritesChanged;
            _favorites = e.NewValue as FavoritesViewModel;
            if (_favorites is not null) _favorites.PropertyChanged += OnFavoritesChanged;
            UpdateLayoutMode();
        };
        DependencyPropertyDescriptor.FromProperty(WindowLayout.IsCompactProperty, typeof(FavoritesView)).AddValueChanged(this, (_, _) => UpdateLayoutMode());
        DependencyPropertyDescriptor.FromProperty(WindowLayout.IsShortProperty, typeof(FavoritesView)).AddValueChanged(this, (_, _) => UpdateLayoutMode());
    }

    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }

    private void OnFavoritesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FavoritesViewModel.HasSelection)) UpdateLayoutMode();
    }

    /// <summary>
    /// Lista larga ou lista com detalhe. Larguras e margens do protótipo: 40/28 px à volta da lista
    /// larga; lista de 320 px (256 compacta) com 20/14 px; detalhe com 44/24 px.
    /// </summary>
    private void UpdateLayoutMode()
    {
        var detail = _favorites?.HasSelection == true;
        var compact = WindowLayout.GetIsCompact(this);
        var top = WindowLayout.GetIsShort(this) ? 4 : 12;

        ListColumn.Width = detail ? new GridLength(compact ? 256 : 320) : new GridLength(1, GridUnitType.Star);
        DividerColumn.Width = new GridLength(detail ? 1 : 0);
        DetailColumn.Width = detail ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        var listSide = detail ? (compact ? 14 : 20) : (compact ? 28 : 40);
        ListPane.Margin = new Thickness(listSide, top, listSide, 0);
        var detailSide = compact ? 24 : 44;
        DetailPane.Margin = new Thickness(detailSide, top, detailSide, 24);
    }

    /// <summary>Clicar numa linha abre a entrada. Os botões de copiar tratam o próprio clique antes de chegar aqui.</summary>
    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || sender is not ListBoxItem { DataContext: FavoriteCardItem item }) return;
        Open(item);
    }

    /// <summary>Enter abre a entrada focada; as setas continuam a ser do ListBox.</summary>
    private void Row_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || sender is not ListBoxItem { DataContext: FavoriteCardItem item }) return;
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        e.Handled = true;
        Open(item);
    }

    private void Open(FavoriteCardItem item) => _favorites?.SelectCommand.Execute(item);
}
