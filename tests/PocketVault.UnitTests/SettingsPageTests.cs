// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.App.Views;

using Button = System.Windows.Controls.Button;
using Size = System.Windows.Size;

namespace PocketVault.UnitTests;

/// <summary>
/// Definições com separadores: Geral (Windows e atalhos), Segurança e Sobre. Cada separador é uma
/// secção do shell; a versão vem dos metadados da compilação.
/// </summary>
public sealed class SettingsPageTests
{
    [Theory]
    [InlineData("0.5.0", "0.5.0", null)]
    [InlineData("0.5.0-alpha+0123456789abcdef", "0.5.0-alpha", "0123456")]
    [InlineData("1.0.0+abc", "1.0.0", "abc")]
    [InlineData("0.3.0+", "0.3.0", null)]
    public void TheVersionIsSplitIntoNumberAndBuild(string informational, string number, string? build)
    {
        var version = AppVersion.Parse(informational);
        Assert.Equal(number, version.Number);
        Assert.Equal(build, version.Build);
        Assert.Equal($"PocketVault {number}", version.Title);
    }

    /// <summary>Nada escrito à mão: o que se mostra é o que a compilação diz de si mesma.</summary>
    [Fact]
    public void TheVersionShownIsTheOneTheBuildCarries()
    {
        var informational = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.Equal(AppVersion.Parse(informational), AppVersion.Current);
        Assert.StartsWith(AppVersion.Current.Number, informational);
    }

    [Fact]
    public async Task EachTabIsASectionAndTheSidebarFollows()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var shell = fixture.Shell;

        await shell.NavigateAsync("Atalhos");
        Assert.True(shell.ShowSettingsPage);
        Assert.True(shell.ShowShortcutsPage);
        Assert.True(shell.SettingsSelected);
        Assert.False(shell.SecuritySelected);

        await shell.NavigateAsync("Segurança");
        Assert.True(shell.ShowSettingsPage);
        Assert.True(shell.ShowSecurityPage);
        Assert.True(shell.SecuritySelected);
        Assert.False(shell.SettingsSelected);

        await shell.NavigateAsync("Sobre");
        Assert.True(shell.ShowSettingsPage);
        Assert.True(shell.ShowAboutPage);
        Assert.True(shell.SettingsSelected);
        Assert.False(shell.ShowSecurityPage);

        await shell.NavigateAsync("Backups");
        Assert.False(shell.ShowSettingsPage);
    }

    [Fact]
    public void ShortcutKeysAreDrawnOneByOne()
    {
        Assert.All(ShortcutCatalog.All, shortcut => Assert.Equal(shortcut.Gesture, string.Join(" + ", shortcut.Keys)));
        Assert.Equal(["Ctrl", "Shift", "C"], ShortcutCatalog.All.Single(shortcut => shortcut.Key == Key.C).Keys);
    }

    [Fact]
    public void EveryTabRendersAtEverySizeWithWorkingTabsAndNoDuplicatedCards()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Atalhos"));
                var content = (FrameworkElement)window.Content;
                var view = BackupsPageTests.Descendants(content).OfType<SettingsView>().Single();
                Assert.False(fixture.Shell.ShowShellHeader);

                BackupsPageTests.RenderEverywhere(content, "Definicoes-geral");
                Layout(content);
                var list = (ItemsControl)view.FindName("ShortcutList");
                Assert.Equal(ShortcutCatalog.All.Count, list.Items.Count);
                Assert.True(((Button)view.FindName("IntegrateButton")).IsTabStop);
                Assert.False(((CheckBox)view.FindName("DesktopSwitch")).IsEnabled);
                Assert.Equal(new[] { true, false, false }, new[] { "GeneralTab", "SecurityTab", "AboutTab" }.Select(name => Ui.GetIsSelected((Button)view.FindName(name))));

                // O separador é um comando de navegação como outro qualquer.
                var aboutTab = (Button)view.FindName("AboutTab");
                aboutTab.Command.Execute(aboutTab.CommandParameter);
                WpfTestHost.Pump(Task.Delay(50));
                Assert.Equal("Sobre", fixture.Shell.Section);
                BackupsPageTests.RenderEverywhere(content, "Definicoes-sobre");
                Layout(content);
                Assert.Equal(AppVersion.Current.Title, ((TextBlock)view.FindName("VersionTitle")).Text);
                Assert.True(Ui.GetIsSelected(aboutTab));

                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Segurança"));
                BackupsPageTests.RenderEverywhere(content, "Definicoes-seguranca");
                Layout(content);
                var security = BackupsPageTests.Descendants(view).OfType<SecurityView>().Single();
                Assert.Equal(Visibility.Visible, security.Visibility);
                // O cartão do Windows mudou-se para Geral; não fica repetido em Segurança.
                Assert.DoesNotContain(BackupsPageTests.Descendants(security).OfType<Button>(),
                    button => System.Windows.Automation.AutomationProperties.GetName(button) == "Integrar com o Windows neste computador");
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    private static void Layout(FrameworkElement content)
    {
        WindowLayout.Apply(content, 1180, 720);
        BackupsPageTests.Layout(content, new Size(1180, 720));
    }
}
