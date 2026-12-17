// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketVault.App.Presentation;
using PocketVault.App.Views;

namespace PocketVault.UnitTests;

/// <summary>O passo a passo do kit: um passo de cada vez, com dados sintéticos. Com <c>POCKETVAULT_CAPTURE_DIR</c> grava uma captura por passo.</summary>
public sealed class RecoveryKitDialogTests
{
    [Fact]
    public void TheDialogShowsOneStepAtATimeAndBlursTheOwner()
    {
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_CAPTURE_DIR");
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture(kitRequirement: new FileRecoveryKitRequirementStore(
                Path.Combine(Path.GetTempPath(), "PocketVault-kit-dialog", Guid.NewGuid().ToString("N"), "pending.flag")));
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var kit = fixture.Shell.RecoveryKit;
                var owner = new Window { Content = new System.Windows.Controls.Border { Width = 600, Height = 400 }, Width = 800, Height = 600,
                    Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                owner.Show();
                var dialog = new RecoveryKitDialog(kit) { Owner = owner, Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                dialog.Show(); dialog.UpdateLayout(); WpfTestHost.Settle();

                Assert.NotNull(owner.Content is UIElement c ? c.Effect as System.Windows.Media.Effects.BlurEffect : null);
                Assert.Equal("Passo 1 de 3", Text(dialog, "StepLabel"));
                Assert.Equal(Visibility.Visible, Panel(dialog, "Step1").Visibility);
                Assert.Equal(Visibility.Collapsed, Panel(dialog, "Step2").Visibility);
                Capture(dialog, directory, "kit-passo1");

                var type = typeof(RecoveryKitViewModel);
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                type.GetProperty("RecoveryCode")!.SetValue(kit, "PVKR1-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX");
                type.GetMethod("Changed", flags)!.Invoke(kit, ["IsShowingCode"]);
                WpfTestHost.Settle(); dialog.UpdateLayout();
                Assert.Equal("Passo 2 de 3", Text(dialog, "StepLabel"));
                Assert.Equal(Visibility.Visible, Panel(dialog, "Step2").Visibility);
                Capture(dialog, directory, "kit-passo2");

                ((System.Windows.Controls.Button)dialog.FindName("NextButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                WpfTestHost.Settle(); dialog.UpdateLayout();
                Assert.Equal("Passo 3 de 3", Text(dialog, "StepLabel"));
                Assert.Equal(Visibility.Visible, Panel(dialog, "Step3").Visibility);
                Capture(dialog, directory, "kit-passo3");

                dialog.Close();
                Assert.Null(((UIElement)owner.Content).Effect);
                owner.Close();
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private static string Text(Window w, string name) => ((System.Windows.Controls.TextBlock)w.FindName(name)).Text;
    private static System.Windows.Controls.Panel Panel(Window w, string name) => (System.Windows.Controls.Panel)w.FindName(name);

    private static void Capture(Window w, string? directory, string name)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        FrameworkElement root = w;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(file);
    }
}
