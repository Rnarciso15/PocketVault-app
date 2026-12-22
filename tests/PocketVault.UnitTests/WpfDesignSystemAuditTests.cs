// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml.Linq;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// Auditoria da interface WPF contra o design system (docs/wpf-design-system-audit-2026-11-10.md).
/// </summary>
/// <remarks>
/// Três famílias: contraste (pares realmente desenhados, fórmulas WCAG 2.x, sobre os recursos do tema), estado e
/// alvo (estilo real e peças do template) e «guarda» (lê os XAML para impedir literais de cor, ícones de
/// outra família ou controlos sem estilo). Só dados sintéticos.
/// </remarks>
public sealed class WpfDesignSystemAuditTests
{
    private const double Text = 4.5;      // WCAG 1.4.3, texto normal
    private const double NonText = 3.0;   // WCAG 1.4.11, componentes e estados

    [Theory]
    // Texto sobre as superfícies da aplicação.
    [InlineData("Pv.Text1", "Pv.Bg", Text)]
    [InlineData("Pv.Text1", "Pv.Surface1", Text)]
    [InlineData("Pv.Text1", "Pv.Surface2", Text)]
    [InlineData("Pv.Text1", "Pv.Surface3", Text)]
    [InlineData("Pv.Text1", "Pv.Surface4", Text)]
    [InlineData("Pv.Text1", "Pv.Field", Text)]
    [InlineData("Pv.Text2", "Pv.Bg", Text)]
    [InlineData("Pv.Text2", "Pv.Surface1", Text)]
    [InlineData("Pv.Text2", "Pv.Surface2", Text)]
    [InlineData("Pv.Text2", "Pv.Surface3", Text)]
    [InlineData("Pv.Text2", "Pv.Surface4", Text)]
    [InlineData("Pv.Text3", "Pv.Bg", Text)]
    [InlineData("Pv.Text3", "Pv.Surface1", Text)]
    [InlineData("Pv.Text3", "Pv.Surface2", Text)]
    [InlineData("Pv.Text3", "Pv.Field", Text)]
    [InlineData("Pv.Text1", "Pv.AccentSubtle", Text)]
    [InlineData("Pv.Text2", "Pv.AccentSubtle", Text)]
    [InlineData("Pv.Text3", "Pv.AccentSubtle", Text)]
    // Acento e estados como texto ou ícone sobre as superfícies e sobre o seu próprio fundo subtil.
    [InlineData("Pv.Accent", "Pv.Bg", Text)]
    [InlineData("Pv.Accent", "Pv.Surface1", Text)]
    [InlineData("Pv.Accent", "Pv.AccentSubtle", Text)]
    [InlineData("Pv.Success", "Pv.Surface1", Text)]
    [InlineData("Pv.Success", "Pv.SuccessSubtle", Text)]
    [InlineData("Pv.Warning", "Pv.Surface1", Text)]
    [InlineData("Pv.Warning", "Pv.WarningSubtle", Text)]
    [InlineData("Pv.Danger", "Pv.Surface1", Text)]
    [InlineData("Pv.Danger", "Pv.DangerSubtle", Text)]
    [InlineData("Pv.Danger", "Pv.DangerPressed", Text)]
    [InlineData("Pv.Info", "Pv.Surface1", Text)]
    [InlineData("Pv.Info", "Pv.InfoSubtle", Text)]
    [InlineData("Pv.Text1", "Pv.SuccessSubtle", Text)]
    [InlineData("Pv.Text2", "Pv.WarningSubtle", Text)]
    [InlineData("Pv.Text2", "Pv.DangerSubtle", Text)]
    [InlineData("Pv.Text2", "Pv.InfoSubtle", Text)]
    // Texto sobre os botões cheios, em repouso, hover e premido.
    [InlineData("Pv.OnAccent", "Pv.PrimaryFill", Text)]
    [InlineData("Pv.OnAccent", "Pv.PrimaryHover", Text)]
    [InlineData("Pv.OnAccent", "Pv.AccentPressed", Text)]
    [InlineData("Pv.OnAccent", "Pv.DangerFill", Text)]
    [InlineData("Pv.OnAccent", "Pv.DangerFillHover", Text)]
    [InlineData("Pv.OnAccent", "Pv.DangerFillPressed", Text)]
    // Componentes: contorno dos campos, anel de foco e fundo da seleção.
    [InlineData("Pv.BorderStrong", "Pv.Bg", NonText)]
    [InlineData("Pv.BorderStrong", "Pv.Surface1", NonText)]
    [InlineData("Pv.BorderStrong", "Pv.Field", NonText)]
    [InlineData("Pv.FocusRing", "Pv.Bg", NonText)]
    [InlineData("Pv.FocusRing", "Pv.Surface1", NonText)]
    [InlineData("Pv.FocusRing", "Pv.Surface2", NonText)]
    [InlineData("Pv.FocusRing", "Pv.Surface3", NonText)]
    [InlineData("Pv.FocusRing", "Pv.PrimaryFill", NonText)]
    [InlineData("Pv.FocusRing", "Pv.DangerFill", NonText)]
    [InlineData("Pv.Accent", "Pv.Surface1", NonText)]
    // O selo de atualização (texto escuro sobre o acento) e o ponto da opção escolhida.
    [InlineData("Pv.Bg", "Pv.Accent", Text)]
    [InlineData("Pv.AccentSubtle", "Pv.Accent", Text)]
    public void TokenPairsMeetWcagContrast(string foreground, string background, double minimum)
    {
        WpfTestHost.Run(() =>
        {
            var ratio = Contrast(ColourOf(foreground), ColourOf(background));
            Assert.True(ratio >= minimum, $"{foreground} sobre {background} = {ratio:F2}:1; mínimo {minimum}:1.");
        });
    }

    [Fact]
    public void CodeHighlightingUsesThemeTokensAndKeepsNormalTextContrast()
    {
        WpfTestHost.Run(() =>
        {
            var block = new TextBlock();
            HighlightedCode.SetLanguage(block, "csharp");
            HighlightedCode.SetSource(block, "// nota\nvar texto = \"abc\"; return 42;");

            var runs = block.Inlines.OfType<Run>().ToList();
            Assert.NotEmpty(runs);
            var surface = ColourOf("Pv.Surface1"); // o fundo do bloco de código nas notas
            foreach (var run in runs.Where(r => r.Text.Trim().Length > 0))
            {
                var colour = ((SolidColorBrush)run.Foreground).Color;
                var ratio = Contrast(colour, surface);
                Assert.True(ratio >= Text, $"«{run.Text.Trim()}» {colour} sobre a superfície do bloco = {ratio:F2}:1.");
            }

            // O comentário e o texto simples vêm dos tokens, não de literais da paleta anterior.
            Assert.Equal(ColourOf("Pv.Text3"), ((SolidColorBrush)runs.First(r => r.Text.Contains("// nota")).Foreground).Color);
            Assert.Equal(ColourOf("Pv.Text1"), ((SolidColorBrush)runs.First(r => r.Text.Contains("texto")).Foreground).Color);
        });
    }

    [Fact]
    public void MarkdownPreviewTakesItsColoursFromTheCurrentTheme()
    {
        WpfTestHost.Run(() =>
        {
            var document = MarkdownFlowDocument.Render("Texto com `código`.\n\n```csharp\nvar x = 1; // fim\n```",
                System.Windows.Application.Current.Resources);

            Assert.Equal(ColourOf("Pv.Text1"), ((SolidColorBrush)document.Foreground).Color);
            var code = document.Blocks.OfType<Paragraph>().Single(p => p.Background is not null && p.BorderThickness.Left > 0);
            Assert.Equal(ColourOf("Pv.Surface1"), ((SolidColorBrush)code.Background).Color);
            Assert.Equal(ColourOf("Pv.BorderSubtle"), ((SolidColorBrush)code.BorderBrush).Color);
        });
    }

    [Fact]
    public void TheSelectedRadioCardDotContrastsWithItsRing()
    {
        WpfTestHost.Run(() =>
        {
            var card = new RadioButton { Style = Style("Pv.RadioCard"), IsChecked = true, Content = "Opção" };
            Layout(card, new Size(320, 80));
            var ring = (System.Windows.Shapes.Shape)card.Template.FindName("Ring", card);
            var dot = (System.Windows.Shapes.Shape)card.Template.FindName("Dot", card);

            var ratio = Contrast(((SolidColorBrush)dot.Fill).Color, ((SolidColorBrush)ring.Fill).Color);
            Assert.True(ratio >= NonText, $"Ponto da opção escolhida sobre o anel = {ratio:F2}:1; mínimo {NonText}:1.");
        });
    }

    [Fact]
    public void TheTaskCheckBoxHasAtLeastA24PixelTarget()
    {
        WpfTestHost.Run(() =>
        {
            var check = new CheckBox { Style = Style("Pv.Check") };
            Layout(check, new Size(100, 100));
            // WCAG 2.2, critério 2.5.8 (nível AA): 24 x 24 px, salvo espaçamento equivalente.
            Assert.True(check.ActualWidth >= 24 && check.ActualHeight >= 24, $"{check.ActualWidth} x {check.ActualHeight}");
        });
    }

    /// <summary>
    /// Fitts (S5): o piso do rato no Desktop é 32 dp (PvDs.Size.TargetPointer). O botão pequeno cumpre-o mesmo
    /// quando uma vista lhe fixa uma altura ou largura menores; o desenho (ícone e cantos) não muda.
    /// </summary>
    [Theory]
    [InlineData("Pv.Button.Secondary", "Sm", true, 24, 24)]
    [InlineData("Pv.Button.Ghost", "Sm", true, 28, 28)]
    [InlineData("Pv.Button.Secondary", "Sm", false, 24, 30)]
    [InlineData("Pv.Button.Link", "Sm", false, 24, 28)]
    [InlineData("Pv.Button.Secondary", "Sm", true, double.NaN, double.NaN)]
    public void TheSmallButtonsKeepAPointerTargetOfAtLeast32(string styleKey, string size, bool iconOnly, double width, double height)
    {
        WpfTestHost.Run(() =>
        {
            var pointer = (double)System.Windows.Application.Current.FindResource("PvDs.Size.TargetPointer");
            Assert.Equal(32, pointer);
            var button = new Button { Style = Style(styleKey), Width = width, Height = height };
            Ui.SetSize(button, Enum.Parse<ControlSize>(size));
            if (iconOnly) Ui.SetIcon(button, (Geometry)System.Windows.Application.Current.FindResource("PvIcon.Copy"));
            else button.Content = "Copiar";
            Layout(button, new Size(300, 100));
            Assert.True(button.ActualWidth >= pointer && button.ActualHeight >= pointer, $"{button.ActualWidth} x {button.ActualHeight}");
        });
    }

    [Fact]
    public void TheButtonStyleTakesItsTargetFloorFromTheToken()
    {
        WpfTestHost.Run(() =>
        {
            var pointer = (double)System.Windows.Application.Current.FindResource("PvDs.Size.TargetPointer");
            var style = Style("Pv.Button");
            Assert.Equal(pointer, Setter(style, FrameworkElement.MinWidthProperty));
            Assert.Equal(pointer, Setter(style, FrameworkElement.MinHeightProperty));
        });
    }

    /// <summary>A área ampliada não se faz com efeitos nem cache: o tema continua sem DropShadow, blur ou BitmapCache.</summary>
    [Fact]
    public void TheComponentThemeDeclaresNoEffectsOrCaches()
    {
        var xaml = File.ReadAllText(Path.Combine(AppRoot(), "Themes", "Components.xaml"));
        Assert.DoesNotMatch(new Regex(@"<\s*(DropShadowEffect|BlurEffect|BitmapCache)|\.Effect|CacheMode"), xaml);
    }

    [Fact]
    public void ADisabledTaskCheckBoxDoesNotLookLikeAnEnabledOne()
    {
        WpfTestHost.Run(() =>
        {
            var enabled = new CheckBox { Style = Style("Pv.Check") };
            var disabled = new CheckBox { Style = Style("Pv.Check"), IsEnabled = false };
            Layout(enabled, new Size(100, 100));
            Layout(disabled, new Size(100, 100));

            var enabledBorder = ((SolidColorBrush)((Border)enabled.Template.FindName("Box", enabled)).BorderBrush).Color;
            var disabledBorder = ((SolidColorBrush)((Border)disabled.Template.FindName("Box", disabled)).BorderBrush).Color;
            Assert.NotEqual(enabledBorder, disabledBorder);
            Assert.Equal(ColourOf("Pv.BorderSubtle"), disabledBorder);
        });
    }

    [Theory]
    [InlineData("Pv.NavItem", typeof(Button))]
    [InlineData("Pv.RadioCard", typeof(RadioButton))]
    [InlineData("Pv.Disclosure", typeof(ToggleButton))]
    public void DisabledControlsUseTheDisabledTextToken(string styleKey, Type type)
    {
        WpfTestHost.Run(() =>
        {
            var control = (ContentControl)Activator.CreateInstance(type)!;
            control.Style = Style(styleKey);
            control.Content = "Rótulo";
            control.IsEnabled = false;
            Layout(control, new Size(240, 80));

            Assert.Equal(ColourOf("Pv.TextDisabled"), ((SolidColorBrush)control.Foreground).Color);
        });
    }

    [Fact]
    public void ADisabledSelectedRadioCardDropsTheAccentOutline()
    {
        WpfTestHost.Run(() =>
        {
            var card = new RadioButton { Style = Style("Pv.RadioCard"), IsChecked = true, IsEnabled = false, Content = "Opção" };
            Layout(card, new Size(320, 80));
            var outline = (Border)card.Template.FindName("Card", card);

            Assert.Equal(ColourOf("Pv.BorderSubtle"), ((SolidColorBrush)outline.BorderBrush).Color);
        });
    }

    [Fact]
    public void ThePressedNavItemChangesItsBackground()
    {
        WpfTestHost.Run(() =>
        {
            var nav = new Button { Style = Style("Pv.NavItem"), Content = "Entradas" };
            SetReadOnlyState(nav, typeof(ButtonBase), "IsPressed", true);
            Layout(nav, new Size(200, 40));

            var chrome = (Border)nav.Template.FindName("Chrome", nav);
            Assert.Equal(ColourOf("Pv.Surface2"), ((SolidColorBrush)chrome.Background).Color);
        });
    }

    [Fact]
    public void TheRestyledDialogsAndPagesStillLoadWithTheirResources()
    {
        // Um StaticResource que não exista só falha ao construir a vista: o compilador de XAML não o vê.
        WpfTestHost.Run(() =>
        {
            var prompt = new PocketVault.App.Views.MasterPasswordPrompt("Confirmar uma operação de teste");
            Assert.NotNull(prompt.FindName("Password"));

            var missing = (System.Windows.Window)Activator.CreateInstance(typeof(PocketVault.App.Views.MissingDocumentsDialog),
                BindingFlags.Instance | BindingFlags.NonPublic, null, [Array.Empty<PocketVault.Core.Vaults.MissingDocument>(), false, "teste"], null)!;
            Assert.NotNull(missing.FindName("Items"));

            foreach (var view in new FrameworkElement[] { new PocketVault.App.Views.SettingsView(), new PocketVault.App.Views.RecoveryKitView() })
                Layout(view, new Size(640, 480));
        });
    }

    [Fact]
    public void TheUpdatePopoverEdgeSeparatesItFromThePageBehindIt()
    {
        WpfTestHost.Run(() =>
        {
            var popover = new PocketVault.App.Views.UpdatePopover();
            Layout(popover, new Size(360, 400));
            var surface = (Border)popover.Content;

            var ratio = Contrast(((SolidColorBrush)surface.BorderBrush).Color, ColourOf("Pv.Bg"));
            Assert.True(ratio >= NonText, $"Contorno do painel de atualizações sobre a página = {ratio:F2}:1; mínimo {NonText}:1.");
        });
    }

    [Fact]
    public void TheFieldHoverBorderIsOneStepLighterThanTheRestingBorder()
    {
        WpfTestHost.Run(() =>
        {
            var resting = ColourOf("Pv.BorderStrong");
            var hover = ColourOf("Pv.BorderHover");
            Assert.NotEqual(resting, hover);
            Assert.True(Luminance(hover) > Luminance(resting), "O hover tem de ser mais claro que o repouso.");
            foreach (var surface in new[] { "Pv.Bg", "Pv.Surface1", "Pv.Field" })
                Assert.True(Contrast(hover, ColourOf(surface)) >= NonText, $"Contorno de hover sobre {surface}.");
        });
    }

    [Theory]
    [InlineData("Pv.TextBox", typeof(TextBox))]
    [InlineData("Pv.SearchBox", typeof(TextBox))]
    [InlineData("Pv.PasswordBox", typeof(PasswordBox))]
    public void HoveringAFieldChangesItsOutline(string styleKey, Type type)
    {
        WpfTestHost.Run(() =>
        {
            var rest = (Control)Activator.CreateInstance(type)!;
            rest.Style = Style(styleKey);
            var hover = (Control)Activator.CreateInstance(type)!;
            hover.Style = Style(styleKey);
            SetReadOnlyState(hover, typeof(UIElement), "IsMouseOver", true);
            Layout(rest, new Size(240, 60));
            Layout(hover, new Size(240, 60));

            var restBrush = ((SolidColorBrush)((Border)rest.Template.FindName("Chrome", rest)).BorderBrush).Color;
            var hoverBrush = ((SolidColorBrush)((Border)hover.Template.FindName("Chrome", hover)).BorderBrush).Color;
            Assert.Equal(ColourOf("Pv.BorderStrong"), restBrush);
            Assert.Equal(ColourOf("Pv.BorderHover"), hoverBrush);
            Assert.NotEqual(restBrush, hoverBrush);
        });
    }

    [Theory]
    [InlineData("Pv.Toggle")]
    [InlineData("Pv.Switch")]
    public void TheSwitchTrackWhenOnIsVisibleAgainstThePage(string styleKey)
    {
        WpfTestHost.Run(() =>
        {
            var toggle = new CheckBox { Style = Style(styleKey), IsChecked = true };
            Layout(toggle, new Size(120, 60));
            var track = ((SolidColorBrush)((Border)toggle.Template.FindName("Track", toggle)).Background).Color;
            var knob = ((SolidColorBrush)((System.Windows.Shapes.Shape)toggle.Template.FindName("Knob", toggle)).Fill).Color;

            Assert.Equal(((System.Windows.Media.Color)System.Windows.Application.Current.FindResource("Pv.SwitchOn.Color")), track);
            foreach (var surface in new[] { "Pv.Bg", "Pv.Surface1" })
                Assert.True(Contrast(track, ColourOf(surface)) >= NonText, $"Pista ligada sobre {surface} = {Contrast(track, ColourOf(surface)):F2}:1.");
            Assert.True(Contrast(knob, track) >= NonText, $"Puxador sobre a pista ligada = {Contrast(knob, track):F2}:1.");
        });
    }

    [Theory]
    [InlineData("Pv.Bg")]
    [InlineData("Pv.Surface1")]
    [InlineData("Pv.Surface2")]
    public void TheRestingScrollThumbIsVisibleOnTheSurfacesItScrollsOver(string surface)
    {
        WpfTestHost.Run(() =>
        {
            var thumb = new Thumb { Style = Style("Pv.ScrollBar.Thumb") };
            Layout(thumb, new Size(12, 80));
            var bar = (Border)thumb.Template.FindName("Bar", thumb);
            var brush = (SolidColorBrush)bar.Background;

            var under = ColourOf(surface);
            var ratio = Contrast(Over(brush, under), under);
            Assert.True(ratio >= NonText, $"Puxador em repouso sobre {surface} = {ratio:F2}:1; mínimo {NonText}:1.");
        });
    }

    [Fact]
    public void TheSwitchHasAtLeastA44PixelTargetAndTheIosDrawing()
    {
        WpfTestHost.Run(() =>
        {
            var toggle = new CheckBox { Style = Style("Pv.Switch") };
            Layout(toggle, new Size(120, 60));
            Assert.True(toggle.ActualHeight >= 44 && toggle.ActualWidth >= 44, $"{toggle.ActualWidth} x {toggle.ActualHeight}");

            var track = (Border)toggle.Template.FindName("Track", toggle);
            Assert.Equal(46, track.ActualWidth);
            Assert.Equal(28, track.ActualHeight);
            Assert.Equal(14, track.CornerRadius.TopLeft);   // pista totalmente arredondada
        });
    }

    [Theory]
    [InlineData(false, 0.0, "Pv.Surface3.Color")]
    [InlineData(true, SwitchMotion.KnobTravel, "Pv.SwitchOn.Color")]
    public void TheSwitchKnobAndTrackSitAtTheEndOfTheStateWithoutAnimation(bool isChecked, double knobX, string colourKey)
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(false);   // «mostrar animações» desligado: aplica-se de imediato
            try
            {
                var toggle = new CheckBox { Style = Style("Pv.Switch") };
                Layout(toggle, new Size(120, 60));
                toggle.IsChecked = isChecked;
                Layout(toggle, new Size(120, 60));
                var shift = (TranslateTransform)toggle.Template.FindName("KnobShift", toggle);
                var brush = (SolidColorBrush)((Border)toggle.Template.FindName("Track", toggle)).Background;
                Assert.Equal(knobX, shift.X);
                Assert.Equal((System.Windows.Media.Color)System.Windows.Application.Current.FindResource(colourKey), brush.Color);
            }
            finally { MotionPolicy.OverrideForTests(null); }
        });
    }

    [Fact]
    public void TheSwitchAnimatesWithTheCentralizedDurationAndEasing()
    {
        WpfTestHost.Run(() =>
        {
            Assert.Equal(TimeSpan.FromMilliseconds(280), ((Duration)System.Windows.Application.Current.FindResource("Pv.Motion.Duration.Switch")).TimeSpan);
            Assert.IsAssignableFrom<System.Windows.Media.Animation.IEasingFunction>(System.Windows.Application.Current.FindResource("Pv.Motion.Ease.Standard"));
            MotionPolicy.OverrideForTests(true);
            try
            {
                var toggle = new CheckBox { Style = Style("Pv.Switch") };
                var host = new Window { Content = toggle, Width = 120, Height = 80, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                host.Show(); host.UpdateLayout();
                var shift = (TranslateTransform)toggle.Template.FindName("KnobShift", toggle);
                toggle.IsChecked = true;
                Assert.True(shift.HasAnimatedProperties, "O clique tem de animar a bola, não a saltar.");
                host.Close();
            }
            finally { MotionPolicy.OverrideForTests(null); }
        });
    }

    [Fact]
    public void LegalAndConsentDeclarationsStayClassicCheckBoxesAndOptionsAreSwitches()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PocketVault.App", "Views"));
        foreach (var view in new[] { "LockedView", "RecoveryKitSetupView", "RecoveryKitView", "SharingView" })
        {
            var xaml = File.ReadAllText(Path.Combine(root, view + ".xaml"));
            foreach (Match box in Regex.Matches(xaml, "<CheckBox [^>]*>"))
                Assert.Contains("Pv.Declaration", box.Value);
        }
        foreach (var view in new[] { "GeneratorView", "SecurityView", "SettingsView", "EntryEditorView" })
        {
            var xaml = File.ReadAllText(Path.Combine(root, view + ".xaml"));
            foreach (Match box in Regex.Matches(xaml, "<CheckBox [^>]*>"))
                Assert.Matches("Pv[.](Switch|Toggle)", box.Value);
        }
    }

    private static (Slider Slider, Thumb Thumb) LaidOutSlider(bool enabled = true, bool hovered = false)
    {
        var slider = new Slider { Style = Style("Pv.Slider"), Minimum = 8, Maximum = 64, Value = 24, Width = 240, IsEnabled = enabled };
        Layout(slider, new Size(240, 24));
        var thumb = ((Track)slider.Template.FindName("PART_Track", slider)).Thumb;
        if (hovered)
        {
            SetReadOnlyState(thumb, typeof(UIElement), "IsMouseOver", true);
            Layout(slider, new Size(240, 24));
        }
        return (slider, thumb);
    }

    [Fact]
    public void ADisabledSliderDropsTheAccentAndGreysItsThumb()
    {
        WpfTestHost.Run(() =>
        {
            var (slider, thumb) = LaidOutSlider(enabled: false);
            var filled = ((SolidColorBrush)((RepeatButton)slider.Template.FindName("Filled", slider)).Background).Color;
            var knob = ((SolidColorBrush)((System.Windows.Shapes.Shape)thumb.Template.FindName("Knob", thumb)).Fill).Color;

            Assert.NotEqual(ColourOf("Pv.AccentFill"), filled);
            Assert.Equal(ColourOf("Pv.Surface4"), filled);
            Assert.Equal(ColourOf("Pv.TextDisabled"), knob);
        });
    }

    [Fact]
    public void AnEnabledSliderKeepsItsAccentFillAndWhiteThumb()
    {
        WpfTestHost.Run(() =>
        {
            var (slider, thumb) = LaidOutSlider();
            var filled = ((SolidColorBrush)((RepeatButton)slider.Template.FindName("Filled", slider)).Background).Color;
            var knob = ((SolidColorBrush)((System.Windows.Shapes.Shape)thumb.Template.FindName("Knob", thumb)).Fill).Color;

            Assert.Equal(ColourOf("Pv.ControlOn"), filled);
            Assert.Equal(ColourOf("Pv.OnAccent"), knob);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)thumb.Template.FindName("Halo", thumb)).Visibility);
        });
    }

    [Fact]
    public void HoveringTheSliderThumbShowsAHalo()
    {
        WpfTestHost.Run(() =>
        {
            var (_, thumb) = LaidOutSlider(hovered: true);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)thumb.Template.FindName("Halo", thumb)).Visibility);
        });
    }

    [Fact]
    public void ADisabledSliderThumbShowsNoHoverHalo()
    {
        WpfTestHost.Run(() =>
        {
            var (_, thumb) = LaidOutSlider(enabled: false, hovered: true);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)thumb.Template.FindName("Halo", thumb)).Visibility);
        });
    }

    [Fact]
    public void TheCheckedTaskBoxFillIsVisibleAgainstTheSurfacesItSitsOn()
    {
        WpfTestHost.Run(() =>
        {
            var check = new CheckBox { Style = Style("Pv.Check"), IsChecked = true };
            Layout(check, new Size(100, 100));
            var box = (Border)check.Template.FindName("Box", check);
            var mark = (PocketVault.App.Presentation.PvIcon)check.Template.FindName("Mark", check);
            var fill = ((SolidColorBrush)box.Background).Color;
            var tick = ((SolidColorBrush)mark.Foreground).Color;

            Assert.Equal(ColourOf("Pv.ControlOn"), fill);
            foreach (var surface in new[] { "Pv.Bg", "Pv.Surface1" })
                Assert.True(Contrast(fill, ColourOf(surface)) >= NonText, $"Caixa marcada sobre {surface} = {Contrast(fill, ColourOf(surface)):F2}:1.");
            Assert.True(Contrast(tick, fill) >= NonText, $"Visto sobre a caixa marcada = {Contrast(tick, fill):F2}:1.");
        });
    }

    [Fact]
    public void TheProgressIndicatorContrastsWithItsTrack()
    {
        WpfTestHost.Run(() =>
        {
            var bar = new ProgressBar { Style = Style("Pv.ProgressBar"), Value = 40, Width = 200 };
            Layout(bar, new Size(200, 10));
            var track = ((SolidColorBrush)((Border)bar.Template.FindName("PART_Track", bar)).Background).Color;
            var indicator = ((SolidColorBrush)((Border)bar.Template.FindName("PART_Indicator", bar)).Background).Color;

            var ratio = Contrast(indicator, track);
            Assert.True(ratio >= NonText, $"Indicador sobre a pista = {ratio:F2}:1; mínimo {NonText}:1.");
        });
    }

    [Fact]
    public void TheSliderTrackIsBoundedAndItsFilledPartContrastsWithTheRest()
    {
        WpfTestHost.Run(() =>
        {
            var (slider, _) = LaidOutSlider();
            var filled = (RepeatButton)slider.Template.FindName("Filled", slider);
            var rest = (RepeatButton)slider.Template.FindName("Rest", slider);
            var line = (Border)rest.Template.FindName("Line", rest);

            // Os limites da pista (o contorno) separam-na da página; a parte andada separa-se do resto.
            var outline = ((SolidColorBrush)line.BorderBrush).Color;
            foreach (var surface in new[] { "Pv.Bg", "Pv.Surface1" })
                Assert.True(Contrast(outline, ColourOf(surface)) >= NonText, $"Limite da pista sobre {surface} = {Contrast(outline, ColourOf(surface)):F2}:1.");
            var ratio = Contrast(((SolidColorBrush)filled.Background).Color, ((SolidColorBrush)rest.Background).Color);
            Assert.True(ratio >= NonText, $"Parte andada sobre o resto da pista = {ratio:F2}:1.");
        });
    }

    [Fact]
    public void ADisabledSliderTrackDropsItsStrongOutline()
    {
        WpfTestHost.Run(() =>
        {
            var (slider, _) = LaidOutSlider(enabled: false);
            var rest = (RepeatButton)slider.Template.FindName("Rest", slider);
            var line = (Border)rest.Template.FindName("Line", rest);
            Assert.Equal(ColourOf("Pv.BorderSubtle"), ((SolidColorBrush)line.BorderBrush).Color);
        });
    }

    private static ComboBox LaidOutComboBox(bool enabled = true, bool hovered = false, bool focused = false, bool editable = false)
    {
        var combo = new ComboBox { Style = Style("Pv.ComboBox"), IsEnabled = enabled, IsEditable = editable, Width = 200 };
        combo.Items.Add(new ComboBoxItem { Content = "Recentes" });
        combo.Items.Add(new ComboBoxItem { Content = "Nome" });
        combo.SelectedIndex = 0;
        if (hovered) SetReadOnlyState(combo, typeof(UIElement), "IsMouseOver", true);
        if (focused) SetReadOnlyState(combo, typeof(UIElement), "IsKeyboardFocusWithin", true);
        Layout(combo, new Size(200, 60));
        return combo;
    }

    private static Border ChromeOf(ComboBox combo) => (Border)combo.Template.FindName("Chrome", combo);

    private static Color BorderOf(ComboBox combo) => ((SolidColorBrush)ChromeOf(combo).BorderBrush).Color;

    [Fact]
    public void TheComboBoxHasATemplateOfItsOwnInsteadOfTheWpfUiOne()
    {
        WpfTestHost.Run(() =>
        {
            Assert.NotNull(Setter(Style("Pv.ComboBox"), Control.TemplateProperty));
            Assert.NotNull(Setter(Style("Pv.ComboBox"), ItemsControl.ItemContainerStyleProperty));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRestingComboBoxBoundaryMeetsNonTextContrast(bool editable)
    {
        WpfTestHost.Run(() =>
        {
            var combo = LaidOutComboBox(editable: editable);
            Assert.Equal(ColourOf("Pv.BorderStrong"), BorderOf(combo));
            foreach (var surface in new[] { "Pv.Bg", "Pv.Surface1" })
                Assert.True(Contrast(BorderOf(combo), ColourOf(surface)) >= NonText, $"Contorno da lista pendente sobre {surface}.");
        });
    }

    [Fact]
    public void HoveringTheComboBoxLightensItsOutlineLikeTheOtherFields()
    {
        WpfTestHost.Run(() =>
        {
            var hovered = LaidOutComboBox(hovered: true);
            Assert.Equal(ColourOf("Pv.BorderHover"), BorderOf(hovered));
            Assert.NotEqual(BorderOf(LaidOutComboBox()), BorderOf(hovered));
        });
    }

    [Fact]
    public void KeyboardFocusOnTheComboBoxShowsTheFocusRingAndHalo()
    {
        WpfTestHost.Run(() =>
        {
            var combo = LaidOutComboBox(focused: true);
            Assert.Equal(ColourOf("Pv.FocusRing"), BorderOf(combo));
            Assert.Equal(Visibility.Visible, ((FrameworkElement)combo.Template.FindName("Halo", combo)).Visibility);
            Assert.True(Contrast(BorderOf(combo), ColourOf("Pv.Surface1")) >= NonText);
        });
    }

    [Fact]
    public void AnOpenComboBoxKeepsTheRingAndTurnsItsChevronOver()
    {
        WpfTestHost.Run(() =>
        {
            // Um ComboBox por carregar recusa abrir (o WPF adia a abertura até ao Loaded), por isso lê-se o
            // trigger do template em vez de abrir uma janela: é ele que decide o desenho do estado aberto.
            var combo = LaidOutComboBox();
            var open = combo.Template.Triggers.OfType<Trigger>().Single(t => t.Property == ComboBox.IsDropDownOpenProperty);
            var ring = open.Setters.OfType<System.Windows.Setter>().Single(x => x.TargetName == "Chrome" && x.Property == Border.BorderBrushProperty);
            Assert.Equal(ColourOf("Pv.FocusRing"), ((SolidColorBrush)ring.Value).Color);
            var turn = open.Setters.OfType<System.Windows.Setter>().Single(x => x.TargetName == "Chevron" && x.Property == UIElement.RenderTransformProperty);
            Assert.Equal(180, ((RotateTransform)turn.Value).Angle);
            Assert.Equal(0, ((RotateTransform)((FrameworkElement)combo.Template.FindName("Chevron", combo)).RenderTransform).Angle);
        });
    }

    [Fact]
    public void ADisabledComboBoxUsesTheDisabledTokens()
    {
        WpfTestHost.Run(() =>
        {
            var combo = LaidOutComboBox(enabled: false);
            Assert.Equal(ColourOf("Pv.BorderSubtle"), BorderOf(combo));
            Assert.Equal(ColourOf("Pv.FieldDisabled"), ((SolidColorBrush)ChromeOf(combo).Background).Color);
            Assert.Equal(ColourOf("Pv.TextDisabled"), ((SolidColorBrush)combo.Foreground).Color);
        });
    }

    [Fact]
    public void TheComboBoxChevronAndTextMeetContrastOnTheField()
    {
        WpfTestHost.Run(() =>
        {
            var combo = LaidOutComboBox();
            var chevron = (PocketVault.App.Presentation.PvIcon)combo.Template.FindName("Chevron", combo);
            var field = ((SolidColorBrush)ChromeOf(combo).Background).Color;
            Assert.True(Contrast(((SolidColorBrush)chevron.Foreground).Color, field) >= NonText, "Seta da lista pendente.");
            Assert.True(Contrast(((SolidColorBrush)combo.Foreground).Color, field) >= Text, "Texto da lista pendente.");
        });
    }

    [Fact]
    public void TheComboBoxItemStatesKeepTheirTextReadable()
    {
        WpfTestHost.Run(() =>
        {
            var style = Style("Pv.ComboBoxItem");
            foreach (var background in new[] { "Pv.Surface3", "Pv.AccentSubtle" })
                Assert.True(Contrast(ColourOf("Pv.Text1"), ColourOf(background)) >= Text, background);

            Border ChromeOfItem(ComboBoxItem item) => (Border)item.Template.FindName("Chrome", item);
            var resting = new ComboBoxItem { Style = style, Content = "Nome" };
            Layout(resting, new Size(160, 40));
            Assert.Equal(Colors.Transparent, ((SolidColorBrush)ChromeOfItem(resting).Background).Color);

            var hovered = new ComboBoxItem { Style = style, Content = "Nome" };
            SetReadOnlyState(hovered, typeof(UIElement), "IsMouseOver", true);
            Layout(hovered, new Size(160, 40));
            Assert.Equal(ColourOf("Pv.Surface3"), ((SolidColorBrush)ChromeOfItem(hovered).Background).Color);

            var selected = new ComboBoxItem { Style = style, Content = "Nome", IsSelected = true };
            Layout(selected, new Size(160, 40));
            Assert.Equal(ColourOf("Pv.AccentSubtle"), ((SolidColorBrush)ChromeOfItem(selected).Background).Color);
        });
    }

    [Theory]
    [InlineData("Pv.BorderHover", "Pv.BorderHover.Color")]
    [InlineData("Pv.ControlOn", "Pv.ControlOn.Color")]
    [InlineData("Pv.ScrollThumb", "Pv.ScrollThumb.Color")]
    public void PromotedTokensComeFromTheGeneratedDesignSystemAliases(string brushKey, string colourKey)
    {
        WpfTestHost.Run(() =>
        {
            var resources = System.Windows.Application.Current.Resources;
            Assert.True(resources.Contains(colourKey), $"O alias gerado {colourKey} não existe.");
            var brush = (SolidColorBrush)resources[brushKey];
            Assert.Equal((Color)resources[colourKey], brush.Color);
            Assert.Equal(1.0, brush.Opacity);   // a translucidez vem na cor do token, não num Opacity escrito à mão
        });
    }

    [Fact]
    public void PaletteDoesNotRestatePromotedTokensFromPrimitives()
    {
        var palette = File.ReadAllText(Path.Combine(AppRoot(), "Themes", "VaultPalette.xaml"));
        foreach (var key in new[] { "Pv.BorderHover", "Pv.ControlOn", "Pv.ScrollThumb" })
        {
            var line = palette.Split('\n').Single(l => l.Contains($"x:Key=\"{key}\""));
            Assert.Contains($"{{StaticResource {key}.Color}}", line);
        }
    }

    [Fact]
    public void TheBodySecondaryStyleIsTheBodyScaleInTheSecondaryColour()
    {
        WpfTestHost.Run(() =>
        {
            var style = Style("Pv.Text.BodySecondary");
            Assert.Equal(14.0, Setter(style, TextBlock.FontSizeProperty));
            Assert.Equal(20.0, Setter(style, TextBlock.LineHeightProperty));
            Assert.Equal(ColourOf("Pv.Text2"), ((SolidColorBrush)Setter(style, TextBlock.ForegroundProperty)!).Color);
        });
    }

    [Fact]
    public void DeadPresentationCodeWasRemovedAndNotReintroducedWithoutAUse()
    {
        // MarkdownPreview e a face «cor» dos documentos não tinham referências em XAML nem em código de produção.
        var assembly = typeof(DocumentAppearances).Assembly;
        Assert.Null(assembly.GetType("PocketVault.App.Presentation.MarkdownPreview"));
        Assert.Null(typeof(DocumentAppearance).GetProperty("Accent"));
    }

    /// <summary>
    /// Folha dos componentes corrigidos para inspeção visual: só grava o PNG com
    /// POCKETVAULT_TEST_RENDER_DIR definido, como a folha de DesignSystemTests.
    /// </summary>
    [Fact]
    public void AuditedComponentsRender()
    {
        WpfTestHost.Run(() =>
        {
            var sheet = new StackPanel { Margin = new Thickness(32), Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg") };
            var outer = new Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg"), Child = sheet };

            var checks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
            foreach (var (isChecked, enabled) in new[] { (false, true), (true, true), (false, false), (true, false) })
                checks.Children.Add(new CheckBox { Style = Style("Pv.Check"), IsChecked = isChecked, IsEnabled = enabled, Margin = new Thickness(0, 0, 12, 0) });
            sheet.Children.Add(checks);

            foreach (var (isChecked, enabled) in new[] { (true, true), (false, true), (true, false) })
                sheet.Children.Add(new RadioButton { Style = Style("Pv.RadioCard"), IsChecked = isChecked, IsEnabled = enabled, Content = "Importar do ficheiro", Width = 320, Margin = new Thickness(0, 0, 0, 8), GroupName = Guid.NewGuid().ToString() });

            var code = new TextBlock { FontFamily = (FontFamily)System.Windows.Application.Current.FindResource("Pv.Font.Mono"), FontSize = 14, Margin = new Thickness(14) };
            HighlightedCode.SetLanguage(code, "csharp");
            HighlightedCode.SetSource(code, "// nota\nvar texto = \"abc\"; return 42;");
            sheet.Children.Add(new Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Surface1"), CornerRadius = new CornerRadius(8), Width = 320, Margin = new Thickness(0, 8, 0, 16), Child = code });

            sheet.Children.Add(new Border { Width = 360, Child = new PocketVault.App.Views.UpdatePopover() });

            // Interruptores (ligado, desligado, desativado) e deslizadores (ativo, desativado).
            var switches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 8) };
            foreach (var (isChecked, enabled) in new[] { (true, true), (false, true), (true, false), (false, false) })
                switches.Children.Add(new CheckBox { Style = Style("Pv.Switch"), IsChecked = isChecked, IsEnabled = enabled, Margin = new Thickness(0, 0, 16, 0) });
            sheet.Children.Add(switches);
            foreach (var enabled in new[] { true, false })
                sheet.Children.Add(new Slider { Style = Style("Pv.Slider"), Minimum = 8, Maximum = 64, Value = 24, Width = 240, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) });

            DesignSystemTests.Render(outer, "Auditoria-componentes", new Size(480, 900));
        });
    }

    private static readonly Regex HexColour = new("\"#[0-9A-Fa-f]{3,8}\"", RegexOptions.Compiled);
    private static readonly Regex NamedColour = new("(Foreground|Background|BorderBrush|Fill|Stroke)=\"(White|Black|Red|Green|Blue|Gray|Grey|Orange|Yellow|Silver)\"", RegexOptions.Compiled);

    [Fact]
    public void ViewsHaveNoLiteralColours()
    {
        var offenders = new List<string>();
        foreach (var file in AppXaml())
        {
            var name = Path.GetFileName(file);
            var text = File.ReadAllText(file);
            foreach (Match match in HexColour.Matches(text)) offenders.Add($"{name}: {match.Value}");
            foreach (Match match in NamedColour.Matches(text))
            {
                // Um código QR é preto sobre branco em qualquer tema: a única exceção, descrita no próprio ficheiro.
                if (name == "TotpEnrolmentDialog.xaml" && match.Groups[2].Value is "White" or "Black") continue;
                offenders.Add($"{name}: {match.Value}");
            }
        }
        Assert.True(offenders.Count == 0, "Cores literais em vez de tokens Pv.*:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void OnlyTheCodePaletteMayCarryColourLiteralsInPresentationCode()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(AppRoot(), "Presentation"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(AppRoot(), "Views"), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.EndsWith("CodePalette.cs", StringComparison.Ordinal))
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"Color\.FromRgb|Color\.FromArgb|Colors\.(?!Transparent)"))
            .Select(Path.GetFileName)
            .ToList();
        Assert.True(offenders.Count == 0, "Cores literais em código: " + string.Join(", ", offenders));
    }

    [Fact]
    public void ViewsUseOnlyTheCommonIconCatalogue()
    {
        var offenders = new List<string>();
        foreach (var file in AppXaml())
        {
            var text = File.ReadAllText(file);
            // SymbolIcon/FontIcon são de outra família de ícones (WPF-UI) e de outra espessura de traço.
            if (Regex.IsMatch(text, @"<ui:(SymbolIcon|FontIcon|ImageIcon)")) offenders.Add(Path.GetFileName(file) + ": ícone WPF-UI");
            if (Regex.IsMatch(text, @"FontFamily=""(Consolas|Courier New|Segoe MDL2 Assets|Segoe Fluent Icons)""")) offenders.Add(Path.GetFileName(file) + ": família tipográfica literal");
        }
        Assert.True(offenders.Count == 0, string.Join("\n", offenders));
    }

    [Fact]
    public void HeadingsUseTheTypeScaleInsteadOfRepeatingItsNumbers()
    {
        var literal = new Regex(@"FontSize=""18""\s+LineHeight=""2[68]""\s+FontWeight=""SemiBold""");
        var offenders = AppXaml().Where(file => literal.IsMatch(File.ReadAllText(file))).Select(Path.GetFileName).ToList();
        Assert.True(offenders.Count == 0, "Títulos com a escala escrita à mão (usar Pv.Text.Heading): " + string.Join(", ", offenders));

        WpfTestHost.Run(() =>
        {
            var heading = Style("Pv.Text.Heading");
            Assert.Equal(18.0, Setter(heading, TextBlock.FontSizeProperty));
            Assert.Equal(26.0, Setter(heading, TextBlock.LineHeightProperty));
            Assert.Equal(FontWeights.SemiBold, Setter(heading, TextBlock.FontWeightProperty));
        });
    }

    [Fact]
    public void RadiiThatHaveAScaleTokenUseTheTokenInsteadOfTheNumber()
    {
        // 4, 6, 8 e 12 são Pv.Radius.Chip/Control/Card/Dialog. Um círculo (raio = metade do lado) não é um raio da escala.
        var offenders = new List<string>();
        foreach (var file in AppXaml().Concat(Directory.EnumerateFiles(Path.Combine(AppRoot(), "Themes"), "*.xaml")))
            foreach (var element in XDocument.Load(file).Descendants().Where(e => e.Attribute("CornerRadius") is not null))
            {
                var value = (string)element.Attribute("CornerRadius")!;
                if (value is not ("4" or "6" or "8" or "12")) continue;
                if (double.TryParse((string?)element.Attribute("Width"), out var width) && width / 2 == double.Parse(value)) continue;
                offenders.Add($"{Path.GetFileName(file)}: <{element.Name.LocalName}> CornerRadius=\"{value}\"");
            }
        Assert.True(offenders.Count == 0, "Raios escritos à mão com token equivalente:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void TextRolesOfTheScaleAreNotRestatedByHand()
    {
        // 16/22 e 20/28 são Pv.Text.Subtitle e Pv.Text.Title; 14/20 é o corpo (Pv.Text, Pv.Text.BodySecondary).
        var restated = new Regex(@"FontSize=""(14""\s+LineHeight=""20|16""\s+LineHeight=""22|20""\s+LineHeight=""28)""");
        var offenders = AppXaml().Where(file => restated.IsMatch(File.ReadAllText(file))).Select(Path.GetFileName).ToList();
        Assert.True(offenders.Count == 0, "Tamanho e altura de linha da escala escritos à mão: " + string.Join(", ", offenders));
    }

    private static IEnumerable<string> ViewsAndComponents() =>
        AppXaml().Append(Path.Combine(AppRoot(), "Themes", "Components.xaml"));

    private static IEnumerable<(string File, string Tag)> TextBlockTags() =>
        ViewsAndComponents().SelectMany(file => Regex.Matches(File.ReadAllText(file), @"<TextBlock[^>]*>").Select(m => (Path.GetFileName(file), m.Value)));

    [Fact]
    public void SemiBoldTwelvePixelLabelsUseTheSectionLabelStyle()
    {
        var offenders = TextBlockTags()
            .Where(t => t.Tag.Contains("FontSize=\"12\"") && t.Tag.Contains("FontWeight=\"SemiBold\"") && !t.Tag.Contains("Pv.Text.Mono"))
            .Select(t => t.File).ToList();
        Assert.True(offenders.Count == 0, "12 px semi-negrito escrito à mão (Pv.Text.SectionLabel): " + string.Join(", ", offenders));
    }

    [Fact]
    public void CompactMonospaceTextUsesItsStyleInsteadOfRestatingTheFontAndSize()
    {
        WpfTestHost.Run(() =>
        {
            var style = Style("Pv.Text.MonoCompact");
            Assert.Equal(15.0, Setter(style, TextBlock.FontSizeProperty));
            Assert.Equal(20.0, Setter(style, TextBlock.LineHeightProperty));
            Assert.Equal(System.Windows.Application.Current.FindResource("Pv.Font.Mono"), Setter(style, TextBlock.FontFamilyProperty));
        });
        var offenders = TextBlockTags()
            .Where(t => t.Tag.Contains("FontFamily=\"{StaticResource Pv.Font.Mono}\"") && t.Tag.Contains("FontSize=\"15\""))
            .Select(t => t.File).ToList();
        Assert.True(offenders.Count == 0, "Monoespaçado a 15 px escrito à mão (Pv.Text.MonoCompact): " + string.Join(", ", offenders));
    }

    /// <summary>
    /// Os tamanhos de letra literais que ficam foram avaliados em 2026-11-11 e aceites: não têm papel exato na escala
    /// e nenhum se repete (com a mesma altura de linha) o bastante para justificar um estilo novo. Um novo literal
    /// obriga a decidir de novo. NotesView fica de fora (editor de notas, outra faixa de trabalho).
    /// </summary>
    [Fact]
    public void RemainingLiteralFontSizesAreExactlyTheAcceptedOnes()
    {
        var accepted = new Dictionary<string, string[]>
        {
            ["Components.xaml"] = ["13"],          // cabeçalho 13/18 semi-negrito do aviso (uma vez)
            ["BackupsView.xaml"] = ["13"],         // localização em monoespaçado 13 (uma vez)
            ["DocumentsView.xaml"] = ["12"],       // selo monoespaçado 12 semi-negrito do tipo de ficheiro (uma vez)
            ["FavoritesView.xaml"] = ["13", "15", "18"], // ligação «Pastas», notas 15/22, pontos da password 18/28 (uma vez cada)
            ["GeneratorView.xaml"] = ["15", "22"], // comprimento 15 (altura 24) e resultado 22/32 (uma vez cada)
            ["SecurityView.xaml"] = ["14"],        // texto secundário a 14 com altura 18 (uma vez)
            ["ServiceIconView.xaml"] = ["14"],     // monograma (uma vez)
            ["TotpEnrolmentDialog.xaml"] = ["14"], // chave manual em monoespaçado 14 (uma vez nesta faixa)
            ["UpdatePopover.xaml"] = ["16"],       // título a 16 com altura 20 (uma vez)
        };
        var found = ViewsAndComponents()
            .Where(file => Path.GetFileName(file) != "NotesView.xaml")
            .Select(file => (File: Path.GetFileName(file), Sizes: Regex.Matches(File.ReadAllText(file), "FontSize=\"([0-9.]+)\"").Select(m => m.Groups[1].Value).Order().ToArray()))
            .Where(x => x.Sizes.Length > 0)
            .ToDictionary(x => x.File, x => x.Sizes);
        Assert.Equal(accepted.OrderBy(x => x.Key).Select(x => $"{x.Key}: {string.Join(",", x.Value)}"), found.OrderBy(x => x.Key).Select(x => $"{x.Key}: {string.Join(",", x.Value)}"));
    }

    [Fact]
    public void NoViewUsesTheLegacyPreRedesignKeys()
    {
        var legacy = new Regex(@"(Static|Dynamic)Resource\s+(SectionTitle|Muted|Vault\w+)\b");
        var offenders = AppXaml().Where(file => legacy.IsMatch(File.ReadAllText(file))).Select(Path.GetFileName).ToList();
        Assert.True(offenders.Count == 0, "Chaves legadas em vistas: " + string.Join(", ", offenders));

        // E, sem utilizadores, os dois estilos de texto legados deixam de existir.
        WpfTestHost.Run(() =>
        {
            Assert.False(System.Windows.Application.Current.Resources.Contains("SectionTitle"));
            Assert.False(System.Windows.Application.Current.Resources.Contains("Muted"));
        });
    }

    private static readonly string[] StyledControls =
        ["Button", "TextBox", "PasswordBox", "ComboBox", "CheckBox", "RadioButton", "ToggleButton", "Slider", "ProgressBar", "ScrollViewer"];

    [Fact]
    public void EveryFormControlCarriesADesignSystemStyle()
    {
        var offenders = new List<string>();
        foreach (var file in AppXaml())
            foreach (var element in XDocument.Load(file).Descendants().Where(e => StyledControls.Contains(e.Name.LocalName)))
            {
                if (element.Ancestors().Any(a => a.Name.LocalName == "ControlTemplate")) continue;
                var name = element.Name.LocalName;
                var styled = element.Attribute("Style") is not null
                    || element.Elements().Any(child => child.Name.LocalName == name + ".Style" || child.Name.LocalName == name + ".Template");
                if (!styled) offenders.Add($"{Path.GetFileName(file)}: <{name}> {(string?)element.Attribute(Xaml + "Name")}");
            }
        Assert.True(offenders.Count == 0, "Controlos sem estilo do design system (cairiam no estilo legado):\n" + string.Join("\n", offenders));
    }

    private static readonly string[] LabelledByText = ["Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton"];
    private static readonly string[] LabelledByName = ["TextBox", "PasswordBox", "ComboBox", "Slider", "ProgressBar", "RevealablePasswordBox"];

    [Fact]
    public void EveryInteractiveControlHasAnAccessibleName()
    {
        var offenders = new List<string>();
        foreach (var file in AppXaml())
        {
            var document = XDocument.Load(file);
            var namingStyles = document.Descendants().Where(e => e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key") is not null
                    && e.Descendants().Any(s => s.Name.LocalName == "Setter" && (string?)s.Attribute("Property") == "AutomationProperties.Name"))
                .Select(e => (string)e.Attribute(Xaml + "Key")!).ToHashSet();

            foreach (var element in document.Descendants())
            {
                var kind = element.Name.LocalName;
                var text = LabelledByText.Contains(kind);
                if (!text && !LabelledByName.Contains(kind)) continue;
                if (element.Ancestors().Any(a => a.Name.LocalName == "ControlTemplate")) continue;

                var named = element.Attributes().Any(a => a.Name.LocalName is "AutomationProperties.Name" or "AutomationProperties.LabeledBy")
                    || element.Elements().Any(child => child.Name.LocalName is "AutomationProperties.Name");
                var styleKey = Regex.Match((string?)element.Attribute("Style") ?? "", @"StaticResource\s+([^\s}]+)").Groups[1].Value;
                named |= styleKey.Length > 0 && namingStyles.Contains(styleKey);
                // O texto visível é o nome (Content/Header ou um elemento de texto); um ícone sozinho NÃO é nome e
                // exige AutomationProperties.Name.
                var textElements = new[] { "TextBlock", "AccessText", "Label", "Run" };
                var hasContent = text && (element.Attribute("Content") is not null || element.Attribute("Header") is not null
                    || element.Elements().Any(child => child.Name.LocalName == kind + ".Content")
                    || element.Descendants().Any(child => textElements.Contains(child.Name.LocalName)));
                if (named || hasContent) continue;

                offenders.Add($"{Path.GetFileName(file)}: <{kind}> {(string?)element.Attribute(Xaml + "Name")}");
            }
        }

        // O botão de confirmar recebe texto e nome em código, porque o rótulo muda por chamada.
        offenders.Remove("ConfirmDialog.xaml: <Button> ConfirmButton");
        Assert.Contains("SetName(ConfirmButton", File.ReadAllText(Path.Combine(AppRoot(), "Views", "ConfirmDialog.xaml.cs")));
        Assert.True(offenders.Count == 0, "Controlos sem nome acessível:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void MotionIsAlwaysDecidedByTheMotionPolicy()
    {
        var animating = new Regex(@"BeginAnimation|ApplyAnimationClock|new\s+Storyboard|Storyboard\.Begin|RepeatBehavior|DoubleAnimation|ThicknessAnimation|ColorAnimation");
        // Os ficheiros que animam têm de perguntar à política; nenhum outro pode animar.
        var allowed = new[] { "MotionPolicy.cs", "Transitions.cs", "Spinner.cs", "DigitCodeBox.xaml.cs", "SwitchMotion.cs", "Skeleton.cs", "Choreography.cs", "NavIndicator.cs", "InteractionMotion.cs" };

        var sources = Directory.EnumerateFiles(AppRoot(), "*.cs", SearchOption.AllDirectories).Where(NotBuildOutput).ToList();
        var offenders = sources.Where(file => animating.IsMatch(File.ReadAllText(file)) && !allowed.Contains(Path.GetFileName(file)))
            .Select(Path.GetFileName).ToList();
        Assert.True(offenders.Count == 0, "Animação fora da MotionPolicy: " + string.Join(", ", offenders));

        foreach (var name in allowed.Where(n => n != "MotionPolicy.cs"))
            Assert.Contains("MotionPolicy", File.ReadAllText(sources.Single(file => Path.GetFileName(file) == name)));

        var xaml = AppXaml().Concat(Directory.EnumerateFiles(Path.Combine(AppRoot(), "Themes"), "*.xaml"))
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"<(\w+:)?(Storyboard|BeginStoryboard|\w*Animation\w*)\b"))
            .Select(Path.GetFileName).ToList();
        Assert.True(xaml.Count == 0, "Storyboards em XAML ignoram «Mostrar animações» do Windows: " + string.Join(", ", xaml));
    }

    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string AppRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "PocketVault.App");
    }

    private static bool NotBuildOutput(string path) =>
        !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}");

    /// <summary>As janelas, vistas e diálogos. Os dicionários de tema ficam de fora: é lá que os tokens se definem.</summary>
    private static IEnumerable<string> AppXaml() =>
        Directory.EnumerateFiles(AppRoot(), "*.xaml", SearchOption.AllDirectories)
            .Where(NotBuildOutput)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}Themes{Path.DirectorySeparatorChar}"))
            .ToList();

    private static Style Style(string key) => (Style)System.Windows.Application.Current.FindResource(key);

    private static Color ColourOf(string key) => ((SolidColorBrush)System.Windows.Application.Current.FindResource(key)).Color;

    private static object? Setter(Style style, DependencyProperty property) =>
        style.Setters.OfType<System.Windows.Setter>().Single(s => s.Property == property).Value;

    private static void Layout(FrameworkElement element, Size size)
    {
        element.Measure(size);
        element.Arrange(new Rect(size));
        element.UpdateLayout();
    }

    // Ativa os triggers reais do WPF sem mover o cursor nem o foco do utilizador.
    private static void SetReadOnlyState(DependencyObject target, Type owner, string name, bool value)
    {
        var field = owner.GetField(name + "PropertyKey", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field);
        target.SetValue(Assert.IsType<DependencyPropertyKey>(field.GetValue(null)), value);
    }

    // A cor que se vê de um pincel translúcido sobre uma superfície opaca.
    private static Color Over(SolidColorBrush brush, Color under)
    {
        var alpha = brush.Opacity * brush.Color.A / 255.0;
        static byte Mix(byte over, byte below, double a) => (byte)Math.Round(below + a * (over - below));
        return Color.FromRgb(Mix(brush.Color.R, under.R, alpha), Mix(brush.Color.G, under.G, alpha), Mix(brush.Color.B, under.B, alpha));
    }

    private static double Contrast(Color foreground, Color background)
    {
        var first = Luminance(foreground);
        var second = Luminance(background);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static double Luminance(Color colour)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(colour.R) + 0.7152 * Linear(colour.G) + 0.0722 * Linear(colour.B);
    }
}
