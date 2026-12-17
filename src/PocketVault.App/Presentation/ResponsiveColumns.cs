// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;
namespace PocketVault.App.Presentation;
/// <summary>Two columns above 760 DIP, stacked below. Used inside a vertical ScrollViewer.</summary>
public sealed class ResponsiveColumns : Panel
{
 public static readonly DependencyProperty BreakpointProperty = DependencyProperty.Register(nameof(Breakpoint), typeof(double), typeof(ResponsiveColumns), new FrameworkPropertyMetadata(760d, FrameworkPropertyMetadataOptions.AffectsMeasure));
 public double Breakpoint { get => (double)GetValue(BreakpointProperty); set => SetValue(BreakpointProperty, value); }
 protected override Size MeasureOverride(Size available)
 {
  var width = double.IsInfinity(available.Width) ? 900 : available.Width;
  var stacked = width < Breakpoint;
  var childWidth = stacked ? width : Math.Max(0, (width - 16) / 2);
  double height = 0;
  foreach (UIElement child in InternalChildren)
  {
   child.Measure(new Size(childWidth, double.PositiveInfinity));
   height = stacked ? height + child.DesiredSize.Height + 16 : Math.Max(height, child.DesiredSize.Height);
  }
  return new Size(width, stacked ? Math.Max(0, height - 16) : height);
 }
 protected override Size ArrangeOverride(Size finalSize)
 {
  var stacked = finalSize.Width < Breakpoint;
  var width = stacked ? finalSize.Width : Math.Max(0, (finalSize.Width - 16) / 2);
  double x = 0, y = 0;
  foreach (UIElement child in InternalChildren)
  {
   child.Arrange(new Rect(x, y, width, child.DesiredSize.Height));
   if (stacked) y += child.DesiredSize.Height + 16; else x += width + 16;
  }
  return finalSize;
 }
}
