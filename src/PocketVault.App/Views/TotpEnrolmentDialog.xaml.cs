// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows.Input;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

/// <summary>
/// Ativar a verificação em dois passos, em dois passos: primeiro o aviso, depois o código. Os
/// comandos são os de <see cref="SecurityViewModel"/>, sem mudanças.
/// </summary>
/// <remarks>
/// Fecha sozinho quando a inscrição fica confirmada, e também se o cofre bloquear. Fechar antes
/// de confirmar corre o Cancelar de sempre, que deita fora o segredo por confirmar.
/// </remarks>
public partial class TotpEnrolmentDialog : Wpf.Ui.Controls.FluentWindow
{
    private readonly ShellViewModel _shell;
    private readonly SecurityViewModel _security;

    public TotpEnrolmentDialog(ShellViewModel shell)
    {
        InitializeComponent();
        _shell = shell;
        _security = shell.Security;
        DataContext = _security;
        _security.PropertyChanged += OnSecurityChanged;
        _shell.PropertyChanged += OnShellChanged;
        Closed += (_, _) =>
        {
            _security.PropertyChanged -= OnSecurityChanged;
            _shell.PropertyChanged -= OnShellChanged;
            if (_security.IsEnrolling) _ = _security.CancelEnrolmentCommand.ExecuteAsync();
        };
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
        Loaded += (_, _) => ContinueButton.Focus();
    }

    private void OnSecurityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SecurityViewModel.IsTotpEnrolled) && _security.IsTotpEnrolled)
            Dispatcher.BeginInvoke(new Action(Close));
        else if (e.PropertyName == nameof(SecurityViewModel.IsEnrolling) && _security.IsEnrolling)
            Dispatcher.BeginInvoke(new Action(() => { ContinueButton.IsDefault = false; ConfirmButton.IsDefault = true; CodeBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }));
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsUnlocked) && !_shell.IsUnlocked) Dispatcher.BeginInvoke(new Action(Close));
    }
}
