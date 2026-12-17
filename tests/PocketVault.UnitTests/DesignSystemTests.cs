// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// Os componentes base do redesign: carregam do tema, têm as medidas da especificação e
/// desenham-se sem rebentar. Com POCKETVAULT_TEST_RENDER_DIR definido deixam uma folha em PNG
/// para comparar com a folha «Componentes e estados» do protótipo.
/// </summary>
public sealed class DesignSystemTests
{
    [Theory]
    [InlineData("Pv.Bg.Color", "PvDs.Color.Surface.Page")]
    [InlineData("Pv.Surface1.Color", "PvDs.Color.Surface.Primary")]
    [InlineData("Pv.Field.Color", "PvDs.Color.Surface.Field")]
    [InlineData("Pv.Text1.Color", "PvDs.Color.Text.Primary")]
    [InlineData("Pv.Text2.Color", "PvDs.Color.Text.Secondary")]
    [InlineData("Pv.PrimaryFill.Color", "PvDs.Color.Accent.Fill")]
    [InlineData("Pv.FocusRing.Color", "PvDs.Color.Focus.Ring")]
    public void DesktopPaletteResolvesTheOfficialGeneratedTokens(string alias, string token)
    {
        WpfTestHost.Run(() => Assert.Equal(
            System.Windows.Application.Current.FindResource(token),
            System.Windows.Application.Current.FindResource(alias)));
    }

    private static readonly string[] StyleKeys =
    [
        "Pv.Button", "Pv.Button.Primary", "Pv.Button.Secondary", "Pv.Button.Ghost", "Pv.Button.Danger", "Pv.Button.DangerFill", "Pv.Button.Link",
        "Pv.TextBox", "Pv.PasswordBox", "Pv.ComboBox", "Pv.Toggle", "Pv.Declaration", "Pv.ScrollViewer", "Pv.Kbd", "Pv.Monogram", "Pv.NavItem", "Pv.Notice",
        "Pv.FieldError", "Pv.DialogSurface", "Pv.FocusVisual", "Pv.FocusVisual.Inset",
        "Pv.Text.Display", "Pv.Text.Title", "Pv.Text.Subtitle", "Pv.Text.Body", "Pv.Text.BodyStrong", "Pv.Text.Caption", "Pv.Text.SectionLabel", "Pv.Text.Value", "Pv.Text.Mono"
    ];

    [Fact]
    public void EveryComponentStyleResolvesFromTheTheme()
    {
        WpfTestHost.Run(() =>
        {
            foreach (var key in StyleKeys)
                Assert.IsType<Style>(System.Windows.Application.Current.FindResource(key));
        });
    }

    [Theory]
    [InlineData(ControlSize.Sm, 32)]
    [InlineData(ControlSize.Md, 36)]
    [InlineData(ControlSize.Lg, 44)]
    public void ButtonsHaveTheSpecifiedHeightsAndIconButtonsAreSquare(ControlSize size, double expected)
    {
        WpfTestHost.Run(() =>
        {
            var labelled = Button("Pv.Button.Primary", size, "Guardar", "PvIcon.Check");
            var iconOnly = Button("Pv.Button.Secondary", size, null, "PvIcon.Copy");
            var host = new StackPanel { Children = { labelled, iconOnly } };
            Layout(host, new Size(400, 200));

            Assert.Equal(expected, labelled.ActualHeight);
            Assert.Equal(expected, iconOnly.ActualHeight);
            Assert.Equal(expected, iconOnly.ActualWidth);
        });
    }

    [Fact]
    public void NoTargetIsSmallerThanThirtyTwoPixels()
    {
        WpfTestHost.Run(() =>
        {
            var toggle = new CheckBox { Style = Style("Pv.Toggle"), Content = "Mostrar nos favoritos" };
            var nav = new Button { Style = Style("Pv.NavItem"), Content = "Entradas" };
            WindowLayout.SetIsShort(nav, true);
            var host = new StackPanel { Children = { toggle, nav } };
            Layout(host, new Size(300, 200));

            Assert.True(toggle.ActualHeight >= 32);
            Assert.Equal(32, nav.ActualHeight);
        });
    }

    [Fact]
    public void ThePlaceholderLeavesThePasswordFieldWithoutReadingThePasswordAsText()
    {
        WpfTestHost.Run(() =>
        {
            var box = new PasswordBox { Style = Style("Pv.PasswordBox") };
            Ui.SetPlaceholder(box, "Palavra-passe principal");
            Layout(box, new Size(300, 60));
            Assert.False(Ui.GetHasText(box));

            box.Password = "synthetic-only";
            Assert.True(Ui.GetHasText(box));
            box.Clear();
            Assert.False(Ui.GetHasText(box));
        });
    }

    [Fact]
    public void WindowSizeClassesFollowThePrototypeBreakpoints()
    {
        WpfTestHost.Run(() =>
        {
            var root = new Border();
            WindowLayout.Apply(root, 1180, 720);
            Assert.False(WindowLayout.GetIsCompact(root)); Assert.False(WindowLayout.GetIsShort(root)); Assert.False(WindowLayout.GetIsTiny(root));
            WindowLayout.Apply(root, 900, 560);
            Assert.True(WindowLayout.GetIsCompact(root)); Assert.True(WindowLayout.GetIsShort(root)); Assert.False(WindowLayout.GetIsTiny(root));
            WindowLayout.Apply(root, 910, 480);
            Assert.True(WindowLayout.GetIsTiny(root));

            var child = new TextBlock();
            root.Child = child;
            Assert.True(WindowLayout.GetIsTiny(child));
        });
    }

    [Fact]
    public void ComponentSheetRenders()
    {
        WpfTestHost.Run(() =>
        {
            var sheet = new StackPanel { Margin = new Thickness(48), Background = Brush("Pv.Bg") };
            var outer = new Border { Background = Brush("Pv.Bg"), Child = sheet };

            sheet.Children.Add(new TextBlock { Text = "Componentes e estados", Style = Style("Pv.Text.Display"), Margin = new Thickness(0, 0, 0, 32) });

            foreach (var (variant, label) in new[] { ("Pv.Button.Primary", "Guardar"), ("Pv.Button.Secondary", "Editar"), ("Pv.Button.Ghost", "Cancelar"), ("Pv.Button.DangerFill", "Eliminar") })
            {
                var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
                row.Children.Add(Button(variant, ControlSize.Md, label, null));
                row.Children.Add(Spaced(Button(variant, ControlSize.Md, label, "PvIcon.Plus")));
                var disabled = Button(variant, ControlSize.Md, label, null); disabled.IsEnabled = false;
                row.Children.Add(Spaced(disabled));
                row.Children.Add(Spaced(Button(variant, ControlSize.Sm, label, null)));
                row.Children.Add(Spaced(Button(variant, ControlSize.Lg, label, null)));
                row.Children.Add(Spaced(Button(variant, ControlSize.Sm, null, "PvIcon.Copy")));
                sheet.Children.Add(row);
            }
            var copied = Button("Pv.Button.Primary", ControlSize.Sm, "Copiado", "PvIcon.Check"); Ui.SetIsSuccess(copied, true);
            sheet.Children.Add(copied);

            var fields = new UniformGrid { Columns = 4, Margin = new Thickness(0, 32, 0, 0) };
            fields.Children.Add(Field(new TextBox { Style = Style("Pv.TextBox") }, "Ex.: GitHub"));
            fields.Children.Add(Field(new TextBox { Style = Style("Pv.TextBox"), Text = "GitHub" }, ""));
            var invalid = new TextBox { Style = Style("Pv.TextBox") }; Ui.SetIsInvalid(invalid, true);
            fields.Children.Add(Field(invalid, "Ex.: GitHub"));
            fields.Children.Add(Field(new TextBox { Style = Style("Pv.TextBox"), Text = "GitHub", IsEnabled = false }, ""));
            sheet.Children.Add(fields);
            sheet.Children.Add(new ContentControl { Style = Style("Pv.FieldError"), Content = "Indica um nome.", Margin = new Thickness(0, 8, 0, 0) });

            var toggles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
            toggles.Children.Add(new CheckBox { Style = Style("Pv.Toggle"), Content = "Ligado", IsChecked = true });
            toggles.Children.Add(Spaced(new CheckBox { Style = Style("Pv.Toggle"), Content = "Desligado" }));
            toggles.Children.Add(Spaced(new CheckBox { Style = Style("Pv.Toggle"), Content = "Desativado", IsEnabled = false }));
            sheet.Children.Add(toggles);

            var nav = new StackPanel { Width = 200, Background = Brush("Pv.Sidebar"), Margin = new Thickness(0, 24, 0, 0) };
            var selected = new Button { Style = Style("Pv.NavItem"), Content = "Entradas" }; Ui.SetIcon(selected, Geometry("PvIcon.Key")); Ui.SetIsSelected(selected, true);
            var normal = new Button { Style = Style("Pv.NavItem"), Content = "Favoritos" }; Ui.SetIcon(normal, Geometry("PvIcon.Star"));
            nav.Children.Add(selected); nav.Children.Add(normal);
            sheet.Children.Add(nav);

            foreach (var kind in new[] { NoticeKind.Warning, NoticeKind.Info, NoticeKind.Error, NoticeKind.Success })
            {
                var notice = new HeaderedContentControl { Style = Style("Pv.Notice"), Header = "O último restauro ficou incompleto", Content = "Faltam 2 documentos.", Margin = new Thickness(0, 12, 0, 0), Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
                Ui.SetKind(notice, kind);
                sheet.Children.Add(notice);
            }

            var kbd = new Border { Style = Style("Pv.Kbd"), Child = new TextBlock { Text = "Ctrl K", Style = Style("Pv.Kbd.Text") }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
            sheet.Children.Add(kbd);
            sheet.Children.Add(new ContentControl { Style = Style("Pv.Monogram"), Content = "G", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) });

            Render(outer, "Componentes", new Size(1280, 1100));
        });
    }

    private static Button Button(string style, ControlSize size, string? label, string? icon)
    {
        var button = new Button { Style = Style(style), Content = label };
        Ui.SetSize(button, size);
        if (icon is not null) Ui.SetIcon(button, Geometry(icon));
        return button;
    }

    private static FrameworkElement Spaced(FrameworkElement element) { element.Margin = new Thickness(12, 0, 0, 0); return element; }

    private static FrameworkElement Field(Control box, string placeholder)
    {
        Ui.SetPlaceholder(box, placeholder);
        return new StackPanel { Margin = new Thickness(0, 0, 24, 0), Children = { new TextBlock { Text = "Nome", Style = Style("Pv.Text.FieldLabel"), Margin = new Thickness(0, 0, 0, 8) }, box } };
    }

    private static Style Style(string key) => (Style)System.Windows.Application.Current.FindResource(key);
    private static Brush Brush(string key) => (Brush)System.Windows.Application.Current.FindResource(key);
    private static Geometry Geometry(string key) => (Geometry)System.Windows.Application.Current.FindResource(key);

    private static void Layout(FrameworkElement element, Size size)
    {
        element.Measure(size);
        element.Arrange(new Rect(size));
        element.UpdateLayout();
    }

    internal static void Render(FrameworkElement content, string name, Size size, double scale = 1.0)
    {
        Layout(content, size);
        // POCKETVAULT_TEST_RENDER_SCALE (ex.: 2) aumenta o raster das folhas normais para a Ajuda; o nome do ficheiro não muda.
        var outputScale = scale == 1.0 && double.TryParse(Environment.GetEnvironmentVariable("POCKETVAULT_TEST_RENDER_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var forced) && forced is >= 1.0 and <= 4.0 ? forced : scale;
        // Com escala, o layout continua em DIP e só o raster muda: é o que o Windows faz a 125 % e a 150 %.
        var bitmap = new RenderTargetBitmap((int)Math.Round(size.Width * outputScale), (int)Math.Round(size.Height * outputScale), 96 * outputScale, 96 * outputScale, PixelFormats.Pbgra32);
        bitmap.Render(content);
        Assert.True(bitmap.PixelWidth > 0);
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_TEST_RENDER_DIR");
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, (scale == 1.0 ? name : $"{name}@{scale * 100:0}") + ".png"));
        encoder.Save(output);
    }
}
