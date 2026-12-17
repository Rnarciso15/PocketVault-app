// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// Regressions found while driving the real window: state that survives a lock, and
/// filters that outlive the folder they point at. All data is synthetic.
/// </summary>
public sealed class SessionStateRegressionTests
{
    [Fact]
    public async Task UnlockingOnFavoritesReloadsTheFavoritesPage()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Favoritos");
        Assert.NotEmpty(fixture.Shell.Favorites.Items);

        await fixture.Shell.LockAsync();
        Assert.Empty(fixture.Shell.Favorites.Items);

        await fixture.UnlockAsync();

        Assert.Equal("Acesso rápido", fixture.Shell.Section);
        Assert.Equal("Todas", fixture.Shell.Favorites.Scope);
        Assert.NotEmpty(fixture.Shell.Favorites.Items);
    }

    [Fact]
    public async Task UnlockingOnBackupsReloadsTheBackupList()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Backups");
        Assert.NotEmpty(fixture.Shell.BackupPage.Items);

        await fixture.Shell.LockAsync();
        Assert.Empty(fixture.Shell.BackupPage.Items);

        await fixture.UnlockAsync();

        Assert.Equal("Acesso rápido", fixture.Shell.Section);
        await fixture.Shell.NavigateAsync("Backups");
        Assert.True(fixture.Shell.BackupPage.HasItems, "A página não pode declarar que não existem cópias de segurança.");
        Assert.False(fixture.Shell.BackupPage.IsEmptyState);
    }

    [Fact]
    public async Task DeletingTheLastEntryOfTheFilteredFolderFallsBackToTodas()
    {
        await using var fixture = new PresentationFixture();
        fixture.Dialogs.Confirm = true;
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        var onlyInFolder = fixture.Vault.Items.Single(e => e.Category == "Trabalho");
        workspace.CategoryFilter = "Trabalho";
        await workspace.ReloadEntriesAsync();
        Assert.Equal(onlyInFolder.Id, Assert.Single(workspace.Entries).Id);

        await workspace.SelectEntryCommand.ExecuteAsync(workspace.Entries[0]);
        await workspace.DeleteEntryCommand.ExecuteAsync();

        Assert.Equal("Todas", workspace.CategoryFilter);
        Assert.DoesNotContain("Trabalho", workspace.Categories);
        Assert.NotEmpty(workspace.Entries);
        Assert.False(workspace.HasNoResults, "A lista não pode ficar vazia por causa de uma pasta que já não existe.");
    }

    [Fact]
    public async Task AFolderThatStillExistsKeepsItsFilter()
    {
        await using var fixture = new PresentationFixture();
        fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), "Segunda conta de trabalho", "equipa.demo2", "synthetic-only", "", "", "Trabalho", [], false, 1));
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        workspace.CategoryFilter = "Trabalho";
        await workspace.ReloadEntriesAsync();

        Assert.Equal("Trabalho", workspace.CategoryFilter);
        Assert.Equal(2, workspace.Entries.Count);
    }

    [Fact]
    public async Task SemPastaRemainsSelectableWhenNoEntryHasAFolder()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        workspace.CategoryFilter = "Sem pasta";
        await workspace.ReloadEntriesAsync();

        Assert.Equal("Sem pasta", workspace.CategoryFilter);
    }

    [Fact]
    public async Task EntryRowsExposeASpokenLabelInsteadOfTheRecordDump()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var item = fixture.Shell.Workspace.Entries.First(e => e.Name == "Conta de exemplo");

        Assert.Equal("Conta de exemplo, utilizador.demo, Pessoal, favorito", item.AccessibleName);
        Assert.DoesNotContain(item.Id.ToString(), item.AccessibleName, StringComparison.OrdinalIgnoreCase);
    }
}
