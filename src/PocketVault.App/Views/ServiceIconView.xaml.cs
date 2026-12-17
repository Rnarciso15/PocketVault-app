// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

/// <summary>
/// The per-entry chip: a brand glyph where one exists, otherwise a monogram on a
/// stable colour. Everything is resolved locally by <see cref="ServiceIcon"/>; no
/// favicon is ever fetched.
/// </summary>
public partial class ServiceIconView : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty EntryNameProperty = DependencyProperty.Register(
        nameof(EntryName), typeof(string), typeof(ServiceIconView), new PropertyMetadata(null, OnInputChanged));

    /// <summary>A bare host from the list projection, or a full URL from the editor draft.</summary>
    public static readonly DependencyProperty WebsiteProperty = DependencyProperty.Register(
        nameof(Website), typeof(string), typeof(ServiceIconView), new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty ChipSizeProperty = DependencyProperty.Register(
        nameof(ChipSize), typeof(double), typeof(ServiceIconView), new PropertyMetadata(30d, OnSizeChanged));

    public ServiceIconView()
    {
        InitializeComponent();
        Render();
    }

    public string? EntryName { get => (string?)GetValue(EntryNameProperty); set => SetValue(EntryNameProperty, value); }
    public string? Website { get => (string?)GetValue(WebsiteProperty); set => SetValue(WebsiteProperty, value); }
    public double ChipSize { get => (double)GetValue(ChipSizeProperty); set => SetValue(ChipSizeProperty, value); }

    /// <summary>
    /// The chip is decorative: the row already announces the entry name, username and
    /// folder, so the icon must not add a second unnamed node for a screen reader to
    /// step through. WPF has no AccessibilityView property, so the peer reports itself
    /// as neither a control nor content.
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new DecorativePeer(this);

    private sealed class DecorativePeer(System.Windows.Controls.UserControl owner) : UserControlAutomationPeer(owner)
    {
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
    }

    private static void OnInputChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((ServiceIconView)sender).Render();

    private static void OnSizeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var view = (ServiceIconView)sender;
        var size = (double)args.NewValue;
        view.Chip.Width = size;
        view.Chip.Height = size;
        view.Chip.CornerRadius = new CornerRadius(Math.Round(size * 0.27));
        view.Monogram.FontSize = Math.Round(size * 0.47);
    }

    private void Render()
    {
        var visual = ServiceIcon.Resolve(EntryName, Website);
        Chip.Background = Brush(visual.Background);
        Monogram.Foreground = Brush(visual.Foreground);
        Monogram.Text = visual.Initial;
        BrandImage.Source = null;
        BrandImage.Visibility = Visibility.Collapsed;

        if (visual.ImageResource is not null)
        {
            try
            {
                BrandImage.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(
                    $"pack://application:,,,/PocketVault.App;component/Assets/Services/{visual.ImageResource}"));
                BrandImage.Visibility = Visibility.Visible;
                Monogram.Visibility = Visibility.Collapsed;
                return;
            }
            catch (Exception error) when (error is System.IO.IOException or NotSupportedException or FormatException)
            {
            }
        }

        Monogram.Visibility = Visibility.Visible;
    }

    private void OnBrandImageFailed(object sender, ExceptionRoutedEventArgs args)
    {
        BrandImage.Visibility = Visibility.Collapsed;
        Monogram.Visibility = Visibility.Visible;
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
