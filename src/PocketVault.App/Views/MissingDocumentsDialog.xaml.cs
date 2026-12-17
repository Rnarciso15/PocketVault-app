// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.Core.Vaults;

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
        Heading.Text = missing.Count == 1 ? "Falta 1 documento" : $"Faltam {missing.Count} documentos";
        Subheading.Text = subheading;

        CloseButton.Visibility = decide ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = decide ? Visibility.Visible : Visibility.Collapsed;
        PartialButton.Visibility = decide ? Visibility.Visible : Visibility.Collapsed;
        Title = decide ? "Restauro incompleto" : "Documentos em falta";
    }

    /// <summary>True se o utilizador escolheu explicitamente o restauro parcial.</summary>
    public bool WantsPartial { get; private set; }

    public static MissingDocumentsDialog ToDecide(IReadOnlyList<MissingDocument> missing) =>
        new(missing, decide: true, "Estes documentos não vêm neste backup. O resto pode ser restaurado sem eles.");

    public static MissingDocumentsDialog ToRead(IReadOnlyList<MissingDocument> missing, Guid backupId, DateTimeOffset restoredUtc) =>
        new(missing, decide: false,
            $"Restauro de {restoredUtc.ToLocalTime():dd/MM/yyyy HH:mm}, do backup {backupId:N}. O aviso desaparece quando os ficheiros aparecerem ou os documentos forem apagados.");

    private void Partial_Click(object sender, RoutedEventArgs e)
    {
        WantsPartial = true;
        Close();
    }
}
