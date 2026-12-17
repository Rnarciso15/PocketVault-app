// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

public partial class SharingView : System.Windows.Controls.UserControl
{
    public SharingView() => InitializeComponent();

    private void View_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && DataContext is SharingViewModel sharing)
            sharing.RefreshCommand.Execute(null);
    }
}
