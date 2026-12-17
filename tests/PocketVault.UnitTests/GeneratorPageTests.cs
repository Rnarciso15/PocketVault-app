// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PocketVault.App;
using PocketVault.App.Presentation;

using Size = System.Windows.Size;

namespace PocketVault.UnitTests;

/// <summary>
/// O Gerador depois do redesenho: uma password à vista que muda com as opções, sem cópias a mais
/// dela, tudo alcançável pelo teclado. Passwords sintéticas, geradas e largadas aqui.
/// </summary>
public sealed class GeneratorPageTests
{
    [Fact]
    public async Task ThePageOpensWithAPasswordAndCadaOpcaoDaOutra()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        await fixture.Shell.NavigateAsync("Gerador");
        var generator = fixture.Shell.Generator;

        Assert.True(generator.HasPassword);
        Assert.Equal(20, generator.Password.Length);
        Assert.Equal("20 caracteres", generator.CharacterCount);

        var first = generator.Password;
        generator.Length = 32;
        Assert.Equal(32, generator.Password.Length);
        Assert.NotEqual(first, generator.Password);

        var before = generator.Password;
        generator.Symbols = false;
        Assert.NotEqual(before, generator.Password);
        Assert.DoesNotContain(generator.Password, character => !char.IsLetterOrDigit(character));

        // Voltar à página não deita fora a password que ainda não foi copiada.
        await fixture.Shell.NavigateAsync("Entradas");
        var kept = generator.Password;
        await fixture.Shell.NavigateAsync("Gerador");
        Assert.Equal(kept, generator.Password);
    }

    [Fact]
    public async Task WithNoCharacterTypeThereIsNoPasswordAtAll()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Gerador");
        var generator = fixture.Shell.Generator;

        generator.Uppercase = false;
        generator.Lowercase = false;
        generator.Digits = false;
        generator.Symbols = false;

        Assert.False(generator.HasGroups);
        Assert.False(generator.CanGenerate);
        Assert.False(generator.GenerateCommand.CanExecute(null));
        Assert.False(generator.UseCommand.CanExecute(null));
        Assert.Equal("", generator.Password);
        Assert.Equal("", generator.CharacterCount);

        generator.Digits = true;
        Assert.True(generator.HasPassword);
        Assert.All(generator.Password, character => Assert.True(char.IsDigit(character)));
    }

    /// <summary>O comprimento exato manda; o deslizador estica-se para o alcançar.</summary>
    [Fact]
    public async Task AnExactLengthOutsideTheSliderStretchesItInsteadOfRewritingIt()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Gerador");
        var generator = fixture.Shell.Generator;

        generator.Length = 128;
        Assert.Equal(128, generator.SliderMaximum);
        Assert.Equal(GeneratorViewModel.SliderMinimum, generator.SliderMinimumValue);
        Assert.Equal(128, generator.Password.Length);

        generator.Length = 5;
        Assert.Equal(5, generator.SliderMinimumValue);
        Assert.Equal(64, generator.SliderMaximum);
        Assert.Equal(5, generator.Password.Length);

        var kept = generator.Password;
        generator.Length = 300;
        Assert.False(generator.IsLengthValid);
        Assert.Contains("256", generator.LengthWarning);
        Assert.False(generator.GenerateCommand.CanExecute(null));
        // Um número impossível não apaga o que já estava gerado.
        Assert.Equal(kept, generator.Password);
    }

    [Fact]
    public async Task CopyingSaysCopiedAndHandsOverTheSameStringItShows()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Gerador");
        var generator = fixture.Shell.Generator;
        var shown = generator.Password;

        await ((AsyncRelayCommand)generator.CopyCommand).ExecuteAsync();

        // O duplo do clipboard conta e mede, mas não guarda a password: nem os testes ficam com cópias.
        Assert.Equal(1, fixture.Clipboard.Copies);
        Assert.Equal(shown.Length, fixture.Clipboard.LastLength);
        Assert.True(generator.IsCopied);

        generator.GenerateCommand.Execute(null);
        Assert.False(generator.IsCopied);
        Assert.NotEqual(shown, generator.Password);
    }

    /// <summary>Bloquear larga a password: a página não a guarda para depois.</summary>
    [Fact]
    public async Task LockingLetsThePasswordGo()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Gerador");
        Assert.True(fixture.Shell.Generator.HasPassword);

        await fixture.Shell.LockAsync();

        Assert.False(fixture.Shell.Generator.HasPassword);
        Assert.Equal("", fixture.Shell.Generator.Password);
    }

    [Fact]
    public void EveryControlIsReachableByKeyboardInTheOrderItIsRead()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Gerador"));
                fixture.Shell.Generator.ShowMoreOptions = true;
                var content = (FrameworkElement)window.Content;
                WindowLayout.Apply(content, 1180, 720);
                DesignSystemTests.Render(content, "Gerador-avancado", new Size(1180, 720));

                var page = Single<PocketVault.App.Views.GeneratorView>(content);
                var stops = Focusable(page).Select(element => (string)element.GetValue(AutomationProperties.NameProperty)).ToArray();

                Assert.Equal(new[]
                {
                    "Usar esta palavra-passe numa conta",
                    "Copiar a palavra-passe gerada",
                    "Gerar outra palavra-passe",
                    "Comprimento da palavra-passe",
                    "Letras maiúsculas",
                    "Letras minúsculas",
                    "Números",
                    "Símbolos",
                    "Mais opções",
                    "Evitar caracteres parecidos",
                    "Comprimento exato, de 4 a 256"
                }, stops);

                // O deslizador anda com as setas, sem rato. O valor chega ao view model depois do
                // atraso que impede uma password nova por cada pixel arrastado.
                var slider = (Slider)page.FindName("LengthSlider");
                var length = fixture.Shell.Generator.Length;
                slider.Value = slider.Value - slider.SmallChange;
                Wait(TimeSpan.FromMilliseconds(300));
                Assert.Equal(1, slider.SmallChange);
                Assert.Equal(length - 1, fixture.Shell.Generator.Length);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    [Fact]
    public void TheGeneratorRendersAtEveryPrototypeSize()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Gerador"));
                var content = (FrameworkElement)window.Content;

                EntriesRenderTests.RenderAll(content, "Gerador");
                fixture.Shell.Generator.ShowMoreOptions = true;
                EntriesRenderTests.RenderAll(content, "GeradorAvancado");

                // Sem tipos escolhidos: o aviso ocupa o lugar da password.
                var generator = fixture.Shell.Generator;
                generator.Uppercase = generator.Lowercase = generator.Digits = generator.Symbols = false;
                EntriesRenderTests.RenderAll(content, "GeradorSemTipos");
                Assert.False(generator.HasPassword);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    private static void Wait(TimeSpan duration)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        WpfTestHost.Settle();
    }

    private static T Single<T>(DependencyObject root) where T : DependencyObject =>
        Descendants(root).OfType<T>().Single();

    /// <summary>Os controlos que o teclado alcança, pela ordem em que estão na árvore.</summary>
    private static List<FrameworkElement> Focusable(DependencyObject root) =>
        [.. Descendants(root).OfType<FrameworkElement>()
            .Where(element => element is Control { IsTabStop: true, IsEnabled: true, Visibility: Visibility.Visible } and not RepeatButton and not Thumb)];

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
