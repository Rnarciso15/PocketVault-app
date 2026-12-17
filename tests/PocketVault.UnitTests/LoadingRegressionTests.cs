// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso

namespace PocketVault.UnitTests;

public sealed class LoadingRegressionTests
{
    [Theory]
    [InlineData("entries")]
    [InlineData("favorites")]
    [InlineData("backups")]
    public async Task FastLoadDoesNotShowSpinnerAfterCompletion(string page)
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await Reload(fixture, page);
        Assert.False(Visible(fixture, page));
        await Task.Delay(350);
        Assert.False(Visible(fixture, page));
    }

    [Theory]
    [InlineData("entries", "success")]
    [InlineData("favorites", "success")]
    [InlineData("backups", "success")]
    [InlineData("entries", "error")]
    [InlineData("favorites", "error")]
    [InlineData("backups", "error")]
    [InlineData("entries", "cancel")]
    [InlineData("favorites", "cancel")]
    [InlineData("backups", "cancel")]
    public async Task PendingLoadClearsSpinnerForEveryOutcome(string page, string outcome)
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Entries.ClearSessionProjection(null);
        fixture.Vault.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Backups.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = Reload(fixture, page);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!Visible(fixture, page) && DateTime.UtcNow < deadline) await Task.Delay(20);
            Assert.True(Visible(fixture, page));
        }
        finally
        {
            if (outcome == "cancel")
            {
                fixture.Vault.PendingRead.TrySetCanceled(); fixture.Backups.Pending.TrySetCanceled();
            }
            else if (outcome == "error")
            {
                if (page == "backups") fixture.Backups.Pending.TrySetException(new IOException());
                else fixture.Vault.PendingRead.TrySetException(new IOException());
            }
            else
            {
                fixture.Vault.PendingRead.TrySetResult(fixture.Vault.Items.ToArray());
                fixture.Backups.Pending.TrySetResult([]);
            }
        }
        try { await load.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
        Assert.False(Visible(fixture, page));
        await Task.Delay(350);
        Assert.False(Visible(fixture, page));
    }

    private static Task Reload(PresentationFixture fixture, string page) => page switch
    {
        "entries" => fixture.Shell.Workspace.ReloadEntriesAsync(),
        "favorites" => fixture.Shell.Favorites.ReloadAsync(),
        _ => fixture.Shell.BackupPage.RefreshAsync()
    };
    private static bool Visible(PresentationFixture fixture, string page) => page switch
    {
        "entries" => fixture.Shell.Workspace.IsLoadingVisible,
        "favorites" => fixture.Shell.Favorites.IsLoadingVisible,
        _ => fixture.Shell.BackupPage.IsLoadingVisible
    };
}
