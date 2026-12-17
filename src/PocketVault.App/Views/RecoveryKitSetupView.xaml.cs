// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;

namespace PocketVault.App.Views;

public partial class RecoveryKitSetupView : System.Windows.Controls.UserControl
{
    private Presentation.RecoveryKitViewModel? _viewModel;
    private bool _confirming;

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
            if (!IsVisible) { ClearPasswordBoxes(); return; }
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
        StepLabel.Text = $"Passo {step} de 3";
        StepTitle.Text = step switch { 1 => "Cria o kit de recuperação", 2 => "Guarda o código", _ => "Confirma o código" };
        Intro.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = step switch { 1 => "Criar código", 2 => "Continuar", _ => "Ativar kit" };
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
