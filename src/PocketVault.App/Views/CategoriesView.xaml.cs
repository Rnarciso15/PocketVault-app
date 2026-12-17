// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PocketVault.App.Presentation;

using ContextMenu = System.Windows.Controls.ContextMenu;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Point = System.Windows.Point;

namespace PocketVault.App.Views;

/// <summary>
/// A página Pastas. O código trata só do que é da árvore visual: que linha foi clicada, as teclas
/// que a abrem ou lhe mudam o nome, e onde abrir o menu.
/// </summary>
public partial class CategoriesView : System.Windows.Controls.UserControl
{
    public CategoriesView() => InitializeComponent();

    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }

    private EntriesWorkspaceViewModel? Workspace => DataContext as EntriesWorkspaceViewModel;

    /// <summary>Clicar numa linha abre a pasta. Os botões da linha tratam o próprio clique antes de chegar aqui.</summary>
    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || sender is not ListBoxItem { DataContext: FolderRowItem row }) return;
        Open(row);
    }

    /// <summary>
    /// Enter abre e F2 muda o nome, como no Explorador. O menu abre com a tecla de menu ou
    /// Shift+F10, que o WPF já trata; as setas continuam a ser do ListBox.
    /// </summary>
    private void Row_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is ButtonBase || sender is not ListBoxItem { DataContext: FolderRowItem row }) return;
        if (e.Key == Key.Enter) { e.Handled = true; Open(row); }
        else if (e.Key == Key.F2 && row.CanRename) { e.Handled = true; Rename(row); }
    }

    /// <summary>O botão «mais» abre o menu da linha alinhado pela direita, por baixo do botão.</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || ItemsControl.ContainerFromElement(FolderList, button) is not ListBoxItem { ContextMenu: ContextMenu menu }) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, _) => [new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 4), PopupPrimaryAxis.Horizontal)];
        void Reset(object? _, RoutedEventArgs __)
        {
            menu.Closed -= Reset;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.ClearValue(ContextMenu.CustomPopupPlacementCallbackProperty);
        }
        menu.Closed += Reset;
        menu.IsOpen = true;
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderRowItem row) Open(row);
    }

    private void MenuRename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderRowItem { CanRename: true } row) Rename(row);
    }

    private void Open(FolderRowItem row) => ((ICommand?)Workspace?.OpenCategoryCommand)?.Execute(row);

    private void Rename(FolderRowItem row) => ((ICommand?)Workspace?.RenameFolderCommand)?.Execute(row);
}
