// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PocketVault.App.Presentation;

// O projeto também referencia WinForms, por isso estes nomes existem duas vezes.
// Os apelidos escolhem o WPF uma vez, em vez de qualificar cada ocorrência.
using Brush = System.Windows.Media.Brush;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace PocketVault.App.Views;

/// <summary>
/// A página Importar. O código trata do que é da árvore visual: largar um ficheiro na zona, e levar
/// o foco para o passo novo quando se muda de passo.
/// </summary>
public partial class ImportView : UserControl
{
    private ImportViewModel? _model;

    public ImportView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ImportViewModel old) old.PropertyChanged -= OnModelChanged;
            _model = e.NewValue as ImportViewModel;
            if (_model is not null) _model.PropertyChanged += OnModelChanged;
        };
    }

    /// <summary>
    /// Mudar de passo esconde os controlos onde estava o foco. Sem isto, quem usa o teclado ficava
    /// sem foco nenhum e tinha de voltar a percorrer a página desde o início.
    /// </summary>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Importação concluída: o visto do cabeçalho do resultado desenha-se (sem movimento aparece já desenhado).
        if (e.PropertyName == nameof(ImportViewModel.Step) && _model is { Step: ImportStep.Result })
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (_model is { Step: ImportStep.Result, ResultSucceeded: true }) Choreography.DrawCheck(ResultCheck);
            }));
        if (e.PropertyName != nameof(ImportViewModel.Step) || _model is null || !IsKeyboardFocusWithin) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FocusCurrentStep));
    }

    /// <summary>O primeiro sítio útil de cada passo.</summary>
    internal void FocusCurrentStep()
    {
        if (_model is null) return;
        switch (_model.Step)
        {
            case ImportStep.Origin: (_model.IsKeePassSource ? KeePassSource : _model.IsBitwardenSource ? BitwardenSource : _model.IsAppleSource ? AppleSource : GoogleSource).Focus(); break;
            case ImportStep.File: ChooseFileButton.Focus(); break;
            case ImportStep.Confirm: ImportButton.Focus(); break;
            case ImportStep.Result: ResultStep.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); break;
        }
    }

    /// <summary>
    /// Um só ficheiro CSV. O realce só acende quando o que vem por cima é aceitável, para o
    /// cursor não prometer uma largada que a seguir seria recusada.
    /// </summary>
    private static bool CanAccept(DragEventArgs e)
        => e.Data.GetDataPresent(DataFormats.FileDrop)
           && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths
           && paths[0].EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

    private void OnDropZoneDragEnter(object sender, DragEventArgs e) => Highlight(CanAccept(e));

    private void OnDropZoneDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanAccept(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDropZoneDragLeave(object sender, DragEventArgs e) => Highlight(false);

    private void OnDropZoneDrop(object sender, DragEventArgs e)
    {
        Highlight(false);
        e.Handled = true;
        // Recusas de conteúdo pertencem ao view model: é ele que tem onde as dizer. A vista
        // reencaminha mesmo o que não passa em CanAccept, para o utilizador saber porquê.
        _model?.AcceptDroppedFiles(e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null);
    }

    private void OnDropZoneClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsInsideButton(source)) return;
        var command = _model?.ChooseFileCommand;
        if (command is not null && command.CanExecute(null)) command.Execute(null);
    }

    /// <summary>O botão lá dentro já trata o próprio clique; a zona não o repete.</summary>
    private bool IsInsideButton(DependencyObject source)
    {
        for (var node = source; node is not null && !ReferenceEquals(node, DropZone); node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is System.Windows.Controls.Primitives.ButtonBase) return true;
        return false;
    }

    private void Highlight(bool active)
        => DropZoneOutline.Stroke = (Brush)FindResource(active ? "Pv.Accent" : "Pv.BorderStrong");
}
