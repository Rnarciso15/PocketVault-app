// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>A lógica do pacote de movimento (deslize de páginas, folha das modais, cascata, mola) e o respeito por «reduzir movimento».</summary>
public sealed class MotionChoreographyTests
{
    private static void WithMotion(bool enabled, Action body) => WpfTestHost.Run(() =>
    {
        MotionPolicy.OverrideForTests(enabled);
        try { body(); }
        finally { MotionPolicy.OverrideForTests(null); }
    });

    [Theory]
    [InlineData("Entradas", "Importar", 1)]
    [InlineData("Backups", "Gerador", -1)]
    [InlineData("Gerador", "Gerador", 0)]
    [InlineData("Importar", "Atalhos", 1)]
    [InlineData("Atalhos", "Segurança", -1)]
    [InlineData("Segurança", "Atalhos", 1)]
    [InlineData("Entradas", "Desconhecida", 1)]
    public void TheSlideDirectionFollowsTheMenuOrder(string from, string to, int expected) =>
        Assert.Equal(expected, MotionPolicy.SlideDirection(from, to));

    [Fact]
    public void ThePageOffsetHasTheDirectionSignAndIsZeroWithReducedMotion()
    {
        WithMotion(true, () =>
        {
            Assert.Equal(MotionPolicy.PageSlideDistance, MotionPolicy.PageSlideOffset(1));
            Assert.Equal(-MotionPolicy.PageSlideDistance, MotionPolicy.PageSlideOffset(-1));
            Assert.Equal(0, MotionPolicy.PageSlideOffset(0));
        });
        WithMotion(false, () =>
        {
            Assert.Equal(0, MotionPolicy.PageSlideOffset(1));
            Assert.Equal(0, MotionPolicy.PageSlideOffset(-1));
        });
    }

    [Fact]
    public void TheCascadeStaggersBy20MsAndStopsAfterTenItems()
    {
        WithMotion(true, () =>
        {
            for (var i = 0; i < 10; i++) Assert.Equal(TimeSpan.FromMilliseconds(i * 20), MotionPolicy.CascadeDelay(i));
            Assert.Null(MotionPolicy.CascadeDelay(10));
            Assert.Null(MotionPolicy.CascadeDelay(500));
            Assert.Null(MotionPolicy.CascadeDelay(-1));
            Assert.Equal(20, MotionPolicy.CascadeStaggerMs);
            Assert.Equal(10, MotionPolicy.CascadeMaxItems);
            var items = Enumerable.Range(0, 25).Count(i => Choreography.BuildCascadeIn(new Border(), i) is not null);
            Assert.Equal(10, items);
        });
        WithMotion(false, () =>
        {
            Assert.Null(MotionPolicy.CascadeDelay(0));
            Assert.Null(Choreography.BuildCascadeIn(new Border(), 0));
        });
    }

    [Fact]
    public void TheCascadeKeepsTheItemHiddenUntilItsTurnWithoutLeavingAStuckBaseValue()
    {
        WithMotion(true, () =>
        {
            var item = new Border();
            var board = Choreography.BuildCascadeIn(item, 3)!;
            var opacity = board.Children.OfType<DoubleAnimationUsingKeyFrames>().First(a => ReferenceEquals(Storyboard.GetTarget(a), item));
            Assert.Equal(FillBehavior.Stop, opacity.FillBehavior);
            Assert.Equal(TimeSpan.FromMilliseconds(60 + MotionPolicy.CascadeItemMs), opacity.Duration.TimeSpan);
            Assert.Equal(0, opacity.KeyFrames[0].Value);
            Assert.Equal(0, opacity.KeyFrames[1].Value);
            Assert.Equal(TimeSpan.FromMilliseconds(60), opacity.KeyFrames[1].KeyTime.TimeSpan);
            Assert.Equal(1, opacity.KeyFrames[^1].Value);
            Assert.Equal(1, item.Opacity);
        });
    }

    [Fact]
    public void EveryDurationStaysInsideTheDiscreetBudget()
    {
        Assert.InRange(MotionPolicy.PageSlideMs, 150, 250);
        Assert.InRange(MotionPolicy.SheetOpenMs, 150, 250);
        Assert.InRange(MotionPolicy.SheetCloseMs, 150, 250);
        Assert.InRange(MotionPolicy.PulseMs, 150, 250);
        Assert.InRange(MotionPolicy.CascadeItemMs, 150, 250);
        Assert.True(MotionPolicy.SheetCloseMs < MotionPolicy.SheetOpenMs);
        // Só as molas podem passar de 250 ms, até ~350.
        Assert.InRange(MotionPolicy.IndicatorMs, 250, 350);
        // A cascata mais longa (décimo item) também acaba dentro do teto.
        Assert.True((MotionPolicy.CascadeMaxItems - 1) * MotionPolicy.CascadeStaggerMs + MotionPolicy.CascadeItemMs <= 350);
    }

    [Fact]
    public void ThePageSlideComesFromTheSideOfTheDirectionInOnePieceAndEasesOut()
    {
        WithMotion(true, () =>
        {
            var page = new Border();
            foreach (var direction in new[] { 1, -1 })
            {
                var board = Choreography.BuildSlideIn(page, direction);
                var animations = board.Children.Cast<DoubleAnimation>().ToList();
                Assert.Equal(2, animations.Count); // opacidade + X: o conteúdo move-se como uma só peça
                var slide = animations.Single(a => Storyboard.GetTarget(a) is TranslateTransform);
                Assert.Equal(direction * MotionPolicy.PageSlideDistance, slide.From);
                Assert.Equal(0, slide.To);
                foreach (var a in animations)
                {
                    Assert.Equal(TimeSpan.FromMilliseconds(MotionPolicy.PageSlideMs), a.Duration.TimeSpan);
                    Assert.Equal(FillBehavior.Stop, a.FillBehavior);
                    Assert.Equal(EasingMode.EaseOut, Assert.IsType<CubicEase>(a.EasingFunction).EasingMode);
                }
            }
        });
    }

    [Fact]
    public void TheSheetRisesFromBelowOnOpenAndFallsFasterOnClose()
    {
        WithMotion(true, () =>
        {
            var scrim = new Grid();
            var sheet = new Border();
            var open = Choreography.BuildSheetIn(scrim, sheet).Children.Cast<DoubleAnimation>().ToList();
            var close = Choreography.BuildSheetOut(scrim, sheet).Children.Cast<DoubleAnimation>().ToList();

            Assert.All(open, a => Assert.Equal(TimeSpan.FromMilliseconds(MotionPolicy.SheetOpenMs), a.Duration.TimeSpan));
            Assert.All(close, a => Assert.Equal(TimeSpan.FromMilliseconds(MotionPolicy.SheetCloseMs), a.Duration.TimeSpan));
            var rise = open.Single(a => Storyboard.GetTarget(a) is TranslateTransform);
            Assert.Equal(MotionPolicy.SheetDistance, rise.From);
            Assert.Equal(0, rise.To);
            var fall = close.Single(a => Storyboard.GetTarget(a) is TranslateTransform);
            Assert.Equal(0, fall.From);
            Assert.Equal(MotionPolicy.SheetDistance, fall.To);
            Assert.Equal(0, open.Single(a => ReferenceEquals(Storyboard.GetTarget(a), scrim)).From); // o scrim aparece
            Assert.All(open.Concat(close), a => Assert.Equal(FillBehavior.Stop, a.FillBehavior));
        });
    }

    [Fact]
    public void TheSpringOvershootsOnlyWithMotionOn()
    {
        WithMotion(true, () =>
        {
            var ease = Assert.IsType<BackEase>(MotionPolicy.Spring);
            Assert.Equal(EasingMode.EaseOut, ease.EasingMode);
            Assert.True(ease.Ease(0.7) > 1, "A mola deve ultrapassar o destino antes de assentar.");
            Assert.Equal(1, ease.Ease(1), 6);
        });
        WithMotion(false, () => Assert.IsType<CubicEase>(MotionPolicy.Spring));
    }

    [Fact]
    public void WithReducedMotionNothingSlidesAndNothingStaysAnimating()
    {
        WithMotion(false, () =>
        {
            var page = new Border { Width = 100, Height = 40 };
            var window = new Window { Content = page, Left = -20000, Top = -20000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            try
            {
                WpfTestHost.Settle();
                Choreography.SlideIn(page, 1);
                Choreography.SheetIn(page, page);
                Choreography.Pulse(page);
                Choreography.CascadeIn(page, 0);
                WpfTestHost.Settle();
                Assert.False(page.HasAnimatedProperties);
                Assert.Equal(1, page.Opacity);
                var group = Assert.IsType<TransformGroup>(page.RenderTransform);
                Assert.Equal(0, ((TranslateTransform)group.Children[1]).X);
                Assert.Equal(0, ((TranslateTransform)group.Children[1]).Y);
                Assert.Equal(1, ((ScaleTransform)group.Children[0]).ScaleX);

                var closed = false;
                Choreography.SheetOut(page, page, () => closed = true);
                Assert.True(closed);
                Assert.True(page.IsHitTestVisible);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void TheCheckDrawsOver300MsAndTheIconMeasuresItsStroke()
    {
        WithMotion(true, () =>
        {
            var icon = new PvIcon { Data = Geometry.Parse("M 5 12.5 l 4.5 4.5 L 19 7.5") };
            var draw = Choreography.BuildDrawCheck(icon).Children.Cast<DoubleAnimation>().Single();
            Assert.Equal(TimeSpan.FromMilliseconds(300), draw.Duration.TimeSpan);
            Assert.Equal(0, draw.From);
            Assert.Equal(1, draw.To);
            Assert.Equal(FillBehavior.Stop, draw.FillBehavior);
            Assert.Equal(1, icon.Draw);
            Assert.Equal(4.5 * Math.Sqrt(2) + 9.5 * Math.Sqrt(2), PvIcon.PathLength(icon.Data!), 3);
        });
        WithMotion(false, () =>
        {
            var icon = new PvIcon { Data = Geometry.Parse("M 5 12.5 l 4.5 4.5 L 19 7.5") };
            Choreography.DrawCheck(icon);
            WpfTestHost.Settle();
            Assert.Equal(1, icon.Draw);
            Assert.False(icon.HasAnimatedProperties);
        });
    }

    [Fact]
    public void TheErrorShakesOnceBy6PxAndFadesInWithNothingLeftAnimating()
    {
        WithMotion(true, () =>
        {
            var field = new Border();
            var translate = Transitions.TransformsOf(field).Translate;
            var board = Transitions.BuildShake([translate]);
            var shake = Assert.Single(board.Children.Cast<DoubleAnimationUsingKeyFrames>());
            Assert.Equal(Transitions.ShakeAmplitude, shake.KeyFrames.Cast<DoubleKeyFrame>().Max(k => Math.Abs(k.Value)));
            Assert.Equal(6, Transitions.ShakeAmplitude);
            Assert.NotEqual(RepeatBehavior.Forever, shake.RepeatBehavior);
            Assert.Equal(0, shake.KeyFrames[^1].Value);
        });
        WithMotion(false, () =>
        {
            var field = new Border();
            Choreography.ShakeOnce(field);
            Choreography.FadeIn(field);
            WpfTestHost.Settle();
            Assert.False(field.HasAnimatedProperties);
            Assert.Equal(1, field.Opacity);
            Assert.Equal(0, ((TranslateTransform)((TransformGroup)field.RenderTransform).Children[1]).X);
        });
    }

    [Fact]
    public void ThePulseIsSubtleAndEndsAtRest()
    {
        WithMotion(true, () =>
        {
            var element = new Border();
            var scaleAnimations = Choreography.BuildPulse(element).Children.OfType<DoubleAnimationUsingKeyFrames>().ToList();
            Assert.Equal(2, scaleAnimations.Count);
            foreach (var a in scaleAnimations)
            {
                Assert.InRange(a.KeyFrames.Cast<DoubleKeyFrame>().Max(k => k.Value), 1.0, 1.05);
                Assert.InRange(a.KeyFrames.Cast<DoubleKeyFrame>().Min(k => k.Value), 0.95, 1.0);
                Assert.Equal(1, a.KeyFrames[^1].Value);
                Assert.Equal(FillBehavior.Stop, a.FillBehavior);
            }
        });
    }

    [Fact]
    public void TheFinishedSlideLeavesTheElementAtRestWithNoClocks()
    {
        WithMotion(true, () =>
        {
            var page = new Border { Width = 100, Height = 40, Background = Brushes.Black };
            var window = new Window { Content = page, Left = -20000, Top = -20000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            try
            {
                WpfTestHost.Settle();
                Choreography.SlideIn(page, -1);
                Assert.True(page.HasAnimatedProperties);
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                WpfTestHost.Settle();

                Assert.False(page.HasAnimatedProperties);
                Assert.Equal(1, page.Opacity);
                var translate = (TranslateTransform)((TransformGroup)page.RenderTransform).Children[1];
                Assert.False(translate.HasAnimatedProperties);
                Assert.Equal(0, translate.X);
            }
            finally { window.Close(); }
        });
    }
}
