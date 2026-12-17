// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

/// <summary>
/// Alterar a password principal, num diálogo. A mudança é a de sempre:
/// <see cref="ShellViewModel.ChangeMasterPasswordAsync"/>, com as mesmas validações e mensagens.
/// </summary>
/// <remarks>
/// <para>As passwords são lidas dos campos no momento do clique e os campos são limpos logo a
/// seguir, resulte ou não. Uma recusa mostra a mensagem do shell dentro do diálogo, que fica
/// aberto para corrigir; o sucesso fecha-o, e o aviso breve confirma.</para>
///
/// <para>Se o cofre bloquear com o diálogo aberto, o diálogo limpa os campos e fecha.</para>
/// </remarks>
public partial class ChangeMasterPasswordDialog : Wpf.Ui.Controls.FluentWindow
{
    private readonly ShellViewModel _shell;
    private bool _busy;

    public ChangeMasterPasswordDialog(ShellViewModel shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.PropertyChanged += OnShellChanged;
        Closed += (_, _) => { _shell.PropertyChanged -= OnShellChanged; ClearFields(); };
        Closing += (_, e) => { if (_busy && _shell.IsUnlocked) e.Cancel = true; };
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
        Loaded += (_, _) => CurrentMaster.FocusPassword();
    }

    /// <summary>True quando a password ficou alterada.</summary>
    public bool Changed { get; private set; }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsUnlocked) && !_shell.IsUnlocked) Dispatcher.BeginInvoke(new Action(Close));
    }

    private async void Change_Click(object sender, RoutedEventArgs e) => await ChangeAsync();

    public async Task ChangeAsync()
    {
        if (_busy) return;
        SetBusy(true);
        ErrorText.Visibility = Visibility.Collapsed;
        bool changed;
        try { changed = await _shell.ChangeMasterPasswordAsync(CurrentMaster.Password, NewMaster.Password, ConfirmMaster.Password); }
        finally { ClearFields(); SetBusy(false); }

        if (changed) { Changed = true; if (IsLoaded) DialogResult = true; return; }
        if (!_shell.IsUnlocked) return;
        ErrorText.Content = _shell.Status;
        ErrorText.Visibility = Visibility.Visible;
        CurrentMaster.FocusPassword();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ChangeContent.IsBusy = busy;
        Ui.SetIsBusy(ChangeButton, busy);
        ChangeButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
    }

    private void ClearFields() { CurrentMaster.Clear(); NewMaster.Clear(); ConfirmMaster.Clear(); }
}
