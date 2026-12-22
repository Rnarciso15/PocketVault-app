// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PocketVault.App.Presentation;

using Brush = System.Windows.Media.Brush;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

public partial class RevealablePasswordBox : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty ShowRevealButtonProperty = DependencyProperty.Register(
        nameof(ShowRevealButton), typeof(bool), typeof(RevealablePasswordBox), new PropertyMetadata(true));

    /// <summary>40 px por omissão; 44 nos ecrãs de autenticação.</summary>
    public static readonly DependencyProperty FieldHeightProperty = DependencyProperty.Register(
        nameof(FieldHeight), typeof(double), typeof(RevealablePasswordBox), new PropertyMetadata(40.0));

    /// <summary>surface/1 na página; o tom de campo mais escuro dentro de um diálogo.</summary>
    public static readonly DependencyProperty FieldBackgroundProperty = DependencyProperty.Register(
        nameof(FieldBackground), typeof(Brush), typeof(RevealablePasswordBox), new PropertyMetadata(null));

    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _isRevealed;

    public RevealablePasswordBox()
    {
        InitializeComponent();
        if (FieldBackground is null) SetCurrentValue(FieldBackgroundProperty, (Brush)FindResource("Pv.Surface1"));
        _hideTimer.Tick += (_, _) => HidePassword();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HidePassword(); };
        Unloaded += (_, _) => HidePassword();
    }

    public string Password => SecretBox.Password;
    public bool ShowRevealButton { get => (bool)GetValue(ShowRevealButtonProperty); set => SetValue(ShowRevealButtonProperty, value); }
    public double FieldHeight { get => (double)GetValue(FieldHeightProperty); set => SetValue(FieldHeightProperty, value); }
    public Brush? FieldBackground { get => (Brush?)GetValue(FieldBackgroundProperty); set => SetValue(FieldBackgroundProperty, value); }

    public event RoutedEventHandler? PasswordChanged;

    public void Clear()
    {
        HidePassword();
        SecretBox.Clear();
    }

    /// <summary>UI-only adapter for a password generated in the active editor.</summary>
    public void SetPassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        HidePassword();
        SecretBox.Password = password;
    }

    public bool FocusPassword() => SecretBox.Focus();

    private void SecretBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_isRevealed)
            RevealedText.Text = SecretBox.Password;

        PasswordChanged?.Invoke(this, e);
    }

    private void RevealButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRevealed)
        {
            HidePassword();
            return;
        }

        RevealedText.Text = SecretBox.Password;
        SecretBox.Opacity = 0;
        SecretBox.IsHitTestVisible = false;
        RevealSurface.Visibility = Visibility.Visible;
        _isRevealed = true;
        RevealButton.ToolTip = Loc.Get("RevealablePasswordBox_OcultarPalavraPasse");
        Ui.SetIcon(RevealButton, (Geometry)FindResource("PvIcon.EyeOff"));
        System.Windows.Automation.AutomationProperties.SetName(RevealButton, Loc.Get("RevealablePasswordBox_OcultarPalavraPasse"));
        _hideTimer.Stop();
        _hideTimer.Start();
        SecretBox.Focus();
    }

    private void HidePassword()
    {
        _hideTimer.Stop();
        RevealedText.Text = string.Empty;
        RevealSurface.Visibility = Visibility.Collapsed;
        SecretBox.Opacity = 1;
        SecretBox.IsHitTestVisible = true;
        _isRevealed = false;
        RevealButton.ToolTip = Loc.Get("Favorites_MostrarDurante15S");
        Ui.SetIcon(RevealButton, (Geometry)FindResource("PvIcon.Eye"));
        System.Windows.Automation.AutomationProperties.SetName(RevealButton, Loc.Get("Favorites_MostrarPalavraPasse"));
    }
}
