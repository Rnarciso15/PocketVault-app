// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.ClipboardGuard;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        var settings = GuardSettings.LoadOrDefault(GuardSettings.DefaultPath());
        using var server = new GuardHttpServer(settings.Port, settings.AllowedOrigins, new WindowsClipboardHistoryCleaner());
        server.Start();

        using var tray = new TrayIconHost();
        Application.Run();
    }
}
