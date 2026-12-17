// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// A folder is not stored anywhere of its own — it exists because passwords carry its name —
/// so renaming one has to rewrite every password in it. Synthetic data only.
/// </summary>
public sealed class FolderRenameTests
{
    [Fact]
    public async Task RenamingAFolderMovesEveryPasswordInIt()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture, ("Uma", "Trabalho"), ("Outra", "Trabalho"), ("Terceira", "Pessoal"));
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        workspace.RenameSource = "Trabalho";
        workspace.RenameTarget = "Escritório";
        await workspace.RenameCategoryCommand.ExecuteAsync();

        Assert.Equal(2, fixture.Vault.Items.Count(entry => entry.Category == "Escritório"));
        Assert.DoesNotContain(fixture.Vault.Items, entry => entry.Category == "Trabalho");
        // Untouched folders stay untouched.
        Assert.Single(fixture.Vault.Items, entry => entry.Category == "Pessoal");
    }

    [Fact]
    public async Task AConflictDuringFolderRenameLeavesEveryEntryInTheOriginalFolder()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture, ("Uma", "Trabalho"), ("Outra", "Trabalho"), ("Terceira", "Trabalho"));
        await fixture.UnlockAsync();
        var before = fixture.Vault.Items.Select(entry => (entry.Id, entry.Revision, entry.Category)).ToArray();
        fixture.Vault.FailUpdateAt = 2;
        var workspace = fixture.Shell.Workspace;
        workspace.RenameSource = "Trabalho";
        workspace.RenameTarget = "Escritório";

        await workspace.RenameCategoryCommand.ExecuteAsync();

        Assert.Equal(before, fixture.Vault.Items.Select(entry => (entry.Id, entry.Revision, entry.Category)).ToArray());
    }

    [Fact]
    public async Task TheFieldsAreClearedAndTheResultIsReported()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture, ("Uma", "Trabalho"));
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        workspace.RenameSource = "Trabalho";
        workspace.RenameTarget = "Escritório";
        await workspace.RenameCategoryCommand.ExecuteAsync();

        Assert.Null(workspace.RenameSource);
        Assert.Equal("", workspace.RenameTarget);
        Assert.Contains("Escritório", fixture.Shell.Status);
    }

    [Fact]
    public async Task ChoosingAFolderPrefillsTheNewNameSoItCanBeEdited()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.Workspace.RenameSource = "Trabalho";

        Assert.Equal("Trabalho", fixture.Shell.Workspace.RenameTarget);
    }

    [Fact]
    public async Task RenamingToTheSameNameChangesNothing()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture, ("Uma", "Trabalho"));
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var revisions = fixture.Vault.Items.Select(entry => entry.Revision).ToArray();

        workspace.RenameSource = "Trabalho";
        workspace.RenameTarget = "Trabalho";
        await workspace.RenameCategoryCommand.ExecuteAsync();

        Assert.Equal(revisions, fixture.Vault.Items.Select(entry => entry.Revision));
        Assert.Contains("igual", fixture.Shell.Status);
    }

    [Fact]
    public async Task AFolderThatNoLongerExistsIsReportedRatherThanFailingSilently()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture, ("Uma", "Trabalho"));
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        workspace.RenameSource = "Pasta que ninguém usa";
        workspace.RenameTarget = "Outra";
        await workspace.RenameCategoryCommand.ExecuteAsync();

        Assert.Contains("já não existe", fixture.Shell.Status);
    }

    [Fact]
    public async Task ANameLongerThanTheVaultAllowsIsRefusedNamingTheLimit()
    {
        await using var fixture = new PresentationFixture();
        Seed(fixture, ("Uma", "Trabalho"));
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        workspace.RenameSource = "Trabalho";
        workspace.RenameTarget = new string('p', LoginEntryLimits.Category + 1);
        await workspace.RenameCategoryCommand.ExecuteAsync();

        Assert.Contains(LoginEntryLimits.Category.ToString(), fixture.Shell.Status);
        Assert.Contains(fixture.Vault.Items, entry => entry.Category == "Trabalho");
    }

    [Fact]
    public async Task TheCommandStaysDisabledUntilBothFieldsAreFilled()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;

        Assert.False(workspace.RenameCategoryCommand.CanExecute(null));
        workspace.RenameSource = "Trabalho";
        Assert.True(workspace.RenameCategoryCommand.CanExecute(null));
        workspace.RenameTarget = "   ";
        Assert.False(workspace.RenameCategoryCommand.CanExecute(null));
    }

    private static void Seed(PresentationFixture fixture, params (string Name, string Category)[] entries)
    {
        fixture.Vault.Items.Clear();
        foreach (var (name, category) in entries)
            fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), name, $"{name}@example.invalid", "synthetic-only",
                $"https://{name}.example.invalid", "", category, [], false, 1));
    }
}
