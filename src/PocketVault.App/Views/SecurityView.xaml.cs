// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;

namespace PocketVault.App.Views;

/// <summary>
/// Definições › Segurança. Alterar a password e ativar a verificação em dois passos abrem os
/// respetivos diálogos; o resto são ligações ao <see cref="Presentation.SecurityViewModel"/>.
/// </summary>
public partial class SecurityView : System.Windows.Controls.UserControl
{
    public SecurityView() => InitializeComponent();

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel { IsUnlocked: true } shell) return;
        new ChangeMasterPasswordDialog(shell) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void EnableTotp_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel { IsUnlocked: true } shell || !shell.Security.CanStartEnrolment) return;
        new TotpEnrolmentDialog(shell) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
