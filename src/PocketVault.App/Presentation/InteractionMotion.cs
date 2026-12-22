// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

// O projeto também referencia WinForms: os apelidos escolhem o WPF uma vez.
using Control = System.Windows.Controls.Control;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace PocketVault.App.Presentation;

/// <summary>
/// Botão principal premido: escala 98 % durante ~80 ms (<c>p:PressMotion.IsEnabled="True"</c> no estilo <c>Pv.Button.Primary</c>).
/// Só usa eventos da própria instância (nada de registos estáticos que prendam o botão) e, sem movimento (Windows ou «Reduzir
/// animações»), não mexe em nada: o botão fica a 100 %.
/// </summary>
public static class PressMotion
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(PressMotion), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        element.PreviewMouseLeftButtonDown -= OnDown;
        element.PreviewMouseLeftButtonUp -= OnUp;
        element.LostMouseCapture -= OnUp;
        element.MouseLeave -= OnUp;
        element.PreviewKeyDown -= OnKeyDown;
        element.PreviewKeyUp -= OnKeyUp;
        if (e.NewValue is not true) return;
        element.PreviewMouseLeftButtonDown += OnDown;
        element.PreviewMouseLeftButtonUp += OnUp;
        element.LostMouseCapture += OnUp;
        element.MouseLeave += OnUp;
        element.PreviewKeyDown += OnKeyDown;
        element.PreviewKeyUp += OnKeyUp;
    }

    private static void OnDown(object sender, MouseButtonEventArgs e) => Apply((FrameworkElement)sender, pressed: true);
    private static void OnUp(object sender, RoutedEventArgs e) => Apply((FrameworkElement)sender, pressed: false);
    private static void OnKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Space && !e.IsRepeat) Apply((FrameworkElement)sender, pressed: true); }
    private static void OnKeyUp(object sender, KeyEventArgs e) { if (e.Key == Key.Space) Apply((FrameworkElement)sender, pressed: false); }

    /// <summary>Leva a escala para 98 % (premido) ou 100 % (solto) em <see cref="MotionPolicy.PressMs"/>; sem movimento mantém 100 %.</summary>
    public static void Apply(FrameworkElement element, bool pressed)
    {
        ArgumentNullException.ThrowIfNull(element);
        var scale = Transitions.TransformsOf(element).Scale;
        var target = pressed && MotionPolicy.IsEnabled ? MotionPolicy.PressScale : 1.0;
        var from = scale.ScaleX;
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = target;
        scale.ScaleY = target;
        if (!MotionPolicy.IsEnabled || from == target) return;
        foreach (var property in new[] { System.Windows.Media.ScaleTransform.ScaleXProperty, System.Windows.Media.ScaleTransform.ScaleYProperty })
        {
            var animation = new DoubleAnimation(from, target, new Duration(TimeSpan.FromMilliseconds(MotionPolicy.PressMs)), FillBehavior.Stop) { EasingFunction = MotionPolicy.EaseOut };
            // No fim o relógio sai: nada fica preso ao botão.
            animation.Completed += (_, _) => scale.BeginAnimation(property, null);
            scale.BeginAnimation(property, animation);
        }
    }
}

/// <summary>
/// Realce de cartões e linhas ao passar o rato: o fundo aparece em <see cref="MotionPolicy.HoverMs"/> (120 ms), sem elevação nem
/// deslocação. O modelo do item tem um elemento chamado <see cref="FillName"/> (fundo do realce, opacidade 0 em repouso); a
/// propriedade <c>p:HoverMotion.IsEnabled</c> do item faz-lhe o fade. Sem movimento o realce aparece e some de imediato.
/// </summary>
public static class HoverMotion
{
    public const string FillName = "HoverFill";

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(HoverMotion), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not Control item) return;
        item.MouseEnter -= OnEnter;
        item.MouseLeave -= OnLeave;
        item.Unloaded -= OnUnloaded;
        if (e.NewValue is not true) return;
        item.MouseEnter += OnEnter;
        item.MouseLeave += OnLeave;
        item.Unloaded += OnUnloaded;
    }

    private static UIElement? FillOf(Control item) => item.Template?.FindName(FillName, item) as UIElement;

    private static void OnEnter(object sender, MouseEventArgs e) { if (FillOf((Control)sender) is { } fill) Fade(fill, visible: true); }
    private static void OnLeave(object sender, MouseEventArgs e) { if (FillOf((Control)sender) is { } fill) Fade(fill, visible: false); }

    // Um contentor reciclado ou removido não guarda o realce.
    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (FillOf((Control)sender) is not { } fill) return;
        fill.BeginAnimation(UIElement.OpacityProperty, null);
        fill.Opacity = 0;
    }

    /// <summary>Mostra ou esconde o fundo do realce: a opacidade final fica como valor de base e a animação só existe enquanto corre.</summary>
    public static void Fade(UIElement fill, bool visible)
    {
        ArgumentNullException.ThrowIfNull(fill);
        var target = visible ? 1.0 : 0.0;
        var from = fill.Opacity;
        fill.BeginAnimation(UIElement.OpacityProperty, null);
        fill.Opacity = target;
        if (!MotionPolicy.IsEnabled || from == target) return;
        var fade = new DoubleAnimation(from, target, new Duration(TimeSpan.FromMilliseconds(MotionPolicy.HoverMs)), FillBehavior.Stop) { EasingFunction = MotionPolicy.EaseOut };
        fade.Completed += (_, _) => fill.BeginAnimation(UIElement.OpacityProperty, null);
        fill.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}

/// <summary>
/// O logótipo do ecrã de bloqueio «respira» muito devagar: escala e opacidade subtis num ciclo de ~4 s, em ciclo. Um único relógio,
/// parado ao sair do ecrã, ao descarregar a vista e com «reduzir animações»/Windows (fica estático). Nunca toca em foco nem em
/// automação e não existe em lado nenhum com o cofre aberto.
/// </summary>
public sealed class LogoBreath(FrameworkElement logo)
{
    private Storyboard? _board;

    /// <summary>Há um relógio a correr.</summary>
    public bool IsRunning => _board is not null;

    public void Start()
    {
        if (_board is not null || !MotionPolicy.IsEnabled) return;
        _board = BuildBreath(logo);
        _board.Begin(logo, isControllable: true);
    }

    public void Stop()
    {
        if (_board is null) return;
        _board.Stop(logo);
        _board.Remove(logo);
        _board = null;
    }

    /// <summary>Metade do ciclo sobe, metade desce (auto-reversão): o ciclo completo dura <see cref="MotionPolicy.BreathCycleMs"/>.</summary>
    public static Storyboard BuildBreath(FrameworkElement logo)
    {
        ArgumentNullException.ThrowIfNull(logo);
        var half = new Duration(TimeSpan.FromMilliseconds(MotionPolicy.BreathCycleMs / 2));
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var board = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        var scale = Transitions.TransformsOf(logo).Scale;
        void Add(DependencyObject target, DependencyProperty property, double from, double to)
        {
            var animation = new DoubleAnimation(from, to, half) { AutoReverse = true, EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, new PropertyPath(property));
            board.Children.Add(animation);
        }
        Add(scale, System.Windows.Media.ScaleTransform.ScaleXProperty, 1, MotionPolicy.BreathPeakScale);
        Add(scale, System.Windows.Media.ScaleTransform.ScaleYProperty, 1, MotionPolicy.BreathPeakScale);
        Add(logo, UIElement.OpacityProperty, 1, MotionPolicy.BreathLowOpacity);
        return board;
    }
}
