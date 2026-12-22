// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Views;

/// <summary>Definições: Geral, Segurança e Sobre. O separador escolhido é a secção do shell.</summary>
public partial class SettingsView : System.Windows.Controls.UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // Instalado pela Microsoft Store, o Windows gere o Menu Iniciar, os atalhos e o arranque: a secção não se aplica.
#if POCKETVAULT_PORTABLE
        // Canal Portable (ADR-0104): sem integração com o Windows do computador anfitrião.
        WindowsSection.Visibility = System.Windows.Visibility.Collapsed;
#else
        if (PocketVault.Infrastructure.Windows.PackagedApp.IsPackaged) WindowsSection.Visibility = System.Windows.Visibility.Collapsed;
#endif
    }
}
