// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App.Views;

namespace PocketVault.UnitTests;

/// <summary>
/// Gera capturas da barra do editor Markdown com dados sintéticos, só quando <c>POCKETVAULT_CAPTURE_DIR</c> aponta para uma pasta
/// ignorada pelo Git (por exemplo <c>artifacts/</c>). Sem a variável é um teste vazio: nada é escrito.
/// </summary>
public sealed class NotesToolbarCaptureTests
{
    [Theory]
    [InlineData(1180, 96)]
    [InlineData(760, 96)]
    [InlineData(520, 96)]
    [InlineData(1180, 192)]
    public void CaptureToolbar(int width, int dpi)
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        var label = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_LABEL") ?? "capture";
        Directory.CreateDirectory(directory);
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var notes = fixture.Shell.Notes;
                WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
                notes.Title = "Nota sintética";
                notes.Content = "# Título\n\nTexto com **negrito**, *itálico* e `código`.\n\n- item um\n- item dois\n\n> citação sintética";
                var view = new NotesView { DataContext = notes };
                var surface = new System.Windows.Controls.Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg"), Child = view };
                var window = new Window { Content = surface, Width = width, Height = 560, Left = -20000, Top = -20000,
                    ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                    Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg") };
                window.Show();
                window.UpdateLayout();
                WpfTestHost.Settle();
                var scale = dpi / 96.0;
                var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(560 * scale), dpi, dpi, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = File.Create(Path.Combine(directory, $"{label}-{width}w-{dpi}dpi.png"))) encoder.Save(file);
                window.Close();
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    [Fact]
    public void TheSingleKitScreenShowsCodeActionsAndThreeGroupBoxes()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture(kitRequirement: new PocketVault.App.Presentation.FileRecoveryKitRequirementStore(
                Path.Combine(Path.GetTempPath(), "PocketVault-kit-capture", Guid.NewGuid().ToString("N"), "pending.flag")));
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var kit = fixture.Shell.RecoveryKit;
                var type = typeof(PocketVault.App.Presentation.RecoveryKitViewModel);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                type.GetField("_printer", flags)!.SetValue(kit, new NoopPrinter());
                type.GetProperty("RecoveryCode")!.SetValue(kit, "PVKR1-MARCADOR");
                type.GetMethod("DrawPositions", flags)!.Invoke(kit, null);
                type.GetMethod("Changed", flags)!.Invoke(kit, ["IsShowingCode"]);
                type.GetMethod("Changed", flags)!.Invoke(kit, ["CanPrint"]);
                var view = new RecoveryKitSetupView { DataContext = kit };
                var surface = new System.Windows.Controls.Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg"), Child = view };
                var window = new Window { Content = surface, Width = 900, Height = 1000, Left = -20000, Top = -20000,
                    ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                var names = FindAll<System.Windows.FrameworkElement>(view).Select(System.Windows.Automation.AutomationProperties.GetName).ToHashSet();
                Assert.Contains("Primeiro grupo pedido", names);
                Assert.Contains("Segundo grupo pedido", names);
                Assert.Contains("Terceiro grupo pedido", names);
                Assert.Contains(FindAll<System.Windows.Controls.Button>(view), b => b.Content as string == "Imprimir…" && b.IsVisible);
                Assert.Contains(FindAll<System.Windows.Controls.Button>(view), b => b.Content as string == "Bloquear o cofre e fazer isto mais tarde");
                Assert.DoesNotContain("Confirmar código de recuperação", names);   // já não se escreve o código inteiro
                foreach (var block in FindAll<System.Windows.Controls.TextBlock>(view))
                    if (System.Windows.Automation.AutomationProperties.GetName(block) == "Código de recuperação completo")
                        block.Text = "PVKR1-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX (ocultado na captura)";
                window.UpdateLayout(); WpfTestHost.Settle();
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                    var bitmap = new RenderTargetBitmap(900, 1000, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, "kit-ecra-unico.png")); encoder.Save(file);
                }
                window.Close();
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private sealed class NoopPrinter : PocketVault.App.Presentation.IRecoveryKitPrinter
    {
        public Task<PocketVault.App.Presentation.RecoveryKitPrintResult> PrintAsync(string document, CancellationToken cancellationToken = default)
            => Task.FromResult(new PocketVault.App.Presentation.RecoveryKitPrintResult(PocketVault.App.Presentation.RecoveryKitPrintOutcome.Cancelled));
    }

    [Fact]
    public void CaptureMandatoryKitStep()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture(kitRequirement: new PocketVault.App.Presentation.FileRecoveryKitRequirementStore(
                Path.Combine(Path.GetTempPath(), "PocketVault-kit-capture", Guid.NewGuid().ToString("N"), "pending.flag")));
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var view = new RecoveryKitSetupView { DataContext = fixture.Shell.RecoveryKit };
                var surface = new System.Windows.Controls.Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg"), Child = view };
                var window = new Window { Content = surface, Width = 900, Height = 900, Left = -20000, Top = -20000,
                    ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                var bitmap = new RenderTargetBitmap(900, 900, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = File.Create(Path.Combine(directory, "kit-obrigatorio-passo1.png"))) encoder.Save(file);
                // Passo 2: o código real nunca vai para a captura; o texto é substituído por uma máscara fixa.
                // O fixture não tem cofre real para o kit: força-se o estado do passo 2 com um texto de marcação, nunca um código.
                var kit = fixture.Shell.RecoveryKit;
                typeof(PocketVault.App.Presentation.RecoveryKitViewModel).GetProperty("RecoveryCode")!.SetValue(kit, "PVKR1-MARCADOR");
                typeof(PocketVault.App.Presentation.RecoveryKitViewModel).GetMethod("Changed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.Invoke(kit, new object[] { "IsShowingCode" });
                window.UpdateLayout(); WpfTestHost.Settle();
                foreach (var block in FindAll<System.Windows.Controls.TextBlock>(view))
                    if (System.Windows.Automation.AutomationProperties.GetName(block) == "Código de recuperação completo")
                        block.Text = "PVKR1-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX (ocultado na captura)";
                window.UpdateLayout(); WpfTestHost.Settle();
                bitmap = new RenderTargetBitmap(900, 900, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = File.Create(Path.Combine(directory, "kit-obrigatorio-passo2.png"))) encoder.Save(file);
                
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    /// <summary>Ecrãs de bloqueio para o vídeo do percurso: criar cofre e recuperar com o kit. Dados sintéticos, nenhum código real.</summary>
    [Fact]
    public void CaptureLockedJourney()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture(kitRequirement: new PocketVault.App.Presentation.FileRecoveryKitRequirementStore(
                Path.Combine(Path.GetTempPath(), "PocketVault-kit-capture", Guid.NewGuid().ToString("N"), "pending.flag")));
            try
            {
                var view = new LockedView { DataContext = fixture.Shell };
                var surface = new System.Windows.Controls.Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg"), Child = view };
                var window = new Window { Content = surface, Width = 900, Height = 900, Left = -20000, Top = -20000,
                    ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                void Shot(string name)
                {
                    window.UpdateLayout(); WpfTestHost.Settle();
                    var bitmap = new RenderTargetBitmap(900, 900, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name)); encoder.Save(file);
                }
                Shot("percurso-1-criar-cofre.png");
                fixture.Shell.StartVaultRecovery();
                Shot("percurso-5-recuperar-com-kit.png");
                window.Close();
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    /// <summary>Estados do gerador Desktop para o vídeo: predefinição, sem símbolos, comprimento 8 e nenhum tipo escolhido.</summary>
    [Fact]
    public void CaptureGeneratorStates()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var generator = fixture.Shell.Generator;
                generator.EnsurePassword();
                var view = new GeneratorView { DataContext = generator };
                var surface = new System.Windows.Controls.Border { Background = (Brush)System.Windows.Application.Current.FindResource("Pv.Bg"), Child = view };
                var window = new Window { Content = surface, Width = 900, Height = 900, Left = -20000, Top = -20000,
                    ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                void Shot(string name)
                {
                    window.UpdateLayout(); WpfTestHost.Settle();
                    var bitmap = new RenderTargetBitmap(900, 900, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(directory, name)); encoder.Save(file);
                }
                generator.ShowMoreOptions = true;
                Shot("gerador-1-predefinicao.png");
                generator.Symbols = false; generator.Length = 12;
                Shot("gerador-2-sem-simbolos-12.png");
                generator.Uppercase = false; generator.Lowercase = false; generator.Digits = false;
                Shot("gerador-3-nenhum-tipo.png");
                window.Close();
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
