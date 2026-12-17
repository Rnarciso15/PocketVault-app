// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App;
using PocketVault.Core.Backups;

namespace PocketVault.UnitTests;

/// <summary>Captura da página Backups com dados sintéticos, só com <c>POCKETVAULT_CAPTURE_DIR</c> definido.</summary>
public sealed class BackupsCaptureTests
{
    [Fact]
    public void CaptureBackupsPage()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell, Width = 1180, Height = 900, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                var now = DateTimeOffset.UtcNow;
                fixture.Backups.Listed = [.. Enumerable.Range(0, 3).Select(i => new BackupDescriptor($"backup-{i}.pvbak-full", now.AddDays(-2 - i * 3), 4_320_000 - i * 20_000))];
                WpfTestHost.Pump(fixture.UnlockAsync());
                var page = fixture.Shell.BackupPage; var t = typeof(PocketVault.App.Presentation.BackupsViewModel);
                var f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                t.GetField("_export", f)!.SetValue(page, new NullExport());
                t.GetField("_exportPicker", f)!.SetValue(page, new NullPicker());
                t.GetField("_sessionOf", f)!.SetValue(page, (Func<PocketVault.Core.Vaults.IVaultSession?>)(() => fixture.Shell.Session));
                t.GetMethod("Changed", f)!.Invoke(page, ["CanExport"]);
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Backups"));
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                Directory.CreateDirectory(directory);
                var root = (FrameworkElement)window.Content;
                var bitmap = new RenderTargetBitmap(1180, 900, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(directory, "backups.png")); encoder.Save(file);
            }
            finally { window.Close(); WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    /// <summary>Captura do passo «Origem» da importação (quatro origens), só com <c>POCKETVAULT_CAPTURE_DIR</c> definido.</summary>
    [Fact]
    public void CaptureImportOriginStep()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell, Width = 1180, Height = 900, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                fixture.Shell.ImportPage.IsKeePassSource = true;
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Importar"));
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                Directory.CreateDirectory(directory);
                var root = (FrameworkElement)window.Content;
                var bitmap = new RenderTargetBitmap(1180, 900, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(directory, "import-origin.png")); encoder.Save(file);
            }
            finally { window.Close(); WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    /// <summary>Captura do editor com o botão «Verificar», só com <c>POCKETVAULT_CAPTURE_DIR</c> definido.</summary>
    [Fact]
    public void CaptureEntryEditorWithPwnedButton()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell, Width = 1180, Height = 900, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                fixture.Shell.Workspace.PwnedChecker = new PocketVault.Application.Security.PwnedPasswordChecker(new NullRange());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Palavras-passe"));
                WpfTestHost.Pump(fixture.Shell.Workspace.NewEntryAsync());
                fixture.Shell.Workspace.Draft.Name = "Exemplo"; fixture.Shell.Workspace.Draft.Password = "password";
                window.Show(); window.UpdateLayout(); WpfTestHost.Settle();
                Directory.CreateDirectory(directory);
                var root = (FrameworkElement)window.Content;
                var bitmap = new RenderTargetBitmap(1180, 900, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(directory, "editor-pwned.png")); encoder.Save(file);
            }
            finally { window.Close(); WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private sealed class NullRange : PocketVault.Application.Security.IPwnedRangeSource
    { public Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken) => Task.FromResult(""); }

    private sealed class NullExport : PocketVault.Application.Export.IPasswordExportService
    {
        public Task<bool> VerifyPasswordAsync(PocketVault.Core.Vaults.IVaultSession s, string p, CancellationToken c = default) => Task.FromResult(true);
        public Task<int> ExportAsync(PocketVault.Core.Vaults.IVaultSession s, Stream d, CancellationToken c = default) => Task.FromResult(0);
    }
    private sealed class NullPicker : PocketVault.App.ICsvExportPicker { public string? PickCsvToSave() => null; }
}
