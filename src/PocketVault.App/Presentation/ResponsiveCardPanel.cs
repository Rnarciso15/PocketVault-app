// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

// O projeto tambem referencia WinForms e System.Drawing, por isso estes nomes existem duas
// vezes. Os apelidos escolhem o WPF uma vez, como o ficheiro anterior ja fazia.
using IScrollInfo = System.Windows.Controls.Primitives.IScrollInfo;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;
using UIElement = System.Windows.UIElement;
using UIElementCollection = System.Windows.Controls.UIElementCollection;
using Visual = System.Windows.Media.Visual;

namespace PocketVault.App.Presentation;

/// <summary>
/// Grelha de cartões responsiva que só constrói os cartões visíveis. Assenta no facto de o template ter estrutura fixa e
/// todo o texto ter <c>TextTrimming</c>: todos os cartões têm a mesma altura, medida no primeiro cartão real. Fora de
/// um <c>ItemsControl</c>, ou com altura infinita, não há viewport e o painel realiza tudo.
/// </summary>
public sealed class ResponsiveCardPanel : VirtualizingPanel, IScrollInfo
{
    private const double WheelStep = 48;

    public double Gap { get; set; } = 12;

    /// <summary>Largura mínima de um cartão, margens incluídas. Sem ela as colunas seguem os limiares das entradas (540 e 840); com ela cabem tantas quantas couberem sem encolher nenhum cartão.</summary>
    public double MinItemWidth { get; set; }

    private double _itemHeight;
    private double _extentHeight;
    private double _viewportHeight;
    private double _offset;
    private int _columns = 1;
    private double _itemWidth;

    public bool CanVerticallyScroll { get; set; } = true;
    public bool CanHorizontallyScroll { get => false; set { } }
    public double ExtentWidth => ViewportWidth;
    public double ExtentHeight => _extentHeight;
    public double ViewportWidth => ActualWidth;
    public double ViewportHeight => _viewportHeight;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offset;
    public ScrollViewer? ScrollOwner { get; set; }

    private int ColumnsFor(double width) => MinItemWidth > 0
        ? Math.Max(1, (int)Math.Floor((width + Gap) / (MinItemWidth + Gap)))
        : width >= 840 ? 3 : width >= 540 ? 2 : 1;
    private double WidthFor(double width, int columns) => Math.Max(220, (width - Gap * (columns - 1)) / columns);
    private double RowPitch => _itemHeight + Gap;

    protected override Size MeasureOverride(Size availableSize)
    {
        // Tocar em InternalChildren antes do gerador: é o que o liga a este painel.
        var children = InternalChildren;
        var owner = ItemsControl.GetItemsOwner(this);
        var width = double.IsInfinity(availableSize.Width) ? 900 : Math.Max(0, availableSize.Width);
        _columns = ColumnsFor(width);
        _itemWidth = WidthFor(width, _columns);

        if (owner is null) return MeasureEveryChild(children, width);

        var count = owner.Items.Count;
        var virtualizing = !double.IsInfinity(availableSize.Height);
        _viewportHeight = virtualizing ? Math.Max(0, availableSize.Height) : double.PositiveInfinity;

        if (count == 0)
        {
            RemoveInternalChildRange(0, children.Count);
            _itemHeight = 0; _extentHeight = 0; _offset = 0;
            ScrollOwner?.InvalidateScrollInfo();
            return new Size(width, 0);
        }

        if (_itemHeight <= 0) _itemHeight = MeasureFirstItem(count);

        var rows = (count + _columns - 1) / _columns;
        _extentHeight = rows * RowPitch - Gap;
        if (!virtualizing) _viewportHeight = _extentHeight;
        _offset = Math.Max(0, Math.Min(_offset, Math.Max(0, _extentHeight - _viewportHeight)));

        var firstRow = virtualizing ? Math.Max(0, (int)Math.Floor(_offset / RowPitch)) : 0;
        var lastRow = virtualizing ? Math.Min(rows - 1, (int)Math.Ceiling((_offset + _viewportHeight) / RowPitch)) : rows - 1;
        var first = firstRow * _columns;
        var last = Math.Min(count - 1, (lastRow + 1) * _columns - 1);

        Realise(first, last);
        CleanUp(first, last);
        ScrollOwner?.InvalidateScrollInfo();
        return new Size(width, virtualizing ? Math.Min(_extentHeight, availableSize.Height) : _extentHeight);
    }

    private Size MeasureEveryChild(UIElementCollection children, double width)
    {
        double height = 0, rowHeight = 0;
        for (var index = 0; index < children.Count; index++)
        {
            children[index].Measure(new Size(_itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, children[index].DesiredSize.Height);
            if (index % _columns != _columns - 1 && index != children.Count - 1) continue;
            height += rowHeight + (index < children.Count - 1 ? Gap : 0);
            rowHeight = 0;
        }
        _itemHeight = 0; _extentHeight = height; _viewportHeight = height; _offset = 0;
        return new Size(width, height);
    }

    private double MeasureFirstItem(int count)
    {
        Realise(0, 0);
        var measured = InternalChildren.Count > 0 ? InternalChildren[0].DesiredSize.Height : 0;
        // Um cartão sem altura tornaria RowPitch igual ao Gap e faria a contagem de linhas
        // explodir; um valor de recurso é preferível a uma divisão que não acaba.
        return measured > 0 ? measured : 180;
    }

    private void Realise(int first, int last)
    {
        var generator = ItemContainerGenerator;
        var start = generator.GeneratorPositionFromIndex(first);
        var childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
        using var batch = generator.StartAt(start, GeneratorDirection.Forward, true);
        for (var index = first; index <= last; index++, childIndex++)
        {
            if (generator.GenerateNext(out var isNew) is not UIElement child) break;
            if (isNew)
            {
                if (childIndex >= InternalChildren.Count) AddInternalChild(child);
                else InsertInternalChild(childIndex, child);
                generator.PrepareItemContainer(child);
            }
            child.Measure(new Size(_itemWidth, double.PositiveInfinity));
            if (child.DesiredSize.Height > _itemHeight) _itemHeight = child.DesiredSize.Height;
        }
    }

    private void CleanUp(int first, int last)
    {
        var generator = ItemContainerGenerator;
        for (var childIndex = InternalChildren.Count - 1; childIndex >= 0; childIndex--)
        {
            var position = new GeneratorPosition(childIndex, 0);
            var index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index <= last) continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(childIndex, 1);
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        var owner = ItemsControl.GetItemsOwner(this);
        for (var childIndex = 0; childIndex < InternalChildren.Count; childIndex++)
        {
            var child = InternalChildren[childIndex];
            var index = owner is null ? childIndex : generator.IndexFromGeneratorPosition(new GeneratorPosition(childIndex, 0));
            if (index < 0) continue;
            var row = index / _columns;
            var column = index % _columns;
            var height = _itemHeight > 0 ? _itemHeight : child.DesiredSize.Height;
            child.Arrange(new Rect(column * (_itemWidth + Gap), row * (height + Gap) - _offset, _itemWidth, height));
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        // Uma lista nova não herda a posição da anterior: filtrar e continuar a meio do
        // scroll antigo mostra o utilizador a olhar para o vazio.
        if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) _offset = 0;
        RemoveInternalChildRange(0, InternalChildren.Count);
        InvalidateMeasure();
    }

    public void SetVerticalOffset(double offset)
    {
        var clamped = Math.Max(0, Math.Min(offset, Math.Max(0, _extentHeight - _viewportHeight)));
        if (Math.Abs(clamped - _offset) < 0.5) return;
        _offset = clamped;
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    /// <summary>Chamado quando o teclado ou o código pedem um item ainda não construído; sem isto as setas de uma <c>ListBox</c> paravam no último cartão visível.</summary>
    protected override void BringIndexIntoView(int index)
    {
        if (index < 0 || _itemHeight <= 0) return;
        var top = index / _columns * RowPitch;
        if (top < _offset) SetVerticalOffset(top);
        else if (top + _itemHeight > _offset + _viewportHeight) SetVerticalOffset(top + _itemHeight - _viewportHeight);
        UpdateLayout();
    }

    public void SetHorizontalOffset(double offset) { }

    public void LineUp() => SetVerticalOffset(_offset - WheelStep);
    public void LineDown() => SetVerticalOffset(_offset + WheelStep);
    public void MouseWheelUp() => SetVerticalOffset(_offset - WheelStep * 3);
    public void MouseWheelDown() => SetVerticalOffset(_offset + WheelStep * 3);
    public void PageUp() => SetVerticalOffset(_offset - _viewportHeight);
    public void PageDown() => SetVerticalOffset(_offset + _viewportHeight);
    public void LineLeft() { }
    public void LineRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void PageLeft() { }
    public void PageRight() { }

    /// <summary>Chamado quando o foco entra num cartão; sem isto, navegar por teclado move o foco para um cartão fora do ecrã.</summary>
    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        var generator = ItemContainerGenerator;
        for (var childIndex = 0; childIndex < InternalChildren.Count; childIndex++)
        {
            if (!ReferenceEquals(InternalChildren[childIndex], visual)) continue;
            var index = generator.IndexFromGeneratorPosition(new GeneratorPosition(childIndex, 0));
            if (index < 0) break;
            var top = index / _columns * RowPitch;
            if (top < _offset) SetVerticalOffset(top);
            else if (top + _itemHeight > _offset + _viewportHeight) SetVerticalOffset(top + _itemHeight - _viewportHeight);
            break;
        }
        return rectangle;
    }
}
