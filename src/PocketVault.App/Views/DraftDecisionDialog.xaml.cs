// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Views;
public partial class DraftDecisionDialog : Wpf.Ui.Controls.FluentWindow
{
    public DraftDecision Decision { get; private set; } = DraftDecision.Cancel;
    public DraftDecisionDialog()
    {
        InitializeComponent();
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
    }
    private void Discard_Click(object sender, System.Windows.RoutedEventArgs e) { Decision = DraftDecision.Discard; DialogResult = true; }
    private void Save_Click(object sender, System.Windows.RoutedEventArgs e) { Decision = DraftDecision.Save; DialogResult = true; }
}
