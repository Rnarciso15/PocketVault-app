// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App;

namespace PocketVault.UnitTests;

/// <summary>
/// Renders reais (WPF, dados sintéticos) para o guia «Instalar numa pen» da Ajuda: o ecrã de criar o cofre e o cofre aberto, com o
/// título do canal Portable na janela. Só correm com <c>POCKETVAULT_CAPTURE_DIR</c> definido. Não mostram nenhum código de recuperação.
/// </summary>
public sealed class PortableCaptureTests
{
    private const string PortableTitle = "PocketVault Portable (experimental)";

    [Fact]
    public void CapturePortableGuideScreens()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        WpfTestHost.Run(() =>
        {
            Directory.CreateDirectory(directory);
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell, Title = PortableTitle, Width = 1180, Height = 760, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                Save(window, Path.Combine(directory, "portable-criar-cofre.png"));
                WpfTestHost.Pump(fixture.UnlockAsync());
                window.UpdateLayout(); WpfTestHost.Settle();
                Save(window, Path.Combine(directory, "portable-cofre-aberto.png"));
            }
            finally { window.Close(); WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private static void Save(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        const double scale = 2.0;
        var bitmap = new RenderTargetBitmap((int)(1180 * scale), (int)(760 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
