// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// Um bloco cinzento arredondado com um brilho que desliza (o esqueleto de um carregamento). O brilho é um gradiente cujo
/// <c>RelativeTransform</c> um relógio anima em ciclo (<see cref="CycleMs"/>); só corre enquanto o bloco está carregado e visível e
/// com as animações do Windows ligadas (<see cref="MotionPolicy"/>): escondido, ou com «mostrar animações» desligado, fica um
/// bloco estático. As cores são as do design system: <c>Pv.Surface2</c> (base) e <c>Pv.Surface3</c> (brilho).
/// </summary>
public sealed class Skeleton : FrameworkElement
{
    /// <summary>Duração de uma passagem do brilho.</summary>
    public const int CycleMs = 1400;

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(Skeleton), new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly TranslateTransform _sweep = new(-1, 0);
    private LinearGradientBrush? _shimmer;
    private AnimationClock? _clock;

    static Skeleton()
    {
        FocusableProperty.OverrideMetadata(typeof(Skeleton), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Skeleton), new UIPropertyMetadata(false));
    }

    public Skeleton()
    {
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => Update();
    }

    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>Se o brilho está a deslizar. Existe para os testes.</summary>
    public bool IsAnimating => _clock is not null;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : Width is double.NaN ? availableSize.Width : Width, Height is double.NaN ? 0 : Height);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var radius = Math.Min(Radius, Math.Min(RenderSize.Width, RenderSize.Height) / 2);
        var brush = _clock is not null && _shimmer is not null ? _shimmer : BaseBrush();
        drawingContext.DrawRoundedRectangle(brush, null, new Rect(0, 0, RenderSize.Width, RenderSize.Height), radius, radius);
    }

    private Brush BaseBrush() => TryFindResource("Pv.Surface2") as Brush ?? Brushes.Transparent;

    private void Update()
    {
        if (IsLoaded && IsVisible && MotionPolicy.IsEnabled) Start();
        else Stop();
        InvalidateVisual();
    }

    private void Start()
    {
        if (_clock is not null) return;
        var baseColour = ColourOf("Pv.Surface2.Color");
        var highlight = ColourOf("Pv.Surface3.Color");
        _shimmer = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), RelativeTransform = _sweep,
            GradientStops =
            {
                new GradientStop(baseColour, 0), new GradientStop(baseColour, 0.35),
                new GradientStop(highlight, 0.5),
                new GradientStop(baseColour, 0.65), new GradientStop(baseColour, 1)
            }
        };
        var slide = new DoubleAnimation(-1, 1, new Duration(TimeSpan.FromMilliseconds(CycleMs)))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        _clock = slide.CreateClock();
        _sweep.ApplyAnimationClock(TranslateTransform.XProperty, _clock);
    }

    private void Stop()
    {
        if (_clock is null) return;
        var clock = _clock;
        _clock = null;
        clock.Controller?.Stop();
        clock.Controller?.Remove();
        _sweep.ApplyAnimationClock(TranslateTransform.XProperty, null);
        _sweep.X = -1;
        _shimmer = null;
    }

    private Color ColourOf(string key) => TryFindResource(key) is Color colour ? colour : ((SolidColorBrush)BaseBrush()).Color;
}

/// <summary>Como o conteúdo final de uma lista: uma linha com avatar e duas linhas de texto, um cartão ou um título.</summary>
public enum SkeletonShape { Row, Card, Title }

/// <summary>
/// Um grupo de esqueletos com o formato do conteúdo que vai aparecer. É o único sítio onde um leitor de ecrã sabe que há
/// carregamento: expõe o nome «A carregar» (região viva educada); os blocos em si não têm árvore de acessibilidade.
/// </summary>
public sealed class SkeletonRows : Decorator
{
    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int), typeof(SkeletonRows), new PropertyMetadata(6, (d, _) => ((SkeletonRows)d).Rebuild()));

    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(
        nameof(Shape), typeof(SkeletonShape), typeof(SkeletonRows), new PropertyMetadata(SkeletonShape.Row, (d, _) => ((SkeletonRows)d).Rebuild()));

    public SkeletonRows()
    {
        AutomationProperties.SetName(this, Loc.Get("Skeleton_ACarregar"));
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        IsHitTestVisible = false;
        Rebuild();
    }

    public int Count { get => (int)GetValue(CountProperty); set => SetValue(CountProperty, value); }
    public SkeletonShape Shape { get => (SkeletonShape)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new SkeletonPeer(this);

    private void Rebuild()
    {
        var stack = new StackPanel();
        for (var i = 0; i < Math.Clamp(Count, 1, 20); i++)
            stack.Children.Add(Shape switch { SkeletonShape.Card => Card(), SkeletonShape.Title => Title(), _ => Row(i) });
        Child = stack;
    }

    private static Skeleton Block(double height, double radius, double width = double.NaN, HorizontalAlignment align = HorizontalAlignment.Stretch) =>
        new() { Height = height, Radius = radius, Width = width, HorizontalAlignment = align };

    private static UIElement Row(int index)
    {
        // As larguras variam de linha para linha, como texto de verdade, mas de forma determinística.
        var first = new[] { 0.62, 0.48, 0.7, 0.55 }[index % 4];
        var second = new[] { 0.38, 0.3, 0.45, 0.34 }[index % 4];
        var grid = new Grid { Height = 56, Margin = new Thickness(12, 0, 12, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var avatar = Block(36, 18, 36); avatar.VerticalAlignment = VerticalAlignment.Center;
        var text = new Grid { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        text.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var line1 = Block(12, 6); line1.HorizontalAlignment = HorizontalAlignment.Left; line1.Width = 240 * first;
        var line2 = Block(10, 5); line2.HorizontalAlignment = HorizontalAlignment.Left; line2.Width = 240 * second; line2.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(line2, 1);
        text.Children.Add(line1); text.Children.Add(line2);
        Grid.SetColumn(text, 1);
        grid.Children.Add(avatar); grid.Children.Add(text);
        return grid;
    }

    private static UIElement Card()
    {
        var box = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        box.Children.Add(Block(96, 12));
        return box;
    }

    private static UIElement Title()
    {
        var box = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        var title = Block(24, 8, 220, HorizontalAlignment.Left);
        box.Children.Add(title);
        return box;
    }

    private sealed class SkeletonPeer(SkeletonRows owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(SkeletonRows);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetNameCore() => Loc.Get("Skeleton_ACarregar");
        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }
}
