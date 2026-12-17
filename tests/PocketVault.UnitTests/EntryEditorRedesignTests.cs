// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// O editor como diálogo do redesign: o título diz o que se está a fazer, e o diálogo cabe na
/// janela em todos os tamanhos aprovados, com o rodapé sempre à vista.
/// </summary>
public sealed class EntryEditorRedesignTests
{
    [Fact]
    public async Task TheHeadingSaysNewOrEdit()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        await fixture.Shell.Workspace.NewEntryAsync();
        Assert.Equal("Nova palavra-passe", fixture.Shell.Workspace.EditorHeading);
        fixture.Shell.Workspace.CloseEditor();

        await fixture.Shell.Favorites.EditCommand.ExecuteAsync(fixture.Shell.Favorites.Items[0]);
        Assert.Equal("Editar palavra-passe", fixture.Shell.Workspace.EditorHeading);
        Assert.Empty(fixture.Shell.Workspace.Draft.Password);
    }

    [Fact]
    public void TheEditorDialogFitsEveryPrototypeSize()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var content = (FrameworkElement)window.Content;
                var dialog = (FrameworkElement)window.FindName("EditorDialog");

                WpfTestHost.Pump(fixture.Shell.Workspace.NewEntryAsync());
                RenderAndCheck(content, dialog, "EditorNovo");

                fixture.Shell.Workspace.CloseEditor();
                WpfTestHost.Pump(fixture.Shell.Favorites.EditCommand.ExecuteAsync(fixture.Shell.Favorites.Items.First(item => item.IsFavorite)));
                RenderAndCheck(content, dialog, "EditorEditar");
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    private static void RenderAndCheck(FrameworkElement content, FrameworkElement dialog, string name)
    {
        foreach (var (label, size, width) in new[] { ("normal", new Size(1180, 720), 560.0), ("compacta", new Size(900, 560), 520.0), ("critica", new Size(910, 480), 520.0) })
        {
            WindowLayout.Apply(content, size.Width, size.Height);
            DesignSystemTests.Render(content, $"{name}-{label}", size);
            if (label == "compacta") DesignSystemTests.Render(content, $"{name}-{label}", size, 1.25);
            if (label == "critica") DesignSystemTests.Render(content, $"{name}-{label}", size, 1.5);
            Assert.Equal(width, dialog.ActualWidth);
            // O diálogo nunca passa da janela: o corpo encolhe e faz scroll, e os botões ficam.
            Assert.True(dialog.ActualHeight <= size.Height - 24, $"{name} {label}: diálogo com {dialog.ActualHeight} px numa janela de {size.Height}.");
        }
    }
}
