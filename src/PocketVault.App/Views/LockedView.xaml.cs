// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using PocketVault.App.Localization;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

public partial class LockedView : System.Windows.Controls.UserControl
{
    /// <summary>O código passou e o cofre está a abrir: contornos e botão a verde por um instante.</summary>
    public static readonly DependencyProperty SecondFactorAcceptedProperty = DependencyProperty.Register(
        nameof(SecondFactorAccepted), typeof(bool), typeof(LockedView), new PropertyMetadata(false));

    public static readonly DependencyProperty ConfirmIconProperty = DependencyProperty.Register(
        nameof(ConfirmIcon), typeof(Geometry), typeof(LockedView), new PropertyMetadata(null));

    public AsyncRelayCommand SubmitCommand { get; }
    private ShellViewModel? _shell;
    private bool _clearing;
    private bool _choosingLanguage;
    private readonly LogoBreath _breath;

    public LockedView()
    {
        SubmitCommand = new AsyncRelayCommand(_ => SubmitAsync(), _ => DataContext is ShellViewModel);
        InitializeComponent();
        // O logótipo «respira» enquanto o ecrã está à vista; parado (e sem relógio) ao sair, ao descarregar e com movimento reduzido.
        _breath = new LogoBreath(LoginLogo);
        Loaded += (_, _) => { if (IsVisible) _breath.Start(); };
        Unloaded += (_, _) => _breath.Stop();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ShellViewModel old) Detach(old);
            if (e.NewValue is ShellViewModel current) Attach(current);
            SubmitCommand.NotifyCanExecuteChanged();
        };
        IsVisibleChanged += (_, _) =>
        {
            ClearPasswords();
            if (!IsVisible) { _breath.Stop(); return; }
            if (IsLoaded) _breath.Start();
            SecondFactorAccepted = false;
            UpdateSecondFactorMessage();
            FocusFirstField();
        };
    }

    /// <summary>Foco por teclado no primeiro controlo útil: o cartão do idioma atual no primeiro ecrã, a password nos restantes.</summary>
    private void FocusFirstField()
    {
        if (DataContext is ShellViewModel { ShowLanguageStep: true }) (Loc.Language == AppLanguage.English ? LanguageCardEn : LanguageCardPt).Focus();
        else Master.FocusPassword();
    }

    /// <summary>
    /// Escolher o idioma: o cartão sobe 4 px com mola leve e ganha contorno, e só depois se avança (o mesmo comando de antes). Sem
    /// movimento avança de imediato. Um segundo clique durante a subida não faz nada.
    /// </summary>
    private void LanguageCard_Click(object sender, RoutedEventArgs e)
    {
        if (_choosingLanguage || sender is not System.Windows.Controls.Button { Tag: string code } button || _shell is not { } shell) return;
        _choosingLanguage = true;
        var frame = (System.Windows.Controls.Border)button.Parent;
        frame.BorderBrush = (Brush)FindResource("Pv.Accent");
        Choreography.PickCard(frame, () =>
        {
            try { shell.ChooseLanguageCommand.Execute(code); }
            finally
            {
                // O passo já avançou; repõe o cartão para um regresso ao ecrã o encontrar assente.
                frame.BorderBrush = System.Windows.Media.Brushes.Transparent;
                Choreography.ResetPick(frame);
                _choosingLanguage = false;
            }
        });
    }

    /// <summary>O logótipo está a «respirar» (há um relógio a correr). Para os testes: só verdadeiro com o ecrã à vista e com movimento.</summary>
    internal bool IsLogoBreathing => _breath.IsRunning;

    public bool SecondFactorAccepted { get => (bool)GetValue(SecondFactorAcceptedProperty); set => SetValue(SecondFactorAcceptedProperty, value); }
    public Geometry? ConfirmIcon { get => (Geometry?)GetValue(ConfirmIconProperty); set => SetValue(ConfirmIconProperty, value); }

    private void Attach(ShellViewModel shell)
    {
        _shell = shell;
        shell.PropertyChanged += OnShellPropertyChanged;
        shell.SubmitSecondFactorCommand.PropertyChanged += OnSecondFactorCommandChanged;
        shell.RecoveryKit.PropertyChanged += OnRecoveryKitPropertyChanged;
    }

    private void Detach(ShellViewModel shell)
    {
        shell.PropertyChanged -= OnShellPropertyChanged;
        shell.SubmitSecondFactorCommand.PropertyChanged -= OnSecondFactorCommandChanged;
        shell.RecoveryKit.PropertyChanged -= OnRecoveryKitPropertyChanged;
        if (ReferenceEquals(_shell, shell)) _shell = null;
    }

    /// <summary>Drives the code cells from state the view model already publishes; nothing here participates in authentication. The green state plays alongside the unlock transition once <c>IsUnlocked</c> is true.</summary>
    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ShellViewModel shell) return;
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.ShowLanguageStep):
                if (IsVisible) Dispatcher.BeginInvoke(new Action(FocusFirstField));
                break;
            case nameof(ShellViewModel.SecondFactorError):
                if (shell.HasSecondFactorError) SecondFactorDigits.PlayRejection();
                UpdateSecondFactorMessage();
                break;
            case nameof(ShellViewModel.IsUnlocked) when shell.IsUnlocked && SecondFactorDigits.IsVisible:
                SecondFactorAccepted = true;
                ConfirmCodeContent.Text = Loc.Get("Locked_Confirmado");
                ConfirmIcon = (Geometry)FindResource("PvIcon.Check");
                UpdateSecondFactorMessage();
                SecondFactorDigits.PlayAcceptance(() => { });
                break;
            case nameof(ShellViewModel.IsAwaitingSecondFactor):
                SecondFactorAccepted = false;
                ConfirmCodeContent.Text = Loc.Get("Confirm_Confirmar");
                ConfirmIcon = null;
                UpdateSecondFactorMessage();
                break;
        }
    }

    private void OnSecondFactorCommandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AsyncRelayCommand.IsBusyVisible)) UpdateSecondFactorMessage();
    }

    private void OnRecoveryKitPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Presentation.RecoveryKitViewModel.NewPassword)
            or nameof(Presentation.RecoveryKitViewModel.NewPasswordConfirmation))
        {
            if (string.IsNullOrEmpty(_shell?.RecoveryKit.NewPassword)) RecoveryNewPassword.Clear();
            if (string.IsNullOrEmpty(_shell?.RecoveryKit.NewPasswordConfirmation)) RecoveryNewPasswordConfirmation.Clear();
        }
    }

    /// <summary>A linha por baixo das células: dica, a verificar, erro ou confirmado.</summary>
    private void UpdateSecondFactorMessage()
    {
        var shell = _shell;
        if (SecondFactorAccepted) Show(Loc.Get("Locked_CodigoConfirmado"), "Pv.Success", "PvIcon.Check");
        else if (shell?.HasSecondFactorError == true) Show(shell.SecondFactorError!, "Pv.Danger", "PvIcon.Alert");
        else if (shell?.SubmitSecondFactorCommand.IsBusyVisible == true) Show(Loc.Get("Locked_AConfirmarOCodigo"), "Pv.Text3", null);
        else Show(Loc.Get("Locked_PodesColarOCodigo"), "Pv.Text3", null);

        void Show(string text, string brush, string? icon)
        {
            MessageText.Text = text;
            MessageText.Foreground = (Brush)FindResource(brush);
            MessageIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
            if (icon is null) return;
            MessageIcon.Data = (Geometry)FindResource(icon);
            MessageIcon.Foreground = (Brush)FindResource(brush);
            MessageIcon.StrokeThickness = icon == "PvIcon.Check" ? 2 : 1.6;
        }
    }

    private async Task SubmitAsync()
    {
        if (DataContext is not ShellViewModel shell) return;
        var outcome = UnlockOutcome.Ignored;
        try { outcome = await shell.UnlockOrCreateAsync(Master.Password, Confirmation.Password); }
        finally
        {
            // A password that was never tried against the vault is not spent, and wiping it
            // only forces the user to retype a long master password over a typo. Anything
            // that reached the crypto -- or succeeded -- is cleared.
            _clearing = true;
            try
            {
                if (outcome == UnlockOutcome.ConfirmationMismatch) Confirmation.Clear();
                else { Master.Clear(); Confirmation.Clear(); }
            }
            finally { _clearing = false; }
            if (IsVisible && !shell.IsAwaitingSecondFactor)
            {
                if (outcome == UnlockOutcome.ConfirmationMismatch) Confirmation.FocusPassword();
                else Master.FocusPassword();
            }
        }
    }

    private void ClearPasswords()
    {
        _clearing = true;
        try { Master.Clear(); Confirmation.Clear(); }
        finally { _clearing = false; }
    }

    /// <summary>Escrever outra vez tira a mensagem do campo; limpar por código não conta.</summary>
    private void Password_Changed(object sender, RoutedEventArgs e)
    {
        if (!_clearing) _shell?.ClearUnlockFeedback();
    }

    private void Password_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SubmitCommand.CanExecute(null)) { e.Handled = true; SubmitCommand.Execute(null); }
    }

    /// <summary>Enter confirma o código, como confirma a password no primeiro passo.</summary>
    private void SecondFactor_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not ShellViewModel shell) return;
        if (!shell.SubmitSecondFactorCommand.CanExecute(null)) return;
        e.Handled = true;
        shell.SubmitSecondFactorCommand.Execute(null);
    }

    /// <summary>
    /// Ao sexto dígito, escrito ou colado, o código é submetido uma vez. É o mesmo comando do botão
    /// e do Enter; o comando só aceita uma execução de cada vez e só com seis dígitos.
    /// </summary>
    private void SecondFactor_Completed(object? sender, EventArgs e)
    {
        if (DataContext is not ShellViewModel shell || !shell.SubmitSecondFactorCommand.CanExecute(null)) return;
        shell.SubmitSecondFactorCommand.Execute(null);
    }

    private void StartRecovery_Click(object sender, RoutedEventArgs e) => _shell?.StartVaultRecovery();
    private void CancelRecovery_Click(object sender, RoutedEventArgs e) => _shell?.CancelVaultRecovery();
    private void RecoveryPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (_shell is not null) _shell.RecoveryKit.NewPassword = RecoveryNewPassword.Password;
    }
    private void RecoveryPasswordConfirmation_Changed(object sender, RoutedEventArgs e)
    {
        if (_shell is not null) _shell.RecoveryKit.NewPasswordConfirmation = RecoveryNewPasswordConfirmation.Password;
    }
}
