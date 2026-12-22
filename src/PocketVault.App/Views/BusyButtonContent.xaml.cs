// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

public partial class BusyButtonContent : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(BusyButtonContent), new PropertyMetadata(""));
    public static readonly DependencyProperty BusyTextProperty = DependencyProperty.Register(nameof(BusyText), typeof(string), typeof(BusyButtonContent), new PropertyMetadata(""));
    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(nameof(IsBusy), typeof(bool), typeof(BusyButtonContent), new PropertyMetadata(false));
    public BusyButtonContent()
    {
        InitializeComponent();
        // Valores por omissão que acompanham o idioma; um valor definido no XAML substitui estas ligações.
        SetBinding(TextProperty, new System.Windows.Data.Binding("[BusyButtonContent_Acao]") { Source = Loc.Instance, Mode = System.Windows.Data.BindingMode.OneWay });
        SetBinding(BusyTextProperty, new System.Windows.Data.Binding("[BusyButtonContent_AProcessar]") { Source = Loc.Instance, Mode = System.Windows.Data.BindingMode.OneWay });
    }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string BusyText { get => (string)GetValue(BusyTextProperty); set => SetValue(BusyTextProperty, value); }
    public bool IsBusy { get => (bool)GetValue(IsBusyProperty); set => SetValue(IsBusyProperty, value); }
}
