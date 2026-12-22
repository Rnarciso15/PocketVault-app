// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PocketVault.App.Presentation;

/// <summary>
/// O movimento do interruptor (<c>Pv.Switch</c>): a bola desliza e a pista passa de cinzento a verde. É o único sítio que o
/// anima, para o estilo ter um só ControlTemplate. A duração e o easing da cor vêm dos recursos <c>Pv.Motion.Duration.Switch</c> e
/// <c>Pv.Motion.Ease.Standard</c>; a bola usa a mola de <see cref="MotionPolicy.Spring"/>; sem animações (definição do Windows ou renderização por software, ver <see cref="MotionPolicy"/>)
/// o estado aplica-se de imediato. É decoração: o estado lógico (<c>IsChecked</c>) nunca espera pela animação.
/// </summary>
public static class SwitchMotion
{
    /// <summary>Deslocação da bola entre os dois extremos da pista, em pixels (a pista tem 46 e a bola 22, com 3 de folga).</summary>
    public const double KnobTravel = 18;

    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.RegisterAttached(
        "IsAnimated", typeof(bool), typeof(SwitchMotion), new PropertyMetadata(false, OnIsAnimatedChanged));

    public static bool GetIsAnimated(DependencyObject element) => (bool)element.GetValue(IsAnimatedProperty);
    public static void SetIsAnimated(DependencyObject element, bool value) => element.SetValue(IsAnimatedProperty, value);

    private static void OnIsAnimatedChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        box.Checked -= OnToggled; box.Unchecked -= OnToggled; box.Indeterminate -= OnToggled; box.Loaded -= OnLoaded;
        if (e.NewValue is not true) return;
        box.Checked += OnToggled; box.Unchecked += OnToggled; box.Indeterminate += OnToggled; box.Loaded += OnLoaded;
        if (box.IsLoaded) Apply(box, animate: false);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Apply((CheckBox)sender, animate: false);

    // Um clique anima; o primeiro desenho (e uma mudança antes de existir modelo visual) fica logo no estado final.
    private static void OnToggled(object sender, RoutedEventArgs e) => Apply((CheckBox)sender, animate: ((CheckBox)sender).IsLoaded);

    /// <summary>Leva a bola e a pista ao estado de <c>IsChecked</c>, a animar ou de imediato.</summary>
    public static void Apply(CheckBox box, bool animate)
    {
        box.ApplyTemplate();
        if (box.Template?.FindName("KnobShift", box) is not TranslateTransform shift
            || box.Template.FindName("TrackBrush", box) is not SolidColorBrush brush) return;
        var on = box.IsChecked == true;
        var targetX = on ? KnobTravel : 0;
        var targetColour = on ? OnColour(box) : OffColour(box);

        if (brush.IsFrozen) return;
        shift.BeginAnimation(TranslateTransform.XProperty, null);
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        if (!animate || !MotionPolicy.IsEnabled)
        {
            shift.X = targetX; brush.Color = targetColour;
            return;
        }

        var duration = DurationOf(box);
        var ease = EaseOf(box);
        // Só a bola tem mola (ultrapassa e assenta); a cor da pista usa a curva normal, porque um excesso numa cor sairia do intervalo válido.
        var slide = new DoubleAnimation(targetX, duration) { EasingFunction = MotionPolicy.Spring, FillBehavior = FillBehavior.Stop };
        slide.Completed += (_, _) => shift.X = targetX;
        shift.BeginAnimation(TranslateTransform.XProperty, slide, HandoffBehavior.SnapshotAndReplace);
        var tint = new ColorAnimation(targetColour, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        tint.Completed += (_, _) => brush.Color = targetColour;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, tint, HandoffBehavior.SnapshotAndReplace);
    }

    private static Color OnColour(FrameworkElement owner) => (Color)owner.FindResource("Pv.SwitchOn.Color");
    private static Color OffColour(FrameworkElement owner) => (Color)owner.FindResource("Pv.Surface3.Color");
    private static Duration DurationOf(FrameworkElement owner) =>
        owner.TryFindResource("Pv.Motion.Duration.Switch") is Duration d ? d : new Duration(TimeSpan.FromMilliseconds(200));
    private static IEasingFunction EaseOf(FrameworkElement owner) =>
        owner.TryFindResource("Pv.Motion.Ease.Standard") as IEasingFunction ?? new CubicEase { EasingMode = EasingMode.EaseInOut };
}
