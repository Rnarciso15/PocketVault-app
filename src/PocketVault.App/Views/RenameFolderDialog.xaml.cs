// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

/// <summary>
/// Pede o nome novo de uma pasta. Guardar só fica ativo com um nome que não esteja vazio e seja
/// diferente do atual; o limite é o do campo «Pasta» de uma entrada.
/// </summary>
/// <remarks>
/// Só pergunta. Mudar o nome continua a ser o comando de sempre, que valida outra vez e reescreve
/// as entradas uma a uma.
/// </remarks>
public partial class RenameFolderDialog : Wpf.Ui.Controls.FluentWindow
{
    private readonly string _current;

    public RenameFolderDialog(string currentName, int entryCount)
    {
        InitializeComponent();
        _current = currentName;
        NameBox.MaxLength = LoginEntryLimits.Category;
        NameBox.Text = currentName;
        Note.Text = entryCount == 1
            ? Loc.Get("RenameFolder_APalavraPasseDestaPasta")
            : Loc.Get("RenameFolder_As0PalavrasPasseDesta", entryCount);
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    /// <summary>O nome escrito, sem espaços à volta, ou null se a resposta foi cancelar.</summary>
    public string? NewName { get; private set; }

    private void NameBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        SaveButton.IsEnabled = name.Length > 0 && !string.Equals(name, _current, StringComparison.CurrentCulture);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveButton.IsEnabled) return;
        NewName = NameBox.Text.Trim();
        DialogResult = true;
    }
}
