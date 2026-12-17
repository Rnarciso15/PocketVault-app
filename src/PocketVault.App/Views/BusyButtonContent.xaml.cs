// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;

namespace PocketVault.App.Views;

public partial class BusyButtonContent : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(BusyButtonContent), new PropertyMetadata("Ação"));
    public static readonly DependencyProperty BusyTextProperty = DependencyProperty.Register(nameof(BusyText), typeof(string), typeof(BusyButtonContent), new PropertyMetadata("A processar..."));
    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(nameof(IsBusy), typeof(bool), typeof(BusyButtonContent), new PropertyMetadata(false));
    public BusyButtonContent() => InitializeComponent();
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string BusyText { get => (string)GetValue(BusyTextProperty); set => SetValue(BusyTextProperty, value); }
    public bool IsBusy { get => (bool)GetValue(IsBusyProperty); set => SetValue(IsBusyProperty, value); }
}
