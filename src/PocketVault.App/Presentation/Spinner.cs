// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

using Brush = System.Windows.Media.Brush;
using Pen = System.Windows.Media.Pen;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace PocketVault.App.Presentation;

/// <summary>O indicador de operação em curso: um arco que roda.</summary>
/// <remarks>
/// Substitui o <c>ProgressRing</c> do WPF-UI, cujas animações sem fim ficavam a correr escondidas (causa comprovada do CPU em
/// repouso; docs/performance-optimization-20260915.md). Só é criado enquanto a operação decorre (<c>BusyButtonContent</c>,
/// <see cref="BusyIndicator"/>); se ficar escondido na árvore, a animação para e o relógio sai da árvore de tempo. Com as
/// animações do Windows desligadas desenha o arco parado.
/// </remarks>
public sealed class Spinner : FrameworkElement
{
    private static readonly Geometry Arc = Geometry.Parse("M 20 12 A 8 8 0 0 0 12 4");
    private readonly RotateTransform _rotation = new();
    private AnimationClock? _clock;

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Spinner), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Spinner), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    static Spinner()
    {
        FocusableProperty.OverrideMetadata(typeof(Spinner), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Spinner), new UIPropertyMetadata(false));
    }

    public Spinner()
    {
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _rotation;
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => Update();
    }

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>Se a rotação está a correr. Existe para os testes.</summary>
    public bool IsAnimating => _clock is not null;

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var scale = Size / 24;
        var x = (RenderSize.Width - Size) / 2;
        var y = (RenderSize.Height - Size) / 2;
        drawingContext.PushTransform(new MatrixTransform(scale, 0, 0, scale, x, y));
        var pen = new Pen(Foreground, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        drawingContext.PushOpacity(0.25);
        drawingContext.DrawEllipse(null, pen, new Point(12, 12), 8, 8);
        drawingContext.Pop();
        drawingContext.DrawGeometry(null, pen, Arc);
        drawingContext.Pop();
    }

    private void Update()
    {
        if (IsLoaded && IsVisible && MotionPolicy.IsEnabled) Start();
        else Stop();
    }

    private void Start()
    {
        if (_clock is not null) return;
        var turn = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromMilliseconds(900))) { RepeatBehavior = RepeatBehavior.Forever };
        _clock = turn.CreateClock();
        _rotation.ApplyAnimationClock(RotateTransform.AngleProperty, _clock);
    }

    private void Stop()
    {
        if (_clock is null) return;
        var clock = _clock;
        _clock = null;
        clock.Controller?.Stop();
        clock.Controller?.Remove();
        _rotation.ApplyAnimationClock(RotateTransform.AngleProperty, null);
        _rotation.Angle = 0;
    }
}

/// <summary>Mostra um <see cref="Spinner"/> só enquanto <see cref="IsActive"/> é verdadeiro; escondido, não fica na árvore à espera.</summary>
public sealed class BusyIndicator : FrameworkElement
{
    private Spinner? _spinner;

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(BusyIndicator), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((BusyIndicator)d).Refresh()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(BusyIndicator), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, e) => { if (((BusyIndicator)d)._spinner is { } s) s.Size = (double)e.NewValue; }));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(BusyIndicator), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits));

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override int VisualChildrenCount => _spinner is null ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _spinner ?? throw new ArgumentOutOfRangeException(nameof(index));

    private void Refresh()
    {
        if (IsActive && _spinner is null)
        {
            _spinner = new Spinner { Size = Size };
            AddVisualChild(_spinner);
        }
        else if (!IsActive && _spinner is not null)
        {
            var spinner = _spinner;
            _spinner = null;
            RemoveVisualChild(spinner);
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_spinner is null) return default;
        _spinner.Measure(availableSize);
        return _spinner.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _spinner?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
