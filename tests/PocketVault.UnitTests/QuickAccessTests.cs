// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Windows.Threading;
using Xunit.Abstractions;

namespace PocketVault.UnitTests;

public sealed class QuickAccessTests(ITestOutputHelper output)
{
    [Fact]
    public async Task OpensAllCardsFavoritesFirstAndUsesModalRequestWithoutChangingPage()
    {
        await using var f = new PresentationFixture(); await f.UnlockAsync();
        Assert.Equal("Acesso rápido", f.Shell.Section); Assert.Equal("Todas", f.Shell.Favorites.Scope);
        Assert.Equal(2, f.Shell.Favorites.Items.Count); Assert.True(f.Shell.Favorites.Items[0].IsFavorite);
        int requested = 0; f.Shell.Workspace.EditorRequested += (_, _) => requested++;
        await f.Shell.Favorites.EditCommand.ExecuteAsync(f.Shell.Favorites.Items[0]);
        Assert.Equal(1, requested); Assert.Equal("Acesso rápido", f.Shell.Section); Assert.Empty(f.Shell.Workspace.Draft.Password);
        f.Shell.Workspace.Draft.Name = "Synthetic renamed";
        await f.Shell.Workspace.SaveEntryCommand.ExecuteAsync();
        Assert.Contains(f.Shell.Favorites.Items, item => item.Name == "Synthetic renamed");
        await f.Shell.LockAsync(); Assert.Empty(f.Shell.Workspace.Draft.Name); Assert.Empty(f.Shell.Favorites.Items);
    }
    [Fact]
    public async Task ListsIgnoreTheOrderTheVaultReturnsEntriesIn()
    {
        // Nenhuma lista pode depender da ordem de armazenamento: o mesmo cofre, devolvido pela
        // ordem inversa, tem de dar exatamente as mesmas listas, pastas e categorias.
        var entries = Enumerable.Range(0, 12).Select(index => new PocketVault.Core.Vaults.LoginEntry(Guid.NewGuid(),
            $"Sintética {index * 7 % 12:D2}", $"user{index}.synthetic", "synthetic-only", index % 2 == 0 ? "https://example.invalid" : "", "",
            index % 3 == 0 ? null : $"Pasta {index % 3}", [], index % 4 == 0, 1)).ToList();
        await using var forward = new PresentationFixture();
        await using var reversed = new PresentationFixture();
        forward.Vault.Items.Clear(); forward.Vault.Items.AddRange(entries);
        reversed.Vault.Items.Clear(); reversed.Vault.Items.AddRange(Enumerable.Reverse(entries));
        await forward.UnlockAsync(); await reversed.UnlockAsync();

        Assert.Equal(12, forward.Shell.Favorites.Items.Count);
        Assert.Equal(forward.Shell.Favorites.Items.Select(item => item.Id), reversed.Shell.Favorites.Items.Select(item => item.Id));
        Assert.Equal(forward.Shell.Workspace.Entries.Select(item => item.Id), reversed.Shell.Workspace.Entries.Select(item => item.Id));
        Assert.Equal(forward.Shell.Workspace.FolderRows.Select(row => row.Name), reversed.Shell.Workspace.FolderRows.Select(row => row.Name));
        Assert.Equal(forward.Shell.Favorites.Categories, reversed.Shell.Favorites.Categories);
    }
    [Fact]
    public async Task FavoritePersistsAndFailedChangeKeepsConfirmedState()
    {
        await using var f = new PresentationFixture(); await f.UnlockAsync();
        var item = f.Shell.Favorites.Items.First(i => !i.IsFavorite);
        await f.Shell.Favorites.ToggleFavoriteCommand.ExecuteAsync(item);
        await f.Shell.LockAsync(); await f.UnlockAsync();
        Assert.True(f.Shell.Favorites.Items.Single(i => i.Id == item.Id).IsFavorite);
        f.Vault.FailSave = true;
        await f.Shell.Favorites.ToggleFavoriteCommand.ExecuteAsync(f.Shell.Favorites.Items.Single(i => i.Id == item.Id));
        Assert.True(f.Shell.Favorites.Items.Single(i => i.Id == item.Id).IsFavorite);
    }
    [Fact]
    public async Task SlowRefreshRetainsCardsAndClearsSpinnerAfterCompletion()
    {
        await using var f = new PresentationFixture(); await f.UnlockAsync(); f.Entries.ClearSessionProjection(null);
        f.Vault.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = f.Shell.Favorites.ReloadSafeAsync();
        await Task.Delay(250); Assert.True(f.Shell.Favorites.ShowRefresh); Assert.False(f.Shell.Favorites.ShowInitialLoading);
        f.Vault.PendingRead.SetResult(f.Vault.Items.ToArray()); await refresh;
        Assert.False(f.Shell.Favorites.IsLoadingVisible); Assert.Equal(2, f.Shell.Favorites.Items.Count);
        await Task.Delay(200); Assert.False(f.Shell.Favorites.IsLoadingVisible);
    }
    [Fact]
    public async Task LateErrorCannotReappearAfterLock()
    {
        await using var f = new PresentationFixture(); await f.UnlockAsync(); f.Entries.ClearSessionProjection(null);
        f.Vault.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = f.Shell.Favorites.ReloadSafeAsync(); await Task.Delay(30);
        var locking = f.Shell.LockAsync();
        f.Vault.PendingRead.SetException(new System.IO.IOException("synthetic failure"));
        await Task.WhenAll(refresh, locking); Assert.False(f.Shell.Favorites.HasLoadError); Assert.False(f.Shell.Favorites.IsLoadingVisible); Assert.Empty(f.Shell.Favorites.Items);
    }
    [Fact]
    public void SlowSynchronousStorageDoesNotBlockDispatcherOrDuplicateSave()
    {
        Exception? failure = null; double callMs = 0, totalMs = 0; int ticks = 0;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await using var f = new PresentationFixture(); await f.UnlockAsync(); await f.Shell.Workspace.NewEntryAsync();
                    f.Shell.Workspace.Draft.Name = "Synthetic slow save"; f.Shell.Workspace.Draft.Password = "synthetic-only";
                    f.Vault.BeforeWrite = () => Thread.Sleep(350);
                    var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Normal, (_, _) => ticks++, dispatcher); timer.Start();
                    var watch = Stopwatch.StartNew();
                    var saving = f.Shell.Workspace.SaveEntryCommand.ExecuteAsync(); callMs = watch.Elapsed.TotalMilliseconds;
                    await f.Shell.Workspace.SaveEntryCommand.ExecuteAsync(); await saving; totalMs = watch.Elapsed.TotalMilliseconds; timer.Stop();
                    Assert.Equal(3, f.Vault.Items.Count); Assert.True(ticks >= 3); Assert.True(callMs < 200); Assert.True(totalMs >= 300);
                }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(10))); Assert.Null(failure);
        output.WriteLine($"Synthetic 350ms storage: command returned in {callMs:F1}ms; completed in {totalMs:F1}ms; dispatcher ticks: {ticks}.");
    }
}
