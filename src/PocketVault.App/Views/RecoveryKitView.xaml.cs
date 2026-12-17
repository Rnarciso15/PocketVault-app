// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;

namespace PocketVault.App.Views;

/// <summary>
/// Definições › Segurança › Kit de recuperação: estado, verificação do código guardado e o botão que abre o
/// passo a passo (<see cref="RecoveryKitDialog"/>).
/// </summary>
public partial class RecoveryKitView : System.Windows.Controls.UserControl
{
    public RecoveryKitView() => InitializeComponent();

    private void CreateKit_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not Presentation.RecoveryKitViewModel kit) return;
        new RecoveryKitDialog(kit) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
