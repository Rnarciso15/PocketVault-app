// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Lifecycle;
using PocketVault.App.Presentation;
using PocketVault.Core.Lifecycle;

namespace PocketVault.UnitTests;

public sealed class NotesLifecycleConcurrencyTests
{
    [Fact]
    public async Task LateNoteOpenCannotRestoreDecryptedContentAfterLock()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var notes = fixture.Shell.Notes;
        await notes.NewCommand.ExecuteAsync();
        notes.Title = "Nota sintética";
        notes.Content = "Conteúdo sintético confidencial";
        await notes.SaveCommand.ExecuteAsync();

        var item = Assert.Single(notes.Items);
        var gate = fixture.NotesOperationGate.HoldNext(ApplicationOperationCatalog.NoteRead.Name);
        var opening = notes.OpenCommand.ExecuteAsync(item);
        try
        {
            await gate.Reached.WaitAsync(TimeSpan.FromSeconds(10));
            await fixture.Shell.LockAsync();
            Assert.True(fixture.Shell.IsLocked);
            Assert.Equal(string.Empty, notes.Content);

            gate.Release();
            await opening;

            Assert.Empty(notes.Items);
            Assert.Equal(string.Empty, notes.Content);
            Assert.False(notes.IsOpen);
        }
        finally { gate.Release(); }
    }

    [Fact]
    public async Task LateNoteListReadCannotRestoreDecryptedTitlesAfterLock()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var notes = fixture.Shell.Notes;
        await notes.NewCommand.ExecuteAsync();
        notes.Title = "Título sintético confidencial";
        notes.Content = "Conteúdo sintético";
        await notes.SaveCommand.ExecuteAsync();
        Assert.Single(notes.Items);

        var gate = fixture.NotesOperationGate.HoldNext(ApplicationOperationCatalog.NoteRead.Name);
        var reload = notes.ReloadAsync();
        try
        {
            await gate.Reached.WaitAsync(TimeSpan.FromSeconds(10));
            await fixture.Shell.LockAsync();
            Assert.True(fixture.Shell.IsLocked);
            Assert.Empty(notes.Items);

            gate.Release();
            await reload;

            Assert.Empty(notes.Items);
            Assert.Equal(0, notes.TotalCount);
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// ADR-0062 (adenda de 2026-11-18): o bloqueio por revogação ou ativação perdida passa por <c>ShellViewModel.LockAsync</c>,
    /// que limpa o editor de notas. Uma nota nova ainda não guardada perde-se (como no bloqueio automático) e o cofre continua intacto.
    /// </summary>
    [Fact]
    public async Task LockingForRevocationDiscardsAnUnsavedNote()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var notes = fixture.Shell.Notes;
        await notes.NewCommand.ExecuteAsync();
        notes.Title = "Nota guardada sintética";
        notes.Content = "Conteúdo guardado sintético";
        await notes.SaveCommand.ExecuteAsync();
        await notes.NewCommand.ExecuteAsync();
        notes.Title = "Nota por guardar sintética";
        notes.Content = "Conteúdo por guardar sintético";
        Assert.True(notes.HasUnsavedChanges);

        await fixture.Shell.LockAsync();

        Assert.True(fixture.Shell.IsLocked);
        Assert.False(notes.HasUnsavedChanges);
        Assert.False(notes.IsOpen);
        Assert.Equal("", notes.Content);
        Assert.Empty(notes.Items);
    }

    [Fact]
    public async Task NewNoteCannotReplaceAnEditorWhileOpenIsInFlight()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var notes = fixture.Shell.Notes;
        await notes.NewCommand.ExecuteAsync();
        notes.Title = "Nota sintética";
        notes.Content = "Conteúdo sintético";
        await notes.SaveCommand.ExecuteAsync();
        var item = Assert.Single(notes.Items);

        var gate = fixture.NotesOperationGate.HoldNext(ApplicationOperationCatalog.NoteRead.Name);
        var opening = notes.OpenCommand.ExecuteAsync(item);
        try
        {
            await gate.Reached.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(notes.IsBusy);
            Assert.False(notes.NewCommand.CanExecute(null));

            await notes.NewCommand.ExecuteAsync();
            gate.Release();
            await opening;

            Assert.True(notes.IsOpen);
            Assert.Equal("Nota sintética", notes.Title);
            Assert.Equal("Conteúdo sintético", notes.Content);
            Assert.False(notes.HasUnsavedChanges);
        }
        finally { gate.Release(); }
    }

    [Fact]
    public async Task ReloadCannotClearBusyWhileNoteWriteIsInFlight()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var notes = fixture.Shell.Notes;
        await notes.NewCommand.ExecuteAsync();
        notes.Title = "Nota sintética";
        notes.Content = "Conteúdo sintético";

        var gate = fixture.NotesOperationGate.HoldNextBefore(ApplicationOperationCatalog.NoteWrite.Name);
        var saving = notes.SaveCommand.ExecuteAsync();
        try
        {
            await gate.Reached.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(notes.IsBusy);

            await notes.ReloadAsync();

            Assert.True(notes.IsBusy);
            Assert.False(notes.SaveCommand.CanExecute(null));
            Assert.False(notes.NewCommand.CanExecute(null));
        }
        finally
        {
            gate.Release();
            await saving;
        }
    }
}
