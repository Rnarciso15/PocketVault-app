// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

public partial class AccountProfilePhotoView : System.Windows.Controls.UserControl
{
    public AccountProfilePhotoView() => InitializeComponent();

    private void View_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && DataContext is AccountProfilePhotoViewModel account)
            account.RefreshCommand.Execute(null);
    }
}
