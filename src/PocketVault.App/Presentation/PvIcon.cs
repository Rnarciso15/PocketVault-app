// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using Pen = System.Windows.Media.Pen;
using Brushes = System.Windows.Media.Brushes;
using Size = System.Windows.Size;

namespace PocketVault.App.Presentation;

/// <summary>
/// Um ícone de traço do design system, desenhado numa grelha de 24 px.
/// </summary>
/// <remarks>
/// Um só elemento que desenha a geometria, em vez de Viewbox + Path: as linhas das listas
/// virtualizadas criam e reciclam ícones a cada scroll, e dois elementos por ícone são o dobro
/// da árvore. A cor é a do texto à volta (herda <see cref="TextElement.ForegroundProperty"/>),
/// portanto um ícone dentro de um botão muda com o hover sem estilo próprio. Decorativo: não
/// entra na árvore de acessibilidade, o botão que o contém é que tem nome.
/// </remarks>
public sealed class PvIcon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(PvIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(PvIcon), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(PvIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(PvIcon), new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(PvIcon), new FrameworkPropertyMetadata(1.6, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Fração do traço que está desenhada (0 a 1). 1 é o ícone completo; a animação do visto de sucesso (<see cref="Choreography.DrawCheck"/>) leva-a de 0 a 1.</summary>
    public static readonly DependencyProperty DrawProperty = DependencyProperty.Register(
        nameof(Draw), typeof(double), typeof(PvIcon), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Draw { get => (double)GetValue(DrawProperty); set => SetValue(DrawProperty, value); }

    /// <summary>O comprimento do traço de uma geometria (soma dos segmentos depois de achatada), em unidades da grelha de 24.</summary>
    public static double PathLength(Geometry geometry)
    {
        var length = 0.0;
        foreach (var figure in geometry.GetFlattenedPathGeometry().Figures)
        {
            var previous = figure.StartPoint;
            foreach (var segment in figure.Segments)
            {
                IEnumerable<System.Windows.Point> points = segment switch
                {
                    PolyLineSegment poly => poly.Points,
                    LineSegment line => new[] { line.Point },
                    _ => Array.Empty<System.Windows.Point>()
                };
                foreach (var point in points) { length += (point - previous).Length; previous = point; }
            }
        }
        return length;
    }

    static PvIcon()
    {
        FocusableProperty.OverrideMetadata(typeof(PvIcon), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(PvIcon), new UIPropertyMetadata(false));
    }

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Data is null) return;
        var drawn = Math.Clamp(Draw, 0, 1);
        if (drawn <= 0) return;
        var pen = new Pen(Foreground, StrokeThickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (drawn < 1)
        {
            // Os traços do tracejado medem-se em múltiplos da espessura: um traço com o comprimento já desenhado e uma pausa maior do que o resto.
            var total = PathLength(Data);
            pen.DashStyle = new DashStyle([drawn * total / StrokeThickness, total / StrokeThickness + 4], 0);
            pen.DashCap = PenLineCap.Round;
        }
        if (pen.CanFreeze) pen.Freeze();
        var x = (RenderSize.Width - Size) / 2;
        var y = (RenderSize.Height - Size) / 2;
        drawingContext.PushTransform(new MatrixTransform(Size / 24, 0, 0, Size / 24, x, y));
        drawingContext.DrawGeometry(Fill, pen, Data);
        drawingContext.Pop();
    }
}
