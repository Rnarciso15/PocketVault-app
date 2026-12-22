// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using PocketVault.App.Presentation;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

/// <summary>
/// Criar o kit de recuperação, num diálogo de três passos com o fundo da janela desfocado:
/// 1) password principal, 2) guardar o código, 3) confirmar e ativar. O estado e as validações
/// são os de <see cref="RecoveryKitViewModel"/>; o diálogo só decide o que mostrar em cada passo.
/// </summary>
/// <remarks>
/// A password só vive nos campos e no modelo; é limpa ao fechar. O código nunca vai para a
/// área de transferência: sai por ficheiro ou impressão e volta colado no passo 3 para provar a cópia.
/// </remarks>
public partial class RecoveryKitDialog : Wpf.Ui.Controls.FluentWindow
{
    private readonly RecoveryKitViewModel _kit;
    private bool _confirming;
    private int _shownStep;
    private UIElement? _blurred;

    public RecoveryKitDialog(RecoveryKitViewModel kit)
    {
        InitializeComponent();
        Presentation.ScreenCaptureProtection.Attach(this);
        _kit = kit;
        DataContext = kit;
        _kit.PropertyChanged += OnKitChanged;
        _kit.ConfirmCommand.CanExecuteChanged += (_, _) => Refresh();
        _kit.PrepareCommand.CanExecuteChanged += (_, _) => Refresh();
        Closed += OnClosed;
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
        Loaded += (_, _) => { BlurOwner(true); Refresh(); CurrentPassword.Focus(); };
        Refresh();
    }

    /// <summary>True quando o kit ficou ativo.</summary>
    public bool Activated { get; private set; }

    private int Step => !_kit.IsShowingCode ? 1 : _confirming ? 3 : 2;

    private void OnKitChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecoveryKitViewModel.Password) && string.IsNullOrEmpty(_kit.Password))
        { CurrentPassword.Clear(); ConfirmPassword.Clear(); }
        if (e.PropertyName == nameof(RecoveryKitViewModel.IsShowingCode))
        {
            if (!_kit.IsShowingCode) { _confirming = false; ConfirmationCodeInput.Text = ""; }
            Dispatcher.BeginInvoke(new Action(Refresh));
        }
        if (e.PropertyName == nameof(RecoveryKitViewModel.HasKit) && _kit.HasKit && IsLoaded)
        { Activated = true; Dispatcher.BeginInvoke(new Action(Close)); }
    }

    private void Refresh()
    {
        var step = Step;
        StepLabel.Text = Loc.Get("RecoveryKit_Passo0De3", step);
        StepTitle.Text = step switch { 1 => Loc.Get("RecoveryKit_EscreveAPalavraPasse"), 2 => Loc.Get("RecoveryKit_GuardaOCodigo"), _ => Loc.Get("RecoveryKit_ConfirmaOCodigo") };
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
            1 => _kit.PrepareCommand.CanExecute(null),
            2 => true,
            _ => _kit.ConfirmCommand.CanExecute(null),
        };
        BackButton.Content = step == 3 ? Loc.Get("Import_Voltar") : Loc.Get("Main_Cancelar");
        var on = (System.Windows.Media.Brush)FindResource("Pv.Accent"); var off = (System.Windows.Media.Brush)FindResource("Pv.BorderStrong");
        Dot1.Fill = step >= 1 ? on : off; Dot2.Fill = step >= 2 ? on : off; Dot3.Fill = step >= 3 ? on : off;
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        switch (Step)
        {
            case 1: await _kit.PrepareCommand.ExecuteAsync(null); break;
            case 2: _confirming = true; Refresh(); ConfirmationCodeInput.Focus(); break;
            default: await _kit.ConfirmCommand.ExecuteAsync(null); break;
        }
        Refresh();
    }

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Step == 3) { _confirming = false; ConfirmPassword.Clear(); _kit.Password = ""; Refresh(); return; }
        if (_kit.CancelCommand.CanExecute(null)) await _kit.CancelCommand.ExecuteAsync(null);
        Close();
    }

    private void CurrentPassword_Changed(object sender, RoutedEventArgs e) => _kit.Password = CurrentPassword.Password;
    private void ConfirmPassword_Changed(object sender, RoutedEventArgs e) => _kit.Password = ConfirmPassword.Password;

    private void OnClosed(object? sender, EventArgs e)
    {
        _kit.PropertyChanged -= OnKitChanged;
        CurrentPassword.Clear(); ConfirmPassword.Clear();
        // Fechar sem ativar descarta o código por ativar, tal como «Cancelar».
        if (!Activated && _kit.CancelCommand.CanExecute(null)) _ = _kit.CancelCommand.ExecuteAsync(null);
        _kit.Password = "";
        BlurOwner(false);
    }

    /// <summary>Desfoca o conteúdo da janela principal enquanto o passo a passo está aberto.</summary>
    private void BlurOwner(bool on)
    {
        if (on)
        {
            if (Owner?.Content is not UIElement content) return;
            _blurred = content;
            Transitions.BlurIn(content, 10);
        }
        else if (_blurred is not null) { _blurred.Effect = null; _blurred = null; }
    }
}
