// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// O movimento que substituiu o <c>VaultMotion</c>: curto, só opacidade e transformações, sem
/// efeitos, e nada fica a animar depois de acabar.
/// </summary>
public sealed class TransitionsTests
{
    [Theory]
    [InlineData("navegação", Transitions.NavigationMs, Transitions.Shift, 1.0)]
    [InlineData("diálogo", Transitions.DialogMs, 0.0, Transitions.DialogScale)]
    [InlineData("aviso", Transitions.NoticeMs, Transitions.Shift, 1.0)]
    [InlineData("camada", Transitions.LayerMs, Transitions.Shift, 1.0)]
    [InlineData("bloqueio", Transitions.LockMs, 0.0, 1.0)]
    public void EveryTransitionIsShortFiniteAndOnlyOpacityOrTransform(string kind, int durationMs, double shift, double scale)
    {
        WpfTestHost.Run(() =>
        {
            var element = new Border();
            var board = Transitions.Build(element, durationMs, shift, scale);

            Assert.False(string.IsNullOrWhiteSpace(kind));
            Assert.InRange(durationMs, 120, 200);
            Assert.NotEmpty(board.Children);
            foreach (var timeline in board.Children.Cast<DoubleAnimation>())
            {
                Assert.NotEqual(RepeatBehavior.Forever, timeline.RepeatBehavior);
                Assert.Equal(FillBehavior.Stop, timeline.FillBehavior);
                Assert.Equal(TimeSpan.FromMilliseconds(durationMs), timeline.Duration.TimeSpan);
                var property = Storyboard.GetTargetProperty(timeline).Path;
                var target = Storyboard.GetTarget(timeline);
                Assert.True(target is Border && property == "(0)" || target is TranslateTransform || target is ScaleTransform,
                    $"Alvo inesperado: {target?.GetType().Name} {property}");
            }
            Assert.Null(element.Effect);
            Assert.Null(element.CacheMode);
        });
    }

    [Fact]
    public void LongerThanTheBudgetIsRefused()
    {
        WpfTestHost.Run(() => Assert.Throws<ArgumentOutOfRangeException>(() => Transitions.Build(new Border(), 400)));
    }

    [Fact]
    public void TheBudgetBoundaryIsExactly200Milliseconds()
    {
        WpfTestHost.Run(() =>
        {
            Assert.NotNull(Transitions.Build(new Border(), 200));
            Assert.Throws<ArgumentOutOfRangeException>(() => Transitions.Build(new Border(), 201));
            Assert.Throws<ArgumentOutOfRangeException>(() => Transitions.Build(new Border(), 0));
        });
    }

    /// <summary>As constantes de C# repetem os tokens gerados (PvDs.*): se um mudar sem o outro, este teste diz qual.</summary>
    [Fact]
    public void TheMotionConstantsMatchTheGeneratedDesignTokens()
    {
        WpfTestHost.Run(() =>
        {
            static T Token<T>(string key) => (T)System.Windows.Application.Current.FindResource(key);
            Assert.Equal(TimeSpan.FromMilliseconds(Transitions.ExitMs), Token<Duration>("PvDs.Motion.Duration.Exit").TimeSpan);
            Assert.Equal(TimeSpan.FromMilliseconds(Transitions.AttentionMs), Token<Duration>("PvDs.Motion.Duration.Attention").TimeSpan);
            Assert.Equal(Transitions.Shift, Token<double>("PvDs.Motion.Distance.Shift"));
            Assert.Equal(Transitions.DialogScale, Token<double>("PvDs.Motion.Scale.Dialog"));
            Assert.Equal(Transitions.LockMs, Transitions.ExitMs);
        });
    }

    [Fact]
    public void TheShakeFitsInsideTheAttentionBudgetIncludingItsCascade()
    {
        WpfTestHost.Run(() =>
        {
            var shifts = Enumerable.Range(0, 6).Select(_ => new TranslateTransform()).ToArray();
            var board = Transitions.BuildShake(shifts);
            var animations = board.Children.Cast<DoubleAnimationUsingKeyFrames>().ToList();

            Assert.Equal(shifts.Length, animations.Count);
            var total = animations.Max(a => a.BeginTime!.Value + a.Duration.TimeSpan);
            Assert.True(total <= TimeSpan.FromMilliseconds(Transitions.AttentionMs), $"Abanão com {total.TotalMilliseconds} ms; teto {Transitions.AttentionMs} ms.");
            Assert.True(total <= TimeSpan.FromMilliseconds(200));
            Assert.True(animations.Max(a => a.BeginTime!.Value) <= TimeSpan.FromMilliseconds(Transitions.ShakeStaggerMs * 5));

            foreach (var animation in animations)
            {
                Assert.NotEqual(RepeatBehavior.Forever, animation.RepeatBehavior);
                Assert.Equal(TranslateTransform.XProperty, Storyboard.GetTargetProperty(animation).PathParameters.Single());
                Assert.IsType<TranslateTransform>(Storyboard.GetTarget(animation));
                var values = animation.KeyFrames.Cast<EasingDoubleKeyFrame>().Select(k => k.Value).ToList();
                Assert.Equal(Transitions.ShakeAmplitude, values.Max(Math.Abs));
                Assert.Equal(0, values[^1]);
                Assert.Equal(animation.Duration.TimeSpan, animation.KeyFrames[^1].KeyTime.TimeSpan);
            }
        });
    }

    [Fact]
    public void TheShakeCascadeNeverExceedsTheBudgetWhateverTheCellCount()
    {
        WpfTestHost.Run(() =>
        {
            foreach (var count in new[] { 1, 2, 6 })
            {
                var board = Transitions.BuildShake(Enumerable.Range(0, count).Select(_ => new TranslateTransform()).ToArray());
                var total = board.Children.Cast<DoubleAnimationUsingKeyFrames>().Max(a => a.BeginTime!.Value + a.Duration.TimeSpan);
                Assert.True(total <= TimeSpan.FromMilliseconds(Transitions.AttentionMs), $"{count} células: {total.TotalMilliseconds} ms.");
            }
            Assert.Throws<ArgumentException>(() => Transitions.BuildShake([]));
        });
    }

    [Fact]
    public void TheExitIsAtMost120MillisecondsAndLeavesWithAnAcceleratingCurve()
    {
        WpfTestHost.Run(() =>
        {
            var element = new Border();
            var board = Transitions.BuildExit(element);
            var animations = board.Children.Cast<DoubleAnimation>().ToList();

            Assert.NotEmpty(animations);
            Assert.True(Transitions.ExitMs <= 120);
            foreach (var animation in animations)
            {
                Assert.Equal(TimeSpan.FromMilliseconds(Transitions.ExitMs), animation.Duration.TimeSpan);
                Assert.Equal(FillBehavior.Stop, animation.FillBehavior);
                var curve = Assert.IsType<CubicEase>(animation.EasingFunction);
                Assert.Equal(EasingMode.EaseIn, curve.EasingMode);
            }
            var opacity = animations.Single(a => Storyboard.GetTarget(a) == element);
            Assert.Equal(1, opacity.From);
            Assert.Equal(0, opacity.To);
            Assert.Null(element.Effect);
            Assert.Null(element.CacheMode);

            Assert.Throws<ArgumentOutOfRangeException>(() => Transitions.BuildExit(element, Transitions.ExitMs + 1));
            // A entrada continua a desacelerar ao chegar.
            var enter = Transitions.Build(element, Transitions.NavigationMs).Children.Cast<DoubleAnimation>().First();
            Assert.Equal(EasingMode.EaseOut, Assert.IsType<CubicEase>(enter.EasingFunction).EasingMode);
        });
    }

    [Fact]
    public void WithAnimationsOffTheExitCompletesAtOnceAndLeavesNothingAnimating()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(false);
            var element = new Border { Width = 100, Height = 40 };
            var window = Offscreen(new Window { Content = element });
            try
            {
                WpfTestHost.Settle();
                var done = false;
                Transitions.Exit(element, () => done = true);
                Wait(TimeSpan.FromMilliseconds(100));
                Assert.True(done);
                Assert.False(element.HasAnimatedProperties);
                Assert.Equal(1, element.Opacity);
            }
            finally
            {
                window.Close();
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    [Fact]
    public void AfterAnEntranceNothingIsLeftAnimatingAndTheElementIsAtRest()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(true);
            var element = new Border { Width = 100, Height = 40, Background = Brushes.Black };
            var window = Offscreen(new Window { Content = element });
            try
            {
                WpfTestHost.Settle();
                // Relógios sem fim que outros testes deixaram na árvore de tempo (o anfitrião é partilhado e os
                // relógios de templates de terceiros só desaparecem quando o GC os recolhe) não são desta entrada:
                // o que se exige é que ela não acrescente nenhum.
                var endlessBefore = IdleAnimationTests.DescribeEndlessClocks();
                Transitions.Enter(element, Transitions.DialogMs, Transitions.Shift, Transitions.DialogScale);
                Assert.True(element.HasAnimatedProperties);

                Wait(TimeSpan.FromMilliseconds(600));

                Assert.False(element.HasAnimatedProperties);
                Assert.Equal(1, element.Opacity);
                var group = Assert.IsType<TransformGroup>(element.RenderTransform);
                foreach (var transform in group.Children) Assert.False(transform.HasAnimatedProperties);
                Assert.Equal(1, ((ScaleTransform)group.Children[0]).ScaleX);
                Assert.Equal(0, ((TranslateTransform)group.Children[1]).Y);
                var added = IdleAnimationTests.DescribeEndlessClocks().Except(endlessBefore).ToList();
                Assert.True(added.Count == 0, "A entrada deixou relógios sem fim ativos: " + string.Join(" | ", added));
            }
            finally
            {
                window.Close();
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    [Fact]
    public void WithAnimationsOffTheEndStateIsImmediate()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(false);
            var element = new Border { Width = 100, Height = 40 };
            var window = Offscreen(new Window { Content = element });
            try
            {
                WpfTestHost.Settle();
                Transitions.Enter(element, Transitions.NavigationMs);
                WpfTestHost.Settle();
                Assert.False(element.HasAnimatedProperties);
                Assert.Equal(1, element.Opacity);
            }
            finally
            {
                window.Close();
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    /// <summary>
    /// Desbloquear, navegar, abrir o editor, receber um aviso e bloquear na janela real: nenhum
    /// elemento fica com efeito ou cache, e nada fica a animar em repouso.
    /// </summary>
    [Fact]
    public void TheShellMovesWithoutEffectsAndComesToRest()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(true);
            var fixture = new PresentationFixture();
            var window = (MainWindow)Offscreen(new MainWindow { DataContext = fixture.Shell });
            try
            {
                Wait(TimeSpan.FromMilliseconds(400));
                Assert.Null(window.FindName("BrandLayer"));

                WpfTestHost.Pump(fixture.UnlockAsync());
                Wait(TimeSpan.FromMilliseconds(300));
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Gerador"));
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Entradas"));
                WpfTestHost.Pump(fixture.Shell.Workspace.NewEntryAsync());
                WpfTestHost.Pump(fixture.Shell.Workspace.SaveEntryAsync());
                Wait(TimeSpan.FromMilliseconds(400));
                fixture.Shell.Workspace.CloseEditor();
                WpfTestHost.Pump(fixture.Shell.LockAsync());
                Wait(TimeSpan.FromMilliseconds(400));

                var withEffects = Descendants(window).Where(element => element.Effect is not null || element.CacheMode is not null).Select(element => element.GetType().Name).ToList();
                Assert.True(withEffects.Count == 0, "Elementos com efeito ou cache: " + string.Join(", ", withEffects));
                // As camadas que as transições movem voltam ao valor de base: nada fica aplicado nelas.
                foreach (var name in new[] { "ContentLayer", "LockedLayer", "PageHost", "EditorLayer", "EditorDialog", "ToastHost" })
                {
                    var layer = (FrameworkElement)window.FindName(name);
                    Assert.False(layer.HasAnimatedProperties, $"{name} ficou com animações aplicadas.");
                    Assert.Equal(1, layer.Opacity);
                    if (layer.RenderTransform is TransformGroup group)
                        Assert.All(group.Children, transform => Assert.False(transform.HasAnimatedProperties));
                }
                // E nenhum relógio fica ativo em toda a aplicação. Templates do WPF-UI nas páginas por migrar
                // deixam animações terminadas a segurar o valor final (HoldEnd); essas não pedem frames.
                var active = IdleAnimationTests.DescribeActiveClocks();
                // Bloqueado, o logótipo «respira» (decisão de produto): os seus três relógios (escala X/Y e opacidade, 2 s cada, com
                // auto-reversão) são os únicos permitidos.
                var locked = (PocketVault.App.Views.LockedView)window.FindName("LockedLayer");
                Assert.True(locked.IsLogoBreathing, "O ecrã bloqueado devia ter o logótipo a respirar.");
                var breath = active.Where(clock => clock.StartsWith("DoubleAnimation", StringComparison.Ordinal) && clock.Contains("dur=00:00:02", StringComparison.Ordinal)).ToList();
                Assert.Equal(3, breath.Count);
                active = active.Except(breath).ToList();
                Assert.True(active.Count == 0, "Relógios ativos em repouso: " + string.Join(" | ", active));
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    private static Window Offscreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.Width = 1180;
        window.Height = 720;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        return window;
    }

    private static void Wait(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        WpfTestHost.Settle();
    }

    private static IEnumerable<UIElement> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is UIElement element) yield return element;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
