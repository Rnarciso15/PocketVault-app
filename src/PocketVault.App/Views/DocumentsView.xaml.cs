// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

/// <summary>
/// A página dos documentos. O código aqui trata só da largura da lista, que muda com a janela.
/// </summary>
/// <remarks>
/// O menu de ações rápidas dos cartões saiu com eles: a lista escolhe um documento e as ações
/// estão todas à direita, uma vez só. Era uma segunda interface para manter em sincronia.
/// </remarks>
public partial class DocumentsView : System.Windows.Controls.UserControl
{
    public DocumentsView()
    {
        InitializeComponent();
        DependencyPropertyDescriptor.FromProperty(WindowLayout.IsCompactProperty, typeof(DocumentsView)).AddValueChanged(this, (_, _) => UpdateLayoutMode());
        UpdateLayoutMode();
    }

    /// <summary>A lista mede 380 px, e 290 na janela compacta, como no protótipo.</summary>
    private void UpdateLayoutMode() => ListColumn.Width = new GridLength(WindowLayout.GetIsCompact(this) ? 290 : 380);

    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }
}
