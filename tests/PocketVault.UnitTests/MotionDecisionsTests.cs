// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// As decisões de movimento de 2026-12-19: aviso a subir do canto, logótipo que respira, botão premido, realce a 120 ms, cartão
/// de idioma, deslize entre passos, cascata da pré-visualização, visto no cabeçalho, véu do editor e a opção própria
/// «Reduzir animações». Só se verifica lógica e estrutura (valores, relógios, XAML); não se afirma como «parece» a correr.
/// </summary>
public sealed class MotionDecisionsTests
{
    private static void WithMotion(bool enabled, Action body) => WpfTestHost.Run(() =>
    {
        MotionPolicy.OverrideForTests(enabled);
        try { body(); }
        finally { MotionPolicy.OverrideForTests(null); }
    });

    private static void InWindow(FrameworkElement content, Action body)
    {
        var window = new Window { Content = content, Left = -20000, Top = -20000, Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        try { WpfTestHost.Settle(); body(); }
        finally { window.Close(); }
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        WpfTestHost.Settle();
    }

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([RepoRoot(), "src", "PocketVault.App", .. parts]));

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return directory.FullName;
    }

    // ----- 1. Avisos -----

    [Fact]
    public void ASuccessToastStaysOnScreenFor2500MsAndAWarningStaysLonger()
    {
        Assert.Equal(2500, MotionPolicy.ToastVisibleMs);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), ToastPresenter.SuccessLifetime);
        Assert.True(ToastPresenter.WarningLifetime > ToastPresenter.SuccessLifetime);
    }

    [Fact]
    public void TheToastRisesFromBelowWithAFadeAndTheMainWindowAnchorsItBottomRight()
    {
        Assert.InRange(MotionPolicy.ToastMs, 150, 250);
        WithMotion(true, () =>
        {
            var toast = new Border();
            var animations = Choreography.BuildToastIn(toast).Children.Cast<DoubleAnimation>().ToList();
            Assert.Equal(2, animations.Count);
            var fade = animations.Single(a => ReferenceEquals(Storyboard.GetTarget(a), toast));
            Assert.Equal(0, fade.From); Assert.Equal(1, fade.To);
            var rise = animations.Single(a => Storyboard.GetTarget(a) is TranslateTransform);
            Assert.Equal(MotionPolicy.ToastRise, rise.From); // parte de baixo (Y positivo) e sobe
            Assert.Equal(0, rise.To);
            Assert.All(animations, a => { Assert.Equal(TimeSpan.FromMilliseconds(MotionPolicy.ToastMs), a.Duration.TimeSpan); Assert.Equal(FillBehavior.Stop, a.FillBehavior); });
        });
        var xaml = Source("MainWindow.xaml");
        var host = xaml[xaml.IndexOf("x:Name=\"ToastHost\"", StringComparison.Ordinal)..];
        host = host[..host.IndexOf('>', StringComparison.Ordinal)];
        Assert.Contains("HorizontalAlignment=\"Right\"", host);
        Assert.Contains("VerticalAlignment=\"Bottom\"", host);
        Assert.Contains("Choreography.ToastIn(ToastHost)", Source("MainWindow.xaml.cs"));
    }

    // ----- 2. Logótipo que respira -----

    [Fact]
    public void TheLogoBreathsOnA4SecondCycleInALoopAndSubtly()
    {
        Assert.Equal(4000, MotionPolicy.BreathCycleMs);
        Assert.InRange(MotionPolicy.BreathPeakScale, 1.01, 1.06);
        Assert.InRange(MotionPolicy.BreathLowOpacity, 0.75, 0.95);
        WithMotion(true, () =>
        {
            var board = LogoBreath.BuildBreath(new Image());
            Assert.Equal(RepeatBehavior.Forever, board.RepeatBehavior);
            Assert.Equal(3, board.Children.Count); // escala X, escala Y, opacidade
            Assert.All(board.Children.Cast<DoubleAnimation>(), a =>
            {
                Assert.True(a.AutoReverse);
                Assert.Equal(TimeSpan.FromMilliseconds(MotionPolicy.BreathCycleMs / 2), a.Duration.TimeSpan); // ida + volta = 4 s
            });
        });
    }

    [Fact]
    public void TheLogoClockRunsOnlyWithMotionAndStopsWithoutLeavingOrphanClocks()
    {
        WithMotion(true, () =>
        {
            var logo = new Image { Width = 40, Height = 40 };
            InWindow(logo, () =>
            {
                var breath = new LogoBreath(logo);
                breath.Start();
                breath.Start(); // idempotente: um só relógio
                WpfTestHost.Settle();
                Assert.True(breath.IsRunning);
                Assert.True(IdleAnimationTests.DescribeEndlessClocks().Count == 1);

                breath.Stop();
                Wait(200); // o relógio parado só sai no tique seguinte
                Assert.False(breath.IsRunning);
                Assert.Empty(IdleAnimationTests.DescribeEndlessClocks());
                Assert.False(logo.HasAnimatedProperties);
                Assert.Equal(1, logo.Opacity);
                var scale = (ScaleTransform)((TransformGroup)logo.RenderTransform).Children[0];
                Assert.Equal(1, scale.ScaleX);
                breath.Stop(); // parar de novo não faz nada
            });
        });
        WithMotion(false, () =>
        {
            var logo = new Image { Width = 40, Height = 40 };
            InWindow(logo, () =>
            {
                var breath = new LogoBreath(logo);
                breath.Start();
                Assert.False(breath.IsRunning);
                Assert.Empty(IdleAnimationTests.DescribeEndlessClocks());
            });
        });
    }

    [Fact]
    public void TheLockScreenStartsTheBreathWhenShownAndStopsItWhenHiddenOrUnloaded()
    {
        var code = Source("Views", "LockedView.xaml.cs");
        Assert.Contains("new LogoBreath(LoginLogo)", code);
        Assert.Contains("_breath.Start()", code);
        Assert.Contains("_breath.Stop()", code);
        Assert.Contains("Unloaded += (_, _) => _breath.Stop()", code);
        Assert.Contains("if (!IsVisible) { _breath.Stop(); return; }", code);
    }

    // ----- 3. Botão principal premido -----

    [Fact]
    public void ThePrimaryButtonScalesTo98PercentIn80MsAndComesBack()
    {
        Assert.Equal(0.98, MotionPolicy.PressScale);
        Assert.Equal(80, MotionPolicy.PressMs);
        WithMotion(true, () =>
        {
            var button = new Button();
            PressMotion.Apply(button, pressed: true);
            var scale = (ScaleTransform)((TransformGroup)button.RenderTransform).Children[0];
            Assert.Equal(0.98, scale.ScaleX, 6);
            Assert.Equal(0.98, scale.ScaleY, 6);
            Assert.True(scale.HasAnimatedProperties);
            PressMotion.Apply(button, pressed: false);
            Assert.Equal(1, scale.ScaleX, 6);
        });
        WithMotion(false, () =>
        {
            var button = new Button();
            PressMotion.Apply(button, pressed: true);
            var scale = (ScaleTransform)((TransformGroup)button.RenderTransform).Children[0];
            Assert.Equal(1, scale.ScaleX);
            Assert.False(scale.HasAnimatedProperties);
        });
        var components = Source("Themes", "Components.xaml");
        var primary = components[components.IndexOf("x:Key=\"Pv.Button.Primary\"", StringComparison.Ordinal)..];
        Assert.Contains("p:PressMotion.IsEnabled", primary[..primary.IndexOf("</Style>", StringComparison.Ordinal)]);
    }

    [Fact]
    public void ThePressedPrimaryButtonSettlesWithNoClockLeft()
    {
        WithMotion(true, () =>
        {
            var button = new Button { Width = 80, Height = 30 };
            InWindow(button, () =>
            {
                PressMotion.Apply(button, pressed: true);
                PressMotion.Apply(button, pressed: false);
                Wait(300);
                var scale = (ScaleTransform)((TransformGroup)button.RenderTransform).Children[0];
                Assert.False(scale.HasAnimatedProperties);
                Assert.Equal(1, scale.ScaleX);
            });
        });
    }

    // ----- 4. Realce ao passar o rato -----

    [Fact]
    public void TheHoverFillFadesIn120MsWithoutElevationAndSnapsWithReducedMotion()
    {
        Assert.Equal(120, MotionPolicy.HoverMs);
        WithMotion(true, () =>
        {
            var fill = new Border { Opacity = 0 };
            HoverMotion.Fade(fill, visible: true);
            Assert.Equal(1.0, (double)fill.GetAnimationBaseValue(UIElement.OpacityProperty)); // o valor final é o de base
            Assert.True(fill.HasAnimatedProperties);
            Assert.Null(fill.Effect);
            Assert.Same(Transform.Identity, fill.RenderTransform); // sem elevação nem deslocação
            HoverMotion.Fade(fill, visible: false);
            Assert.Equal(0.0, (double)fill.GetAnimationBaseValue(UIElement.OpacityProperty));
        });
        WithMotion(false, () =>
        {
            var fill = new Border { Opacity = 0 };
            HoverMotion.Fade(fill, visible: true);
            Assert.Equal(1, fill.Opacity);
            Assert.False(fill.HasAnimatedProperties);
            HoverMotion.Fade(fill, visible: false);
            Assert.Equal(0, fill.Opacity);
            Assert.False(fill.HasAnimatedProperties);
        });
    }

    [Fact]
    public void EveryCardAndRowTemplateUsesTheHoverFillInsteadOfAnImmediateBackground()
    {
        foreach (var view in new[] { "FavoritesView", "BackupsView", "DocumentsView", "NotesView", "CategoriesView" })
        {
            var xaml = Source("Views", view + ".xaml");
            Assert.Contains("x:Name=\"HoverFill\"", xaml);
            Assert.Contains("p:HoverMotion.IsEnabled", xaml);
            Assert.DoesNotContain("<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter Property=\"Background\"", xaml);
        }
        var components = Source("Themes", "Components.xaml");
        var radio = components[components.IndexOf("x:Key=\"Pv.RadioCard\"", StringComparison.Ordinal)..];
        radio = radio[..radio.IndexOf("</Style>", StringComparison.Ordinal)];
        Assert.Contains("x:Name=\"HoverFill\"", radio);
        Assert.Contains("p:HoverMotion.IsEnabled", radio);
    }

    // ----- 5. Cartão de idioma -----

    [Fact]
    public void TheChosenLanguageCardRises4PxWithALightSpringAndAdvancesOnlyAfterwards()
    {
        Assert.Equal(4, MotionPolicy.PickRise);
        Assert.InRange(MotionPolicy.PickMs, 150, 350);
        WithMotion(true, () =>
        {
            var card = new Border { Width = 100, Height = 60, Background = Brushes.Gray };
            var rise = Assert.Single(Choreography.BuildPickCard(card).Children.Cast<DoubleAnimation>());
            Assert.Equal(0, rise.From);
            Assert.Equal(-4, rise.To);
            Assert.IsType<BackEase>(rise.EasingFunction); // mola leve
            InWindow(card, () =>
            {
                var advanced = false;
                Choreography.PickCard(card, () => advanced = true);
                Assert.False(advanced, "Avança antes de a subida acabar.");
                for (var i = 0; i < 100 && !advanced; i++) Wait(50); // até 5 s: a máquina pode estar ocupada
                Assert.True(advanced);
                Choreography.ResetPick(card);
                var translate = (TranslateTransform)((TransformGroup)card.RenderTransform).Children[1];
                Assert.Equal(0, translate.Y);
                Assert.False(card.HasAnimatedProperties);
            });
        });
        WithMotion(false, () =>
        {
            var card = new Border();
            var advanced = false;
            Choreography.PickCard(card, () => advanced = true);
            Assert.True(advanced);
            Assert.False(card.HasAnimatedProperties);
            Assert.Same(Transform.Identity, card.RenderTransform); // sem movimento não sobe nem cria transformações
        });
        var xaml = Source("Views", "LockedView.xaml");
        Assert.Contains("Click=\"LanguageCard_Click\"", xaml);
        Assert.DoesNotContain("Command=\"{Binding ChooseLanguageCommand}\"", xaml);
        Assert.Contains("Choreography.PickCard(", Source("Views", "LockedView.xaml.cs"));
    }

    // ----- 6. Deslize entre passos -----

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(2, 3, 1)]
    [InlineData(3, 2, -1)]
    [InlineData(2, 1, -1)]
    [InlineData(2, 2, 0)]
    [InlineData(0, 1, 0)]
    public void TheStepSlideGoesRightWhenAdvancingAndLeftWhenGoingBack(int from, int to, int expected) =>
        Assert.Equal(expected, MotionPolicy.StepDirection(from, to));

    [Fact]
    public void AStepSlideIsThePageChoreographyAt220MsAndNothingWithReducedMotion()
    {
        Assert.Equal(MotionPolicy.PageSlideMs, MotionPolicy.StepSlideMs);
        Assert.Equal(220, MotionPolicy.StepSlideMs);
        WithMotion(true, () =>
        {
            var step = new Border { Width = 50, Height = 20, Background = Brushes.Gray };
            InWindow(step, () =>
            {
                Choreography.StepIn(step, 1, 2);
                Assert.True(step.HasAnimatedProperties);
                Wait(MotionPolicy.StepSlideMs + 300);
                Assert.False(step.HasAnimatedProperties);
                Assert.Equal(1, step.Opacity);
                Choreography.StepIn(step, 2, 2); // sem mudança de passo não anima
                Assert.False(step.HasAnimatedProperties);
            });
        });
        WithMotion(false, () =>
        {
            var step = new Border { Width = 50, Height = 20 };
            InWindow(step, () =>
            {
                Choreography.StepIn(step, 1, 2);
                Choreography.StepIn(step, 3, 2);
                WpfTestHost.Settle();
                Assert.False(step.HasAnimatedProperties);
                Assert.Equal(1, step.Opacity);
            });
        });
        foreach (var file in new[] { "RecoveryKitSetupView.xaml.cs", "RecoveryKitDialog.xaml.cs" })
            Assert.Contains("Choreography.StepIn(", Source("Views", file));
    }

    // ----- 7. Cascata da pré-visualização do Importar -----

    [Fact]
    public void TheImportPreviewCascadesOnlyTheFirstTenRowsAt20MsApart()
    {
        Assert.Equal(10, MotionPolicy.CascadeMaxItems);
        Assert.Equal(20, MotionPolicy.CascadeStaggerMs);
        WithMotion(true, () =>
            Assert.Equal(10, Enumerable.Range(0, 100).Count(i => Choreography.BuildCascadeIn(new Border(), i) is not null)));
        var xaml = Source("Views", "ImportView.xaml");
        var preview = xaml[xaml.IndexOf("x:Name=\"PreviewList\"", StringComparison.Ordinal)..];
        preview = preview[..preview.IndexOf("</ListBox>", StringComparison.Ordinal)];
        Assert.Contains("p:ListCascade.IsEnabled", preview);
    }

    // ----- 8. Visto de sucesso no cabeçalho -----

    [Fact]
    public void TheSuccessCheckAlsoDrawsInTheImportResultAndTheBackupSummaryHeaders()
    {
        Assert.Contains("x:Name=\"ResultCheck\"", Source("Views", "ImportView.xaml"));
        Assert.Contains("Choreography.DrawCheck(ResultCheck)", Source("Views", "ImportView.xaml.cs"));
        Assert.Contains("x:Name=\"LatestCheck\"", Source("Views", "BackupsView.xaml"));
        Assert.Contains("Choreography.DrawCheck(LatestCheck)", Source("Views", "BackupsView.xaml.cs"));
        Assert.Contains("event EventHandler? BackupCreated", Source("Presentation", "BackupsViewModel.cs"));
        Assert.Contains("BackupCreated?.Invoke", Source("Presentation", "BackupsViewModel.cs"));
        Assert.Contains("BackupCreated?.Invoke", Source("Presentation", "BackupsViewModel.Presentation.cs"));
        Assert.Contains("Choreography.DrawCheck(ToastIcon)", Source("MainWindow.xaml.cs")); // e no aviso
    }

    // ----- 9. Véu do editor -----

    [Fact]
    public void TheEntryEditorSheetHasABlackScrimAt40PercentThatFadesIn()
    {
        Assert.Equal(0.4, MotionPolicy.EditorScrimOpacity);
        var palette = Source("Themes", "VaultPalette.xaml");
        var brush = palette[palette.IndexOf("x:Key=\"Pv.Scrim.Editor\"", StringComparison.Ordinal)..];
        brush = brush[..brush.IndexOf("/>", StringComparison.Ordinal)];
        Assert.Contains("Color=\"#000000\"", brush);
        Assert.Contains("Opacity=\"0.4\"", brush);
        var xaml = Source("MainWindow.xaml");
        var layer = xaml[xaml.IndexOf("x:Name=\"EditorLayer\"", StringComparison.Ordinal)..];
        Assert.Contains("Background=\"{StaticResource Pv.Scrim.Editor}\"", layer[..layer.IndexOf('>', StringComparison.Ordinal)]);
        Assert.Contains("Choreography.SheetIn(EditorLayer, EditorDialog)", Source("MainWindow.xaml.cs")); // o véu aparece com fade
        WithMotion(true, () =>
        {
            var fade = Choreography.BuildSheetIn(new Grid(), new Border()).Children.Cast<DoubleAnimation>().First();
            Assert.Equal(0, fade.From); Assert.Equal(1, fade.To);
        });
    }

    // ----- 10. «Reduzir animações» -----

    [Theory]
    [InlineData(false, true, 2, true)]
    [InlineData(true, true, 2, false)]   // a opção própria desliga, mesmo com o Windows a animar
    [InlineData(false, false, 2, false)] // o Windows desliga
    [InlineData(false, true, 0, false)]   // renderização por software
    [InlineData(true, false, 0, false)]
    public void AnyOfTheThreeSwitchesTurnsMotionOff(bool userReduces, bool systemAnimations, int tier, bool expected) =>
        Assert.Equal(expected, MotionPolicy.Decide(userReduces, systemAnimations, tier));

    private sealed class MemoryStore(bool? initial) : IMotionPreferenceStore
    {
        public bool? Saved = initial;
        public bool? Load() => Saved;
        public void Save(bool reduceAnimations) => Saved = reduceAnimations;
    }

    [Fact]
    public void TheOwnOptionTurnsEveryMotionOffIndependentlyOfWindowsAndIsStored()
    {
        WpfTestHost.Run(() =>
        {
            var store = new MemoryStore(null);
            try
            {
                MotionPolicy.OverrideForTests(null); // decide a política real: só a opção própria é fixada
                MotionPolicy.Initialize(store);
                Assert.False(MotionPolicy.UserReducesMotion);

                MotionPolicy.SetUserReducesMotion(true);
                Assert.True(store.Saved);
                Assert.False(MotionPolicy.IsEnabled);

                // Tudo o que é deslize, mola ou pulso fica desligado.
                Assert.Equal(0, MotionPolicy.PageSlideOffset(1));
                Assert.Null(MotionPolicy.CascadeDelay(0));
                Assert.IsType<CubicEase>(MotionPolicy.Spring);
                var button = new Button();
                PressMotion.Apply(button, pressed: true);
                Assert.Equal(1, ((ScaleTransform)((TransformGroup)button.RenderTransform).Children[0]).ScaleX);
                var fill = new Border { Opacity = 0 };
                HoverMotion.Fade(fill, visible: true);
                Assert.False(fill.HasAnimatedProperties);
                var toast = new Border { Width = 50, Height = 20 };
                InWindow(toast, () =>
                {
                    Choreography.ToastIn(toast);
                    Choreography.StepIn(toast, 1, 2);
                    Choreography.Pulse(toast);
                    Choreography.SlideIn(toast, 1);
                    WpfTestHost.Settle();
                    Assert.False(toast.HasAnimatedProperties);
                });
                Assert.False(new LogoBreathProbe().StartsWithOwnOption());
                var advanced = false;
                Choreography.PickCard(toast, () => advanced = true);
                Assert.True(advanced);

                MotionPolicy.SetUserReducesMotion(false);
                Assert.False(store.Saved);
                Assert.False(MotionPolicy.UserReducesMotion);
            }
            finally
            {
                MotionPolicy.Initialize(null);
                MotionPolicy.OverrideForTests(null);
            }
        });
    }

    private sealed class LogoBreathProbe
    {
        public bool StartsWithOwnOption()
        {
            var breath = new LogoBreath(new Image());
            breath.Start();
            return breath.IsRunning;
        }
    }

    [Fact]
    public void TheStoredOptionRoundTripsAndABadFileMeansAnimationsOn()
    {
        var directory = Directory.CreateTempSubdirectory("pv-motion-");
        try
        {
            var path = Path.Combine(directory.FullName, "config", "motion.json");
            var file = new JsonMotionPreferenceFile(path);
            Assert.Null(file.Load()); // sem ficheiro
            file.Save(true);
            Assert.True(file.Load());
            file.Save(false);
            Assert.False(file.Load());
            File.WriteAllText(path, "{ não é json");
            Assert.Null(file.Load());
            File.WriteAllText(path, new string(' ', 5000));
            Assert.Null(file.Load()); // demasiado grande
            MotionPolicy.Initialize(file);
            Assert.False(MotionPolicy.UserReducesMotion);
        }
        finally
        {
            MotionPolicy.Initialize(null);
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void TheSettingsOfferTheOptionInBothLanguagesAndTheShellExposesIt()
    {
        var settings = Source("Views", "SettingsView.xaml");
        Assert.Contains("IsChecked=\"{Binding ReduceAnimations}\"", settings);
        Assert.Contains("Pv.Switch", settings[settings.IndexOf("ReduceAnimationsSwitch", StringComparison.Ordinal)..][..300]);
        Assert.Contains("<value>Reduzir animações</value>", Source("Localization", "Strings.resx"));
        Assert.Contains("<value>Reduce animations</value>", Source("Localization", "Strings.en.resx"));
        Assert.Contains("MotionPolicy.SetUserReducesMotion(value)", Source("ShellViewModel.Appearance.cs"));
        Assert.Contains("MotionPolicy.Initialize(CompositionRoot.MotionPreference())", Source("App.xaml.cs"));
        Assert.Contains("\"motion.json\"", Source("CompositionRoot.cs"));
        Assert.DoesNotContain("Microsoft.Win32", Source("Presentation", "MotionPreference.cs"));
    }

    [Fact]
    public void TheShellPropertyWritesThroughToThePolicyAndRaisesTheChange()
    {
        WpfTestHost.Run(() =>
        {
            var store = new MemoryStore(null);
            var fixture = new PresentationFixture();
            try
            {
                MotionPolicy.Initialize(store);
                var raised = new List<string?>();
                fixture.Shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
                fixture.Shell.ReduceAnimations = true;
                Assert.True(fixture.Shell.ReduceAnimations);
                Assert.True(MotionPolicy.UserReducesMotion);
                Assert.True(store.Saved);
                Assert.Contains(nameof(PocketVault.App.ShellViewModel.ReduceAnimations), raised);
                fixture.Shell.ReduceAnimations = false;
                Assert.False(MotionPolicy.UserReducesMotion);
            }
            finally
            {
                MotionPolicy.Initialize(null);
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }
}
