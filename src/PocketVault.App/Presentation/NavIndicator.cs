// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PocketVault.App.Presentation;

/// <summary>
/// O indicador do menu lateral: uma barra única que desliza de item para item com mola (a mesma curva dos interruptores,
/// <see cref="MotionPolicy.Spring"/>), em vez de cada item acender a sua. Vive numa camada por cima do menu, sem hit-testing e fora
/// da árvore de automação: o item selecionado continua a ser o que o leitor de ecrã anuncia. Sem «reduzir movimento» salta de
/// imediato para o item escolhido.
/// </summary>
public sealed class NavIndicator
{
    /// <summary>Herdada pelos itens do menu: com valor verdadeiro, a barra própria de cada item fica escondida (desenha-se aqui).</summary>
    public static readonly DependencyProperty UsesOverlayProperty = DependencyProperty.RegisterAttached(
        "UsesOverlay", typeof(bool), typeof(NavIndicator), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetUsesOverlay(DependencyObject element) => (bool)element.GetValue(UsesOverlayProperty);
    public static void SetUsesOverlay(DependencyObject element, bool value) => element.SetValue(UsesOverlayProperty, value);

    private readonly FrameworkElement _menu;
    private readonly FrameworkElement _bar;
    private readonly TranslateTransform _shift = new();
    private bool _placed;

    /// <param name="menu">O contentor dos itens (a sua origem é a do indicador).</param>
    /// <param name="bar">A barra, dentro de um <see cref="Canvas"/> sobreposto ao menu.</param>
    public NavIndicator(FrameworkElement menu, FrameworkElement bar)
    {
        _menu = menu;
        _bar = bar;
        _bar.RenderTransform = _shift;
        _bar.Visibility = Visibility.Collapsed;
        _bar.IsHitTestVisible = false;
        _menu.SizeChanged += (_, _) => Update(animate: false);
    }

    /// <summary>Procura o item selecionado e leva a barra até ele; sem item selecionado esconde-a.</summary>
    public void Update(bool animate)
    {
        var selected = FindSelected(_menu);
        if (selected is null || !selected.IsVisible || selected.ActualHeight <= 0 || !_menu.IsVisible)
        {
            _bar.Visibility = Visibility.Collapsed;
            _placed = false;
            return;
        }
        var origin = selected.TransformToAncestor(_menu).Transform(new Point(0, 0));
        var top = origin.Y + (selected.ActualHeight - _bar.Height) / 2;
        _bar.Visibility = Visibility.Visible;
        Canvas.SetLeft(_bar, origin.X);
        Canvas.SetTop(_bar, 0);
        _shift.BeginAnimation(TranslateTransform.YProperty, null);

        if (!animate || !_placed || !MotionPolicy.IsEnabled)
        {
            _shift.Y = top;
            _placed = true;
            return;
        }
        var slide = new DoubleAnimation(top, TimeSpan.FromMilliseconds(MotionPolicy.IndicatorMs))
        {
            EasingFunction = MotionPolicy.Spring,
            FillBehavior = FillBehavior.Stop
        };
        // No fim o valor passa a fixo e o relógio sai: nada fica a animar com o menu em repouso.
        slide.Completed += (_, _) => _shift.Y = top;
        _shift.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
    }

    private static Button? FindSelected(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button button && Ui.GetIsSelected(button)) return button;
            if (child is not Button && FindSelected(child) is { } found) return found;
        }
        return null;
    }
}
