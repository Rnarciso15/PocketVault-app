// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Views;

/// <summary>
/// Themed replacement for the native message box on destructive actions. Cancel is the
/// default button, so Enter or Escape never destroys anything by accident.
/// </summary>
public partial class ConfirmDialog : Wpf.Ui.Controls.FluentWindow
{
    public ConfirmDialog(string message, string heading, string confirmLabel)
    {
        InitializeComponent();
        Heading.Text = heading;
        Message.Text = message;
        ConfirmButton.Content = confirmLabel;
        System.Windows.Automation.AutomationProperties.SetName(ConfirmButton, confirmLabel);
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
        Loaded += (_, _) => CancelButton.Focus();
    }

    public bool Confirmed { get; private set; }

    private void Confirm_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        Confirmed = true;
        DialogResult = true;
    }
}
