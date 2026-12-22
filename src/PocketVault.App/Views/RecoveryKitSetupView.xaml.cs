// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using PocketVault.App.Localization;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

public partial class RecoveryKitSetupView : System.Windows.Controls.UserControl
{
    private Presentation.RecoveryKitViewModel? _viewModel;
    private bool _confirming;
    private int _shownStep;

    public RecoveryKitSetupView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is Presentation.RecoveryKitViewModel old) old.PropertyChanged -= OnViewModelChanged;
            _viewModel = e.NewValue as Presentation.RecoveryKitViewModel;
            if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelChanged;
            ClearPasswordBoxes();
            Refresh();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { ClearPasswordBoxes(); _shownStep = 0; return; }
            Dispatcher.BeginInvoke(new Action(() => CurrentPassword.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        };
    }

    private void CurrentPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null) _viewModel.Password = CurrentPassword.Password;
        Refresh();
    }

    private void ConfirmPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null) _viewModel.Password = ConfirmPassword.Password;
        Refresh();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Presentation.RecoveryKitViewModel.Password) && string.IsNullOrEmpty(_viewModel?.Password))
            ClearPasswordBoxes();
        if (e.PropertyName == nameof(Presentation.RecoveryKitViewModel.IsShowingCode))
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_viewModel?.IsShowingCode != true) { _confirming = false; CurrentPassword.Focus(); }
                Refresh();
            }), System.Windows.Threading.DispatcherPriority.Input);
        Dispatcher.BeginInvoke(new Action(Refresh));
    }

    private int Step => _viewModel?.IsShowingCode != true ? 1 : _confirming ? 3 : 2;

    private void Refresh()
    {
        if (_viewModel is null) return;
        var step = Step;
        StepLabel.Text = Loc.Get("RecoveryKit_Passo0De3", step);
        StepTitle.Text = step switch { 1 => Loc.Get("RecoveryKitSetup_CriaOKitDeRecuperacao2"), 2 => Loc.Get("RecoveryKit_GuardaOCodigo"), _ => Loc.Get("RecoveryKit_ConfirmaOCodigo") };
        Intro.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
        // Deslize lateral entre passos (220 ms, sentido conforme avançar/recuar); Refresh corre muitas vezes, só uma mudança real anima.
        if (step != _shownStep)
        {
            Choreography.StepIn(step == 1 ? Step1 : step == 2 ? Step2 : Step3, _shownStep, step);
            _shownStep = step;
        }
        NextButton.Content = step switch { 1 => Loc.Get("RecoveryKit_CriarCodigo"), 2 => Loc.Get("Import_Continuar"), _ => Loc.Get("RecoveryKit_AtivarKit") };
        System.Windows.Automation.AutomationProperties.SetName(NextButton, (string)NextButton.Content);
        NextButton.IsEnabled = step switch
        {
            1 => _viewModel.PrepareCommand.CanExecute(null),
            2 => true,
            _ => _viewModel.ConfirmCommand.CanExecute(null),
        };
        BackButton.Visibility = step == 1 ? Visibility.Collapsed : Visibility.Visible;
        var on = (System.Windows.Media.Brush)FindResource("Pv.Accent"); var off = (System.Windows.Media.Brush)FindResource("Pv.BorderStrong");
        Dot1.Fill = step >= 1 ? on : off; Dot2.Fill = step >= 2 ? on : off; Dot3.Fill = step >= 3 ? on : off;
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null) return;
        switch (Step)
        {
            case 1: await _viewModel.PrepareCommand.ExecuteAsync(null); break;
            case 2: _confirming = true; Refresh(); GroupBox1.Focus(); break;
            default: await _viewModel.ConfirmCommand.ExecuteAsync(null); break;
        }
        Refresh();
    }

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null) return;
        if (Step == 3) { _confirming = false; ConfirmPassword.Clear(); _viewModel.Password = ""; Refresh(); return; }
        if (_viewModel.CancelCommand.CanExecute(null)) await _viewModel.CancelCommand.ExecuteAsync(null);
        _confirming = false; Refresh();
    }

    private void ClearPasswordBoxes()
    {
        CurrentPassword.Clear(); ConfirmPassword.Clear();
    }
}
