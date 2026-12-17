// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Key = System.Windows.Input.Key;

namespace PocketVault.App.Views;

/// <summary>Pede a Master Password para uma operação concreta, e diz qual.</summary>
public partial class MasterPasswordPrompt
{
    public MasterPasswordPrompt(string reason)
    {
        InitializeComponent();
        Reason.Text = reason;
        Loaded += (_, _) => Password.Focus();
    }

    /// <summary>O que foi escrito, ou null se a resposta foi cancelar.</summary>
    public string? Entered { get; private set; }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Entered = Password.Password;
        Password.Clear();
        Close();
    }

    private void Password_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Confirm_Click(sender, e);
        e.Handled = true;
    }
}
