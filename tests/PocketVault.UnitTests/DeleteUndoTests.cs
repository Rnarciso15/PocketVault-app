// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.UnitTests;

/// <summary>Desfazer ao apagar (guia de qualidade §3): sem diálogo, com janela de anulação, e a eliminação só chega ao cofre no fim dela.</summary>
public sealed class DeleteUndoTests
{
    private static async Task<(PresentationFixture Fixture, PocketVault.App.Presentation.EntriesWorkspaceViewModel Workspace)> OpenAsync(TimeSpan window)
    {
        var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        workspace.DeleteUndoWindow = window;
        await workspace.SelectEntryCommand.ExecuteAsync(workspace.Entries[0]);
        return (fixture, workspace);
    }

    [Fact]
    public async Task DeletingAsksNothingHidesTheEntryAndOnlyDeletesWhenTheWindowEnds()
    {
        var (fixture, workspace) = await OpenAsync(TimeSpan.FromMilliseconds(600));
        await using var _ = fixture;
        var before = fixture.Vault.Items.Count;
        var id = workspace.SelectedItem!.Id;
        fixture.Dialogs.Confirm = false;                       // se perguntasse, a resposta «não» impediria a eliminação

        await workspace.DeleteEntryCommand.ExecuteAsync();

        Assert.True(workspace.HasPendingDelete);
        Assert.DoesNotContain(workspace.Entries, e => e.Id == id);
        Assert.Equal(before, fixture.Vault.Items.Count);       // ainda nada saiu do cofre
        Assert.Contains("apagada", workspace.PendingDeleteText);

        await Task.Delay(1500);

        Assert.False(workspace.HasPendingDelete);
        Assert.Equal(before - 1, fixture.Vault.Items.Count);
        Assert.Contains("apagada", fixture.Shell.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UndoingInsideTheWindowKeepsTheEntryAndNothingIsDeletedLater()
    {
        var (fixture, workspace) = await OpenAsync(TimeSpan.FromMilliseconds(500));
        await using var _ = fixture;
        var before = fixture.Vault.Items.Count;
        var id = workspace.SelectedItem!.Id;
        await workspace.DeleteEntryCommand.ExecuteAsync();

        await workspace.UndoDeleteCommand.ExecuteAsync(null);
        await Task.Delay(1200);

        Assert.False(workspace.HasPendingDelete);
        Assert.Contains(workspace.Entries, e => e.Id == id);
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.Contains("anulada", fixture.Shell.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LockingInsideTheWindowDiscardsTheDeletionAndLosesNothing()
    {
        var (fixture, workspace) = await OpenAsync(TimeSpan.FromMilliseconds(500));
        await using var _ = fixture;
        var before = fixture.Vault.Items.Count;
        await workspace.DeleteEntryCommand.ExecuteAsync();

        await fixture.Shell.LockAsync();
        await Task.Delay(1200);

        Assert.False(workspace.HasPendingDelete);
        Assert.Equal(before, fixture.Vault.Items.Count);
    }

    [Fact]
    public async Task WithoutAWindowTheConfirmationDialogStillApplies()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        Assert.Null(workspace.DeleteUndoWindow);
        await workspace.SelectEntryCommand.ExecuteAsync(workspace.Entries[0]);
        fixture.Dialogs.Confirm = false;
        var before = fixture.Vault.Items.Count;
        await workspace.DeleteEntryCommand.ExecuteAsync();
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.False(workspace.HasPendingDelete);
    }
}
