// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Localization;
namespace PocketVault.App.Views;

/// <summary>O aviso do texto em claro que sai do cofre, com as três saídas possíveis.</summary>
/// <remarks>
/// Não tem «não voltar a perguntar». É a única operação que materializa texto em claro sem
/// destino escolhido pelo utilizador, e uma caixa que a tornasse silenciosa apagaria
/// precisamente o que a torna aceitável.
/// </remarks>
public partial class OpenOutsideDialog : Wpf.Ui.Controls.FluentWindow
{
    public OpenOutsideDialog(string fileName)
    {
        InitializeComponent();
        Heading.Text = Loc.Get("OpenOutside_Abrir0ForaDoPocketVault", fileName);
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
    }

    public OpenOutsideDecision Decision { get; private set; } = OpenOutsideDecision.Cancel;

    private void Export_Click(object sender, System.Windows.RoutedEventArgs e) { Decision = OpenOutsideDecision.Export; DialogResult = true; }
    private void Open_Click(object sender, System.Windows.RoutedEventArgs e) { Decision = OpenOutsideDecision.Open; DialogResult = true; }
}
