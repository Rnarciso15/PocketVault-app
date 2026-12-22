// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// Em repouso não pode haver animações sem fim. Um indicador de operação só existe enquanto a
/// operação decorre.
/// </summary>
/// <remarks>
/// Protege contra quinze <c>ProgressRing</c> invisíveis com storyboards <c>Forever</c> que faziam o WPF
/// desenhar sem ninguém tocar na janela (docs/performance-optimization-20260915.md). A contagem lê por
/// reflexão a árvore de relógios do WPF (onde uma animação escondida continua viva) e cada teste prova
/// primeiro que a sonda vê um spinner ativo. A janela é mostrada fora do ecrã: sem PresentationSource
/// os templates não arrancam as animações.
/// </remarks>
public sealed class IdleAnimationTests
{
    [Fact]
    public void TheShellAtRestRunsNoEndlessAnimationOnAnyPage()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(true);
            var fixture = new PresentationFixture();
            var window = OffscreenWindow(new PocketVault.App.MainWindow { DataContext = fixture.Shell });
            try
            {
                WaitFor(TimeSpan.FromMilliseconds(1200));
                AssertAtRest(window, "bloqueado", expectLogoBreath: true);

                ProveTheProbeSeesASpinner(window, baseline: 1);

                WpfTestHost.Pump(fixture.UnlockAsync());
                foreach (var page in new[] { "Acesso rápido", "Favoritos", "Categorias", "Gerador", "Backups", "Importar", "Segurança", "Notas", "Documentos", "Atalhos" })
                {
                    WpfTestHost.Pump(fixture.Shell.NavigateAsync(page));
                    WaitFor(TimeSpan.FromMilliseconds(400));
                    AssertAtRest(window, page);
                }

                WpfTestHost.Pump(fixture.Shell.LockAsync());
                WaitFor(TimeSpan.FromMilliseconds(600));
                AssertAtRest(window, "bloqueado outra vez", expectLogoBreath: true);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    [Fact]
    public void ABusyButtonCreatesItsSpinnerOnlyWhileBusy()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(true);
            var content = new PocketVault.App.Views.BusyButtonContent { Text = "Guardar", BusyText = "A guardar..." };
            var window = OffscreenWindow(new Window { Content = new Button { Content = content, Width = 200, Height = 40 } });
            try
            {
                WpfTestHost.Settle();
                Assert.Empty(FindVisualChildren<Spinner>(window));
                var idleClocks = DescribeEndlessClocks();
                Assert.True(idleClocks.Count == 0, $"Relógios sem fim antes da operação: {string.Join(" | ", idleClocks)}");

                content.IsBusy = true;
                WpfTestHost.Settle();
                var spinner = Assert.Single(FindVisualChildren<Spinner>(window));
                Assert.True(spinner.IsAnimating);
                Assert.True(EndlessClocks() >= 1, "A sonda não viu a animação do spinner ativo.");

                content.IsBusy = false;
                WpfTestHost.Settle();
                Assert.Empty(FindVisualChildren<Spinner>(window));
                Assert.False(spinner.IsAnimating);
                Assert.Equal(0, EndlessClocks());
            }
            finally
            {
                window.Close();
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    [Fact]
    public void ASpinnerLeftInTheTreeStopsWhenHidden()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(true);
            var spinner = new Spinner();
            var window = OffscreenWindow(new Window { Content = spinner });
            try
            {
                WpfTestHost.Settle();
                Assert.True(spinner.IsAnimating);
                Assert.True(EndlessClocks() >= 1);

                spinner.Visibility = Visibility.Collapsed;
                WpfTestHost.Settle();
                Assert.False(spinner.IsAnimating);
                var endless = DescribeEndlessClocks();
                Assert.True(endless.Count == 0, $"Relógios sem fim inesperados com animações desligadas: {string.Join(" | ", endless)}");

                spinner.Visibility = Visibility.Visible;
                WpfTestHost.Settle();
                Assert.True(spinner.IsAnimating);
            }
            finally
            {
                window.Close();
                WpfTestHost.Settle();
                Assert.False(spinner.IsAnimating);
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    [Fact]
    public void WithAnimationsOffTheSpinnerIsDrawnStill()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(false);
            var spinner = new Spinner();
            var window = OffscreenWindow(new Window { Content = spinner });
            try
            {
                WpfTestHost.Settle();
                Assert.False(spinner.IsAnimating);
                var endless = DescribeEndlessClocks();
                Assert.True(endless.Count == 0, $"Relógios sem fim inesperados com animações desligadas: {string.Join(" | ", endless)}");
            }
            finally
            {
                window.Close();
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    private static void ProveTheProbeSeesASpinner(Window window, int baseline = 0)
    {
        var probe = new BusyIndicator { IsActive = true };
        var host = (Panel)((FrameworkElement)window.Content);
        host.Children.Add(probe);
        WpfTestHost.Settle();
        Assert.True(EndlessClocks() > baseline, "A sonda não viu o spinner de controlo; um zero depois disto não provaria nada.");
        probe.IsActive = false;
        host.Children.Remove(probe);
        WpfTestHost.Settle();
        Assert.Equal(baseline, EndlessClocks());
    }

    /// <summary>
    /// <paramref name="expectLogoBreath"/>: no ecrã de bloqueio o logótipo «respira» (decisão de produto), por isso há exatamente um
    /// relógio sem fim, o do <c>LogoBreath</c>, e a vista diz que o tem; em qualquer outro estado não pode haver nenhum.
    /// </summary>
    private static void AssertAtRest(Window window, string where, bool expectLogoBreath = false)
    {
        var locked = (PocketVault.App.Views.LockedView)window.FindName("LockedLayer");
        Assert.True(locked.IsLogoBreathing == expectLogoBreath, $"Logótipo a respirar = {locked.IsLogoBreathing} em ({where}).");
        var rings = FindVisualChildren<Wpf.Ui.Controls.ProgressRing>(window);
        Assert.True(rings.Count == 0, $"{rings.Count} ProgressRing na árvore em repouso ({where}).");
        var spinners = FindVisualChildren<Spinner>(window);
        Assert.True(spinners.Count == 0, $"{spinners.Count} spinners na árvore em repouso ({where}).");
        var endless = DescribeEndlessClocks();
        var allowed = expectLogoBreath ? 1 : 0;
        Assert.True(endless.Count == allowed, $"{endless.Count} animações sem fim ativas em repouso ({where}), esperadas {allowed}: {string.Join(" | ", endless)}");
    }

    private static Window OffscreenWindow(Window window)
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

    private static void WaitFor(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        WpfTestHost.Settle();
    }

    /// <summary>Relógios com repetição sem fim que não estão parados, em toda a árvore de tempo do WPF.</summary>
    internal static int EndlessClocks() => DescribeEndlessClocks().Count;

    /// <summary>
    /// Todos os relógios em estado ativo, finitos ou não. Um relógio ativo é o que obriga o WPF a
    /// desenhar frames; um que acabou e segura o valor final (HoldEnd) não pede frame nenhum.
    /// </summary>
    internal static List<string> DescribeActiveClocks()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var mediaContextType = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
        var from = mediaContextType.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(Dispatcher)])!;
        var mediaContext = from.Invoke(null, [Dispatcher.CurrentDispatcher])!;
        var timeManager = mediaContextType.GetField("_timeManager", instance)!.GetValue(mediaContext)!;
        var root = (Clock)timeManager.GetType().GetField("_timeManagerClock", instance)!.GetValue(timeManager)!;

        var seen = new HashSet<Clock>(ReferenceEqualityComparer.Instance);
        var found = new List<string>();
        void Walk(Clock clock)
        {
            if (!seen.Add(clock)) return;
            if (!ReferenceEquals(clock, root) && clock.CurrentState == ClockState.Active && clock is not ClockGroup)
                found.Add($"{clock.Timeline?.GetType().Name} {Storyboard.GetTargetProperty(clock.Timeline)?.Path} dur={clock.Timeline?.Duration} repeat={clock.Timeline?.RepeatBehavior}");
            if (clock is ClockGroup group) foreach (var child in group.Children) Walk(child);
        }
        Walk(root);
        if (root.GetType().GetField("_rootChildren", instance)?.GetValue(root) is IEnumerable weakChildren)
            foreach (var entry in weakChildren)
                if (entry is WeakReference { Target: Clock child }) Walk(child);
        return found;
    }

    /// <summary>Cada relógio sem fim ativo, descrito: tipo de timeline, propriedade animada, duração. A mensagem de uma falha tem de dizer o quê, não só quantos.</summary>
    internal static List<string> DescribeEndlessClocks()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var mediaContextType = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
        var from = mediaContextType.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(Dispatcher)])!;
        var mediaContext = from.Invoke(null, [Dispatcher.CurrentDispatcher])!;
        var timeManager = mediaContextType.GetField("_timeManager", instance)!.GetValue(mediaContext)!;
        var root = (Clock)timeManager.GetType().GetField("_timeManagerClock", instance)!.GetValue(timeManager)!;

        var seen = new HashSet<Clock>(ReferenceEqualityComparer.Instance);
        var found = new List<string>();
        void Walk(Clock clock)
        {
            if (!seen.Add(clock)) return;
            if (!ReferenceEquals(clock, root) && clock.CurrentState != ClockState.Stopped && clock.Timeline?.RepeatBehavior == RepeatBehavior.Forever)
                found.Add($"{clock.Timeline.GetType().Name} {Storyboard.GetTargetProperty(clock.Timeline)?.Path} {Storyboard.GetTargetName(clock.Timeline)} dur={clock.Timeline.Duration} state={clock.CurrentState}");
            if (clock is ClockGroup group) foreach (var child in group.Children) Walk(child);
        }
        Walk(root);
        if (root.GetType().GetField("_rootChildren", instance)?.GetValue(root) is IEnumerable weakChildren)
            foreach (var entry in weakChildren)
                if (entry is WeakReference { Target: Clock child }) Walk(child);
        return found;
    }

    private static List<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        var found = new List<T>();
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) found.Add(match);
            found.AddRange(FindVisualChildren<T>(child));
        }
        return found;
    }
}
