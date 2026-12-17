// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// Regressions for the feedback the editor gives before and during an action: which field
/// broke a limit, when a button may claim to be working, and what a rejected unlock wipes.
/// Synthetic data only.
/// </summary>
public sealed class EditorFeedbackRegressionTests
{
    private static LoginEntry Entry(string? name = null, string? tag = null, string? notes = null, string? category = null) =>
        new(Guid.NewGuid(), name ?? "Conta sintética", "utilizador.demo", "synthetic-only", "", notes ?? "",
            category, tag is null ? [] : [tag], false, 1);

    [Fact]
    public void LimitsAreSharedWithStorageAndNameTheOffendingField()
    {
        Assert.Null(LoginEntryLimits.FindViolation(Entry()));

        var tooLongName = LoginEntryLimits.FindViolation(Entry(name: new string('a', LoginEntryLimits.Name + 1)));
        Assert.Equal(LoginEntryField.Name, tooLongName!.Field);
        Assert.Equal(LoginEntryLimits.Name, tooLongName.Limit);

        var tooLongTag = LoginEntryLimits.FindViolation(Entry(tag: new string('b', LoginEntryLimits.TagLength + 1)));
        Assert.Equal(LoginEntryField.TagLength, tooLongTag!.Field);
        Assert.Equal(LoginEntryLimits.TagLength + 1, tooLongTag.Actual);

        Assert.Equal(LoginEntryField.Notes, LoginEntryLimits.FindViolation(Entry(notes: new string('c', LoginEntryLimits.Notes + 1)))!.Field);
        Assert.Equal(LoginEntryField.Category, LoginEntryLimits.FindViolation(Entry(category: new string('d', LoginEntryLimits.Category + 1)))!.Field);
    }

    [Fact]
    public void ABoundaryLengthIsStillAccepted()
    {
        Assert.Null(LoginEntryLimits.FindViolation(Entry(name: new string('a', LoginEntryLimits.Name))));
        Assert.Null(LoginEntryLimits.FindViolation(Entry(tag: new string('b', LoginEntryLimits.TagLength))));
    }

    [Fact]
    public async Task SavingAnOverlongTagNamesTheTagInsteadOfFailingGenerically()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var before = fixture.Vault.Items.Count;

        await workspace.NewEntryCommand.ExecuteAsync();
        workspace.Draft.Name = "Conta sintética";
        workspace.Draft.Password = "synthetic-only";
        workspace.Draft.Tags = new string('t', LoginEntryLimits.TagLength + 1);
        await workspace.SaveEntryCommand.ExecuteAsync();

        Assert.Contains("etiquetas", fixture.Shell.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(LoginEntryLimits.TagLength.ToString(), fixture.Shell.Status);
        Assert.DoesNotContain("Não foi possível guardar", fixture.Shell.Status);
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.Equal("Conta sintética", workspace.Draft.Name);
    }

    [Fact]
    public async Task DeleteDoesNotShowTheBusyStateWhileItIsStillAsking()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryCommand.ExecuteAsync(workspace.Entries[0]);

        var gate = new TaskCompletionSource();
        fixture.Dialogs.Gate = gate.Task;
        fixture.Dialogs.Confirm = false;

        var pending = workspace.DeleteEntryCommand.ExecuteAsync();
        await Task.Delay(400);

        Assert.True(workspace.DeleteEntryCommand.IsExecuting);
        Assert.False(workspace.DeleteEntryCommand.IsBusyVisible, "O botão não pode dizer «A apagar...» enquanto só está a perguntar.");
        Assert.False(workspace.IsBusy, "O editor não pode ficar bloqueado enquanto a confirmação está aberta.");

        gate.SetResult();
        await pending;
    }

    [Fact]
    public async Task DecliningTheConfirmationKeepsTheEntry()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var before = fixture.Vault.Items.Count;
        await workspace.SelectEntryCommand.ExecuteAsync(workspace.Entries[0]);

        fixture.Dialogs.Confirm = false;
        await workspace.DeleteEntryCommand.ExecuteAsync();
        Assert.Equal(before, fixture.Vault.Items.Count);

        fixture.Dialogs.Confirm = true;
        await workspace.DeleteEntryCommand.ExecuteAsync();
        Assert.Equal(before - 1, fixture.Vault.Items.Count);
        Assert.Contains("apagada", fixture.Shell.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheConfirmationNamesTheEntryBeingDeleted()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryCommand.ExecuteAsync(workspace.Entries.First(e => e.Name == "Conta de exemplo"));

        fixture.Dialogs.Confirm = false;
        await workspace.DeleteEntryCommand.ExecuteAsync();

        // O nome vai no título do diálogo; a mensagem diz o que eliminar significa.
        Assert.Contains("Conta de exemplo", fixture.Dialogs.LastConfirmTitle);
        Assert.Contains("backup", fixture.Dialogs.LastConfirmMessage);
    }

    [Fact]
    public async Task AConfirmationMismatchIsReportedWithoutReachingTheVault()
    {
        await using var fixture = new PresentationFixture();

        var outcome = await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-outro");

        Assert.Equal(UnlockOutcome.ConfirmationMismatch, outcome);
        Assert.False(fixture.Shell.IsUnlocked);
        Assert.Contains("confirmação", fixture.Shell.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnEmptyPasswordIsReportedAsMissing()
    {
        await using var fixture = new PresentationFixture();
        Assert.Equal(UnlockOutcome.MissingPassword, await fixture.Shell.UnlockOrCreateAsync("", ""));
    }

    [Fact]
    public async Task ASuccessfulUnlockReportsItself()
    {
        await using var fixture = new PresentationFixture();
        Assert.Equal(UnlockOutcome.Unlocked, await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only"));
    }

    [Fact]
    public void TheGeneratorRefusesToRunWithALengthOutsideItsBounds()
    {
        var generator = new GeneratorViewModel(new FeaturePresentationTests.TestClipboard(), () => true, _ => Task.FromResult(true), _ => { });

        generator.Length = 20;
        Assert.True(generator.IsLengthValid);
        Assert.True(generator.GenerateCommand.CanExecute(null));
        generator.Generate();
        var generated = generator.Password;
        Assert.Equal(20, generated.Length);

        generator.Length = 9999;
        Assert.False(generator.IsLengthValid);
        Assert.False(generator.GenerateCommand.CanExecute(null));
        Assert.Contains("256", generator.LengthWarning);

        generator.Length = 2;
        Assert.False(generator.GenerateCommand.CanExecute(null));

        generator.Length = 64;
        Assert.True(generator.GenerateCommand.CanExecute(null));
        generator.Generate();
        Assert.Equal(64, generator.Password.Length);
    }
}
