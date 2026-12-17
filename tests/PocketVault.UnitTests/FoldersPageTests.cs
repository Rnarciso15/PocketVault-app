// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// Pastas e Favoritos depois do redesenho: as pastas por nome com as entradas sem pasta no fim, a
/// pasta aberta como página própria, e os favoritos como a mesma lista de Entradas. Dados sintéticos.
/// </summary>
public sealed class FoldersPageTests
{
    [Fact]
    public async Task FoldersAreListedByNameWithUnfiledLastAndSearchNarrowsThem()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        var workspace = fixture.Shell.Workspace;

        Assert.Equal(new[] { "Casa", "Compras", "Pessoal", "Trabalho", "Sem pasta" }, workspace.FolderRows.Select(row => row.Name));
        Assert.Equal(4, workspace.FolderCount);
        Assert.Equal("5 palavras-passe", workspace.FolderRows[0].Subtitle);
        Assert.Equal("1 palavra-passe", workspace.FolderRows.Single(row => row.Name == "Compras").Subtitle);
        var unfiled = workspace.FolderRows[^1];
        Assert.True(unfiled.IsUnfiled);
        Assert.False(unfiled.CanRename);
        Assert.Contains("Sem pasta", unfiled.AccessibleName);

        workspace.FolderSearch = "  TRAB  ";
        Assert.Equal(new[] { "Trabalho" }, workspace.FolderRows.Select(row => row.Name));

        workspace.FolderSearch = "inexistente";
        Assert.True(workspace.HasNoFolderRows);
        Assert.True(workspace.HasNoFolderResults);
        Assert.Contains("inexistente", workspace.NoFolderRowsTitle);

        await fixture.Shell.LockAsync();
        Assert.Equal("", workspace.FolderSearch);
        Assert.Empty(workspace.FolderRows);
    }

    /// <summary>Não há pastas vazias: «Nova pasta» abre a entrada de onde a pasta vai nascer.</summary>
    [Fact]
    public async Task NewFolderOpensANewEntry()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");

        await fixture.Shell.Workspace.NewEntryCommand.ExecuteAsync();

        Assert.True(fixture.Shell.Workspace.IsCreating);
        Assert.True(fixture.Shell.Workspace.ShowEditor);
    }

    [Fact]
    public async Task AnOpenedFolderIsItsOwnPageUnderPastasWithAWayBack()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        var shell = fixture.Shell;

        await shell.Workspace.OpenCategoryCommand.ExecuteAsync(shell.Workspace.FolderRows.Single(row => row.Name == "Trabalho"));

        var favorites = shell.Favorites;
        Assert.True(favorites.IsFolderPage);
        Assert.Equal("Trabalho", favorites.Title);
        Assert.Equal(4, favorites.TotalCount);
        Assert.Equal(4, favorites.Items.Count);
        Assert.Equal("Pesquisar em Trabalho", favorites.SearchPlaceholder);
        Assert.True(favorites.CanRenameFolder);
        // O lugar na navegação é Pastas, mesmo sendo a lista de Entradas a desenhar.
        Assert.True(shell.CategoriesSelected);
        Assert.False(shell.EntriesSelected);

        await favorites.BackToFoldersCommand.ExecuteAsync();
        Assert.True(shell.ShowCategoriesPage);

        await shell.NavigateAsync("Entradas");
        Assert.False(favorites.IsFolderPage);
        Assert.Equal("Palavras-passe", favorites.Title);
        Assert.Equal(13, favorites.TotalCount);
        Assert.True(shell.EntriesSelected);
        Assert.False(shell.CategoriesSelected);
    }

    [Fact]
    public async Task UnfiledEntriesOpenLikeAFolderButHaveNoNameToChange()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        var shell = fixture.Shell;

        await shell.Workspace.OpenCategoryCommand.ExecuteAsync(shell.Workspace.FolderRows.Single(row => row.IsUnfiled));

        Assert.Equal("Sem pasta", shell.Favorites.Title);
        Assert.Single(shell.Favorites.Items);
        Assert.True(shell.Favorites.IsFolderPage);
        Assert.False(shell.Favorites.CanRenameFolder);
        Assert.False(shell.Favorites.RenameFolderCommand.CanExecute(null));
        Assert.True(shell.CategoriesSelected);
    }

    [Fact]
    public async Task RenamingFromTheFolderPageAsksAndKeepsThePageOnTheRenamedFolder()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        var shell = fixture.Shell;
        await shell.Workspace.OpenCategoryCommand.ExecuteAsync(shell.Workspace.FolderRows.Single(row => row.Name == "Trabalho"));

        fixture.Dialogs.FolderName = "Escritório";
        await shell.Favorites.RenameFolderCommand.ExecuteAsync();

        Assert.Equal(1, fixture.Dialogs.FolderNameQuestions);
        Assert.Equal("Trabalho", fixture.Dialogs.LastFolderAsked);
        Assert.Equal(4, fixture.Dialogs.LastFolderCount);
        Assert.Equal(4, fixture.Vault.Items.Count(entry => entry.Category == "Escritório"));
        Assert.DoesNotContain(fixture.Vault.Items, entry => entry.Category == "Trabalho");
        Assert.Equal("Escritório", shell.Favorites.Category);
        Assert.Equal("Escritório", shell.Favorites.Title);
        Assert.Equal(4, shell.Favorites.Items.Count);
        Assert.True(shell.CategoriesSelected);
    }

    /// <summary>
    /// «A mudar…» só enquanto a mudança está mesmo a correr: não durante o diálogo, e some no sucesso e
    /// no erro. A página continua usável enquanto isso.
    /// </summary>
    [Fact]
    public async Task TheBusyTextShowsOnlyWhileTheRenameRunsAndClearsOnSuccessAndError()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        var workspace = fixture.Shell.Workspace;
        var busyDuringQuestion = true;
        fixture.Dialogs.FolderName = "Escritório";
        fixture.Dialogs.OnFolderQuestion = () => busyDuringQuestion = workspace.RenameCategoryCommand.IsBusyVisible;

        var pending = new TaskCompletionSource<IReadOnlyList<LoginEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Vault.PendingRead = pending;
        var rename = workspace.RenameFolderCommand.ExecuteAsync(workspace.FolderRows.Single(row => row.Name == "Trabalho"));
        await Task.Delay(400);

        Assert.False(busyDuringQuestion);
        Assert.True(workspace.RenameCategoryCommand.IsBusyVisible);
        Assert.False(workspace.IsBusy);
        workspace.FolderSearch = "Esc";
        workspace.FolderSearch = "";

        fixture.Vault.PendingRead = null;
        pending.SetResult(fixture.Vault.Items.ToArray());
        await rename;
        Assert.False(workspace.RenameCategoryCommand.IsBusyVisible);
        Assert.Contains(fixture.Vault.Items, entry => entry.Category == "Escritório");

        fixture.Vault.FailSave = true;
        fixture.Dialogs.FolderName = "Casa";
        await workspace.RenameFolderCommand.ExecuteAsync(workspace.FolderRows.Single(row => row.Name == "Escritório"));
        Assert.False(workspace.RenameCategoryCommand.IsBusyVisible);
        Assert.False(workspace.RenameCategoryCommand.IsExecuting);
        Assert.Contains("Volta a tentar", fixture.Shell.Status);
    }

    [Fact]
    public async Task CancellingTheNameChangesNothingAndUnfiledIsNeverAsked()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        var workspace = fixture.Shell.Workspace;

        fixture.Dialogs.FolderName = null;
        await workspace.RenameFolderCommand.ExecuteAsync(workspace.FolderRows.Single(row => row.Name == "Trabalho"));

        Assert.Equal(1, fixture.Dialogs.FolderNameQuestions);
        Assert.Equal(4, fixture.Vault.Items.Count(entry => entry.Category == "Trabalho"));
        Assert.Null(workspace.RenameSource);
        Assert.Equal("", workspace.RenameTarget);

        await workspace.RenameFolderCommand.ExecuteAsync(workspace.FolderRows.Single(row => row.IsUnfiled));
        Assert.Equal(1, fixture.Dialogs.FolderNameQuestions);
    }

    [Fact]
    public async Task FavoritesAreTheEntriesListWithTheirOwnSearchTextAndHint()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        var favorites = fixture.Shell.Favorites;

        await fixture.Shell.NavigateAsync("Favoritos");

        Assert.Equal("Favoritos", favorites.Title);
        Assert.Equal(3, favorites.TotalCount);
        Assert.Equal(3, favorites.Items.Count);
        Assert.All(favorites.Items, item => Assert.True(item.IsFavorite));
        Assert.Equal("Pesquisar nos favoritos", favorites.SearchPlaceholder);
        Assert.True(favorites.ShowFavoritesHint);
        Assert.True(fixture.Shell.FavoritesOnlySelected);

        await fixture.Shell.NavigateAsync("Entradas");
        Assert.False(favorites.ShowFavoritesHint);
        Assert.Equal("Pesquisar por nome, utilizador ou site", favorites.SearchPlaceholder);
        Assert.Equal(13, favorites.TotalCount);
    }

    /// <summary>Entrar em Entradas ou Favoritos pela navegação sai da pasta que estivesse aberta.</summary>
    [Fact]
    public async Task NavigatingAwayLeavesTheOpenedFolder()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture);
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Categorias");
        await fixture.Shell.Workspace.OpenCategoryCommand.ExecuteAsync(fixture.Shell.Workspace.FolderRows.Single(row => row.Name == "Casa"));
        Assert.True(fixture.Shell.Favorites.IsFolderPage);

        await fixture.Shell.NavigateAsync("Favoritos");

        Assert.False(fixture.Shell.Favorites.IsFolderPage);
        Assert.Equal("Favoritos", fixture.Shell.Favorites.Title);
        Assert.True(fixture.Shell.FavoritesOnlySelected);
        Assert.False(fixture.Shell.CategoriesSelected);
    }

    /// <summary>Doze entradas em quatro pastas, mais uma sem pasta nenhuma.</summary>
    private static void Seed(PresentationFixture fixture)
    {
        EntriesRenderTests.Seed(fixture);
        fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), "Router de casa", "admin", "K7#mQ9!vT2@pL8*Z-sintetica", "", "", "", [], false, 1));
    }
}
