// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

/// <summary>
/// A lista dos documentos que faltam, em dois papéis.
/// </summary>
/// <remarks>
/// <b>A decidir</b>, durante um restauro: `Cancelar` e `Restaurar parcialmente` como ações
/// separadas, e a segunda ainda passa por uma confirmação própria depois deste clique. Nunca há
/// recurso automático ao parcial — um restauro que se degrada sozinho é um restauro em que o
/// utilizador descobre a falta ao abrir um anexo, meses depois.
///
/// <b>A consultar</b>, depois do desbloqueio de um cofre marcado: a mesma lista, um botão de
/// fechar, e nenhuma forma de fazer o aviso desaparecer daqui.
/// </remarks>
public partial class MissingDocumentsDialog
{
    private MissingDocumentsDialog(IReadOnlyList<MissingDocument> missing, bool decide, string subheading)
    {
        InitializeComponent();
        Items.ItemsSource = missing;
        Heading.Text = missing.Count == 1 ? Loc.Get("MissingDocuments_Falta1Documento") : Loc.Get("MissingDocuments_Faltam0Documentos", missing.Count);
        Subheading.Text = subheading;

        CloseButton.Visibility = decide ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = decide ? Visibility.Visible : Visibility.Collapsed;
        PartialButton.Visibility = decide ? Visibility.Visible : Visibility.Collapsed;
        Title = decide ? Loc.Get("MissingDocuments_RestauroIncompleto") : Loc.Get("MissingDocuments_DocumentosEmFalta");
    }

    /// <summary>True se o utilizador escolheu explicitamente o restauro parcial.</summary>
    public bool WantsPartial { get; private set; }

    public static MissingDocumentsDialog ToDecide(IReadOnlyList<MissingDocument> missing) =>
        new(missing, decide: true, Loc.Get("MissingDocuments_EstesDocumentosNaoVemNeste"));

    public static MissingDocumentsDialog ToRead(IReadOnlyList<MissingDocument> missing, Guid backupId, DateTimeOffset restoredUtc) =>
        new(missing, decide: false,
            Loc.Get("MissingDocuments_RestauroDe0DdMM", restoredUtc.ToLocalTime(), backupId));

    private void Partial_Click(object sender, RoutedEventArgs e)
    {
        WantsPartial = true;
        Close();
    }
}
