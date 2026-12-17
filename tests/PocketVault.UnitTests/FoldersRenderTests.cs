// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.App.Views;
using PocketVault.Core.Vaults;

using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using ListBox = System.Windows.Controls.ListBox;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using TextBox = System.Windows.Controls.TextBox;

namespace PocketVault.UnitTests;

/// <summary>
/// Favoritos, Pastas, a pasta aberta e o diálogo de mudar o nome, desenhados nos tamanhos aprovados
/// com dados sintéticos. Com POCKETVAULT_TEST_RENDER_DIR definido deixa os PNG para a comparação.
/// </summary>
public sealed class FoldersRenderTests
{
    private const string LongFolder = "Associação de Pais da Escola Básica de Santo António";

    [Fact]
    public void FavoritesFoldersAndAnOpenedFolderRenderAtEveryPrototypeSize()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                EntriesRenderTests.Seed(fixture);
                fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), "Portal da escola", "pessoa@exemplo.pt", "K7#mQ9!vT2@pL8*Z-sintetica", "", "", LongFolder, [], false, 1));
                fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), "Router de casa", "admin", "K7#mQ9!vT2@pL8*Z-sintetica", "", "", "", [], false, 1));
                WpfTestHost.Pump(fixture.UnlockAsync());
                var shell = fixture.Shell;
                var content = (FrameworkElement)window.Content;

                WpfTestHost.Pump(shell.NavigateAsync("Favoritos"));
                EntriesRenderTests.RenderAll(content, "Favoritos");
                AssertTheFooterFollowsTheList(content, (FrameworkElement)window.FindName("FavoritesPage"), "EntriesList", "Favoritos-dica");

                WpfTestHost.Pump(shell.NavigateAsync("Categorias"));
                EntriesRenderTests.RenderAll(content, "Pastas");
                var folders = (CategoriesView)window.FindName("FoldersPage");
                AssertTheFooterFollowsTheList(content, folders, "FolderList", "Pastas-nota");
                AssertTheRowMenuOffersOnlyWhatExists(folders, shell.Workspace);

                // «A mudar…» no cabeçalho só enquanto a mudança corre; escondido em repouso.
                var renaming = (FrameworkElement)folders.FindName("RenamingState");
                Assert.Equal(Visibility.Collapsed, renaming.Visibility);
                var pending = new TaskCompletionSource<IReadOnlyList<LoginEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Vault.PendingRead = pending;
                fixture.Dialogs.FolderName = "Pasta renomeada";
                var rename = shell.Workspace.RenameFolderCommand.ExecuteAsync(shell.Workspace.FolderRows.First(row => row.CanRename && row.Name != LongFolder));
                WpfTestHost.Pump(Task.Delay(300));
                Assert.Equal(Visibility.Visible, renaming.Visibility);
                BackupsPageTests.RenderEverywhere(content, "Pastas-a-mudar");
                fixture.Vault.PendingRead = null;
                pending.SetResult(fixture.Vault.Items.ToArray());
                WpfTestHost.Pump(rename);
                Assert.Equal(Visibility.Collapsed, renaming.Visibility);
                WpfTestHost.Pump(shell.NavigateAsync("Categorias"));

                WpfTestHost.Pump(shell.Workspace.OpenCategoryCommand.ExecuteAsync(shell.Workspace.FolderRows.Single(row => row.Name == LongFolder)));
                Assert.True(shell.CategoriesSelected);
                EntriesRenderTests.RenderAll(content, "PastaAberta");

                // A pasta aberta com uma entrada escolhida: a lista encolhe e o detalhe fica ao lado, como em Entradas.
                var entry = shell.Favorites.Items[0];
                WpfTestHost.Pump(shell.Favorites.SelectAsync(entry));
                EntriesRenderTests.RenderAll(content, "PastaAbertaDetalhe");
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    /// <summary>
    /// O menu de uma linha age sobre essa linha: é o que a partilha do mesmo menu por todas as
    /// linhas podia estragar, e é o que faria «Mudar o nome» renomear a pasta errada.
    /// </summary>
    [Fact]
    public void TheRowMenuActsOnTheRowItWasOpenedFrom()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = Offscreen(new MainWindow { DataContext = fixture.Shell });
            try
            {
                EntriesRenderTests.Seed(fixture);
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Categorias"));
                var content = (FrameworkElement)window.Content;
                WindowLayout.Apply(content, 1180, 720);
                content.UpdateLayout();
                WpfTestHost.Settle();

                var folders = (CategoriesView)window.FindName("FoldersPage");
                var list = (ListBox)folders.FindName("FolderList");
                var index = fixture.Shell.Workspace.FolderRows.Select((row, position) => (row, position)).First(pair => pair.row.Name == "Trabalho").position;
                var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
                var menu = (ContextMenu)container.ContextMenu!;

                menu.PlacementTarget = container;
                menu.IsOpen = true;
                WpfTestHost.Settle();
                var rename = menu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "Mudar o nome");
                Assert.Equal("Trabalho", ((FolderRowItem)rename.DataContext).Name);

                fixture.Dialogs.FolderName = "Escritório";
                var renameCommand = fixture.Shell.Workspace.RenameFolderCommand;
                var executionFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var executionStarted = false;
                PropertyChangedEventHandler trackExecution = (_, args) =>
                {
                    if (args.PropertyName != nameof(renameCommand.IsExecuting)) return;
                    if (renameCommand.IsExecuting) executionStarted = true;
                    else if (executionStarted) executionFinished.TrySetResult();
                };
                renameCommand.PropertyChanged += trackExecution;
                try
                {
                    // O clique chega a um ICommand async-void. Dispatcher idle não garante que
                    // o trabalho de leitura/atualização já terminou; espera o estado real do comando.
                    rename.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, rename));
                    WpfTestHost.Pump(executionFinished.Task);
                }
                finally { renameCommand.PropertyChanged -= trackExecution; }
                menu.IsOpen = false;
                WpfTestHost.Settle();

                Assert.Equal("Trabalho", fixture.Dialogs.LastFolderAsked);
                Assert.Equal(4, fixture.Vault.Items.Count(entry => entry.Category == "Escritório"));
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    private static Window Offscreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000; window.Top = -20000; window.Width = 1180; window.Height = 720;
        window.ShowActivated = false; window.ShowInTaskbar = false;
        window.Show();
        return window;
    }

    /// <summary>Mil pastas: a lista continua a construir só o que se vê.</summary>
    [Fact]
    public void AThousandFoldersStayVirtualized()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                fixture.Vault.Items.Clear();
                for (var index = 0; index < 1000; index++)
                    fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), $"Entrada {index:0000}", "pessoa@exemplo.pt", "K7#mQ9!vT2@pL8*Z-sintetica", "", "", $"Pasta {index:0000}", [], false, 1));
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Categorias"));
                var content = (FrameworkElement)window.Content;
                WindowLayout.Apply(content, 1180, 720);
                DesignSystemTests.Render(content, "Pastas-mil", new Size(1180, 720));

                var list = (ListBox)((CategoriesView)window.FindName("FoldersPage")).FindName("FolderList");
                Assert.Equal(1000, list.Items.Count);
                var realized = Enumerable.Range(0, list.Items.Count).Count(index => list.ItemContainerGenerator.ContainerFromIndex(index) is not null);
                Assert.InRange(realized, 1, 40);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    [Fact]
    public void TheRenameDialogOnlySavesANameThatIsNewAndNotEmpty()
    {
        WpfTestHost.Run(() =>
        {
            var dialog = new RenameFolderDialog("Trabalho", 18);
            try
            {
                var name = (TextBox)dialog.FindName("NameBox");
                var save = (Button)dialog.FindName("SaveButton");
                var note = (TextBlock)dialog.FindName("Note");

                Assert.Equal("Trabalho", name.Text);
                Assert.Equal(LoginEntryLimits.Category, name.MaxLength);
                Assert.Equal("As 18 palavras-passe desta pasta passam a usar o novo nome.", note.Text);
                // O nome de sempre não é resposta: Enter com ele não faz nada.
                Assert.False(save.IsEnabled);

                name.Text = "   ";
                Assert.False(save.IsEnabled);
                name.Text = " Escritório ";
                Assert.True(save.IsEnabled);
                Assert.Null(dialog.NewName);

                DesignSystemTests.Render((FrameworkElement)dialog.FindName("Body"), "PastaRenomear", new Size(480, 260));
                DesignSystemTests.Render((FrameworkElement)dialog.FindName("Body"), "PastaRenomear", new Size(480, 260), 1.5);

                var single = new RenameFolderDialog("Casa", 1);
                Assert.Equal("A palavra-passe desta pasta passa a usar o novo nome.", ((TextBlock)single.FindName("Note")).Text);
                single.Close();
            }
            finally { dialog.Close(); }
        });
    }

    private static void AssertTheFooterFollowsTheList(FrameworkElement content, FrameworkElement page, string listName, string render)
    {
        WindowLayout.Apply(content, 1180, 720);
        DesignSystemTests.Render(content, render, new Size(1180, 720));

        var list = (FrameworkElement)page.FindName(listName);
        var panel = Assert.IsType<FooterPanel>(VisualTreeHelper.GetParent(list));
        var footer = (FrameworkElement)panel.Children[1];
        // A origem de um elemento fica dentro da sua margem: é o espaço da nota, não da lista.
        var top = footer.TranslatePoint(new Point(0, 0), panel).Y - footer.Margin.Top;

        // A nota começa onde a lista acaba, e a lista não foi esticada até ao fundo da página.
        Assert.InRange(top, list.ActualHeight - 1, list.ActualHeight + 1);
        var bottom = top + footer.Margin.Top + footer.ActualHeight + footer.Margin.Bottom;
        Assert.True(bottom < panel.ActualHeight, $"A nota de {render} ficou colada ao fundo da página.");
    }

    private static void AssertTheRowMenuOffersOnlyWhatExists(CategoriesView page, EntriesWorkspaceViewModel workspace)
    {
        var list = (ListBox)page.FindName("FolderList");
        var first = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var menu = Assert.IsType<ContextMenu>(first.ContextMenu);
        var items = menu.Items.OfType<MenuItem>().ToArray();

        Assert.Equal(new[] { "Abrir", "Mudar o nome" }, items.Select(item => (string)item.Header));
        Assert.True(items[0].IsEnabled);
        Assert.True(items[1].IsEnabled);

        // «Sem pasta» não é uma pasta: não tem menu nem ações de linha.
        Assert.True(workspace.FolderRows[^1].IsUnfiled);
        var unfiled = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1);
        Assert.Null(unfiled.ContextMenu);
    }
}
