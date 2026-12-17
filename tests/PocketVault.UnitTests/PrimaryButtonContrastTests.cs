// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

public sealed class PrimaryButtonContrastTests
{
    [Theory]
    [InlineData("default")]
    [InlineData("hover")]
    [InlineData("pressed")]
    [InlineData("focused")]
    [InlineData("disabled")]
    [InlineData("busy")]
    [InlineData("busy-disabled")]
    [InlineData("success")]
    public void PrimaryButtonTextHasNormalTextContrastInEveryState(string state)
    {
        WpfTestHost.Run(() =>
        {
            foreach (var styleKey in new[] { "Pv.Button.Primary", "PrimaryButton" })
            {
                var button = new Button
                {
                    Style = (Style)System.Windows.Application.Current.FindResource(styleKey),
                    Content = "Guardar"
                };

                if (state == "hover") SetReadOnlyState(button, typeof(UIElement), "IsMouseOver", true);
                if (state == "pressed") SetReadOnlyState(button, typeof(ButtonBase), "IsPressed", true);
                if (state == "focused") SetReadOnlyState(button, typeof(UIElement), "IsKeyboardFocused", true);
                if (state is "disabled" or "busy-disabled") button.IsEnabled = false;
                if (state is "busy" or "busy-disabled") Ui.SetIsBusy(button, true);
                if (state == "success") Ui.SetIsSuccess(button, true);

                button.Measure(new Size(200, 44));
                button.Arrange(new Rect(0, 0, 200, 44));
                button.UpdateLayout();

                var foreground = Assert.IsType<SolidColorBrush>(button.Foreground);
                var background = Assert.IsType<SolidColorBrush>(button.Background);
                Assert.Equal(byte.MaxValue, foreground.Color.A);
                Assert.Equal(byte.MaxValue, background.Color.A);
                Assert.Equal(1.0, button.Opacity);
                var ratio = Contrast(foreground.Color, background.Color);
                Assert.True(ratio >= 4.5,
                    $"{styleKey}, {state}: {foreground.Color} sobre {background.Color} = {ratio:F6}:1; mínimo 4,5:1.");

                // Verifica o fundo e a herança do texto que o template realmente apresenta.
                var chrome = Assert.IsType<Border>(VisualTreeHelper.GetChild(button, 0));
                Assert.Equal(background.Color, Assert.IsType<SolidColorBrush>(chrome.Background).Color);
                var label = Assert.IsType<ContentPresenter>(button.Template.FindName("Label", button));
                Assert.Equal(foreground.Color, Assert.IsType<SolidColorBrush>(TextElement.GetForeground(label)).Color);
                Assert.NotNull(button.FocusVisualStyle);
            }
        });
    }

    // Ativa os triggers reais do WPF sem mover o cursor nem o foco do utilizador.
    private static void SetReadOnlyState(DependencyObject target, Type owner, string name, bool value)
    {
        var field = owner.GetField(name + "PropertyKey", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field);
        target.SetValue(Assert.IsType<DependencyPropertyKey>(field.GetValue(null)), value);
    }

    private static double Contrast(Color foreground, Color background)
    {
        var first = Luminance(foreground);
        var second = Luminance(background);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
