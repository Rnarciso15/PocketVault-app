// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.ClipboardGuard;

/// <summary>
/// The only UI this app has: a visible tray icon so the owner always knows it is running, and a
/// single "Sair" action. There is no window, no settings dialog — editing
/// clipboardguard.settings.json by hand is the only way to change the port or allowed origins,
/// which matches how small this app is meant to stay.
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIconHost()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Sair", null, (_, _) => Application.Exit());

        _icon = new NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Shield,
            Text = "PocketVault ClipboardGuard",
            Visible = true,
            ContextMenuStrip = menu,
        };
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
