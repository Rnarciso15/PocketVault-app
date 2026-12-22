// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FontFamily = System.Windows.Media.FontFamily;
using PrintDialog = System.Windows.Controls.PrintDialog;

namespace PocketVault.App.Presentation;

public enum RecoveryKitPrintOutcome { Printed, Cancelled, Failed }

public sealed record RecoveryKitPrintResult(RecoveryKitPrintOutcome Outcome, string? Message = null);

/// <summary>
/// Imprimir o kit é uma ação opcional e deliberada (ADR-0105, D-08). O documento é só texto, montado em memória: nada é gravado
/// em disco pelo PocketVault, não há PDF nem pré-visualização guardada e o clipboard não é usado. A fila de impressão do Windows
/// (e uma impressora partilhada ou na nuvem) fica fora do controlo da aplicação, e é por isso que o ecrã avisa antes.
/// </summary>
public interface IRecoveryKitPrinter
{
    Task<RecoveryKitPrintResult> PrintAsync(string document, CancellationToken cancellationToken = default);
}

/// <summary>Diálogo de impressão do Windows com um <see cref="FlowDocument"/> de texto simples.</summary>
public sealed class WpfRecoveryKitPrinter : IRecoveryKitPrinter
{
    public Task<RecoveryKitPrintResult> PrintAsync(string document, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(document);
        try
        {
            var dialog = new PrintDialog();
            NativeDialogLanguage.Apply();
            if (dialog.ShowDialog() != true) return Task.FromResult(new RecoveryKitPrintResult(RecoveryKitPrintOutcome.Cancelled));
            var flow = Build(document, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
            dialog.PrintDocument(((IDocumentPaginatorSource)flow).DocumentPaginator, "PocketVault");
            return Task.FromResult(new RecoveryKitPrintResult(RecoveryKitPrintOutcome.Printed));
        }
        catch (Exception ex) when (ex is System.Printing.PrintSystemException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return Task.FromResult(new RecoveryKitPrintResult(RecoveryKitPrintOutcome.Failed));
        }
    }

    internal static FlowDocument Build(string document, double width, double height)
    {
        var flow = new FlowDocument
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            PagePadding = new Thickness(48),
            PageWidth = width > 0 ? width : 793,
            PageHeight = height > 0 ? height : 1122,
            ColumnWidth = double.PositiveInfinity,
        };
        foreach (var line in document.Replace("\r\n", "\n").Split('\n'))
            flow.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0, 0, 0, 6) });
        return flow;
    }
}
