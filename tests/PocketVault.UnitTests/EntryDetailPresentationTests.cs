// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// O detalhe à direita da lista. O que se fixa aqui é sobretudo o que acontece à password: só
/// existe no modelo enquanto está revelada, e sai por cada caminho por onde a pessoa sai.
/// </summary>
public sealed class EntryDetailPresentationTests
{
    [Fact]
    public async Task SelectingAnEntryShowsItsFieldsButNeverItsPassword()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var item = fixture.Shell.Favorites.Items.First(i => i.IsFavorite);

        await fixture.Shell.Favorites.SelectAsync(item);

        var detail = fixture.Shell.Favorites.Detail;
        Assert.NotNull(detail);
        Assert.True(fixture.Shell.Favorites.HasSelection);
        Assert.Equal(item.Id, fixture.Shell.Favorites.SelectedId);
        Assert.Equal("Conta de exemplo", detail.Name);
        Assert.Equal("utilizador.demo", detail.Username);
        Assert.Equal("https://example.invalid", detail.Website);
        Assert.True(detail.HasValidWebsite);
        Assert.Equal("Pessoal", detail.Folder);
        Assert.True(detail.IsFavorite);
        Assert.DoesNotContain(typeof(EntryDetail).GetProperties(), property => property.Name.Contains("Palavra-passe", StringComparison.OrdinalIgnoreCase));
        Assert.False(fixture.Shell.Favorites.IsPasswordRevealed);
        Assert.Empty(fixture.Shell.Favorites.RevealedPassword);
    }

    [Fact]
    public async Task RevealingShowsThePasswordWithAFifteenSecondCountdownAndHidesAgain()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.Favorites.SelectAsync(fixture.Shell.Favorites.Items[0]);

        await fixture.Shell.Favorites.ToggleRevealCommand.ExecuteAsync();
        Assert.True(fixture.Shell.Favorites.IsPasswordRevealed);
        Assert.Equal("synthetic-only", fixture.Shell.Favorites.RevealedPassword);
        Assert.Equal(15, fixture.Shell.Favorites.RevealSecondsLeft);
        Assert.Equal("Esconde em 15 s", fixture.Shell.Favorites.RevealCountdown);

        await fixture.Shell.Favorites.ToggleRevealCommand.ExecuteAsync();
        Assert.False(fixture.Shell.Favorites.IsPasswordRevealed);
        Assert.Empty(fixture.Shell.Favorites.RevealedPassword);
    }

    [Fact]
    public async Task ARevealedPasswordLeavesWithEveryWayOut()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var favorites = fixture.Shell.Favorites;
        var first = favorites.Items[0];
        var second = favorites.Items[1];

        async Task RevealAsync(FavoriteCardItem item)
        {
            await favorites.SelectAsync(item);
            await favorites.ToggleRevealCommand.ExecuteAsync();
            Assert.True(favorites.IsPasswordRevealed);
        }

        await RevealAsync(first);
        await favorites.SelectAsync(second);
        Assert.Empty(favorites.RevealedPassword);

        await RevealAsync(first);
        favorites.CloseDetail();
        Assert.Empty(favorites.RevealedPassword);
        Assert.False(favorites.HasSelection);

        await RevealAsync(first);
        await fixture.Shell.NavigateAsync("Gerador");
        Assert.Empty(favorites.RevealedPassword);

        await fixture.Shell.NavigateAsync("Entradas");
        await RevealAsync(favorites.Items[0]);
        await fixture.Shell.LockAsync();
        Assert.Empty(favorites.RevealedPassword);
        Assert.False(favorites.HasSelection);
        Assert.Null(favorites.Detail);
    }

    [Fact]
    public async Task CopyingFromTheDetailSaysWhenTheClipboardIsCleared()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.Favorites.SelectAsync(fixture.Shell.Favorites.Items[0]);

        await fixture.Shell.Favorites.CopyDetailPasswordCommand.ExecuteAsync();

        Assert.Equal(1, fixture.Clipboard.Copies);
        Assert.Equal("synthetic-only".Length, fixture.Clipboard.LastLength);
        Assert.Equal(TimeSpan.FromSeconds(30), fixture.Clipboard.LastLifetime);
        Assert.True(fixture.Shell.Favorites.IsPasswordCopied);
        var toast = fixture.Shell.Toasts.Current;
        Assert.NotNull(toast);
        Assert.Equal("Palavra-passe copiada", toast.Title);
        Assert.Equal("limpa em 30 s", toast.Detail);
        Assert.True(toast.ShowsProgress);
        Assert.False(fixture.Shell.Favorites.IsPasswordRevealed);
    }

    [Fact]
    public async Task TheDetailFollowsASaveAndClosesWhenTheEntryIsGone()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var favorites = fixture.Shell.Favorites;
        var plain = favorites.Items.First(i => !i.IsFavorite);
        await favorites.SelectAsync(plain);

        await favorites.ToggleDetailFavoriteCommand.ExecuteAsync();

        Assert.True(favorites.SelectedItem?.IsFavorite);
        Assert.True(favorites.Detail?.IsFavorite);
        Assert.Equal(plain.Id, favorites.SelectedId);

        await favorites.EditDetailCommand.ExecuteAsync();
        Assert.True(fixture.Shell.Workspace.ShowEditor);
        fixture.Dialogs.Confirm = true;
        await fixture.Shell.Workspace.DeleteEntryCommand.ExecuteAsync();

        Assert.False(favorites.HasSelection);
        Assert.Null(favorites.Detail);
    }

    [Fact]
    public async Task PassingToFavoritesClosesAnEntryThatIsNotOne()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var favorites = fixture.Shell.Favorites;

        await favorites.SelectAsync(favorites.Items.First(i => !i.IsFavorite));
        await fixture.Shell.NavigateAsync("Favoritos");
        Assert.False(favorites.HasSelection);

        await favorites.SelectAsync(favorites.Items.Single());
        await fixture.Shell.NavigateAsync("Entradas");
        Assert.True(favorites.HasSelection);
    }

    [Fact]
    public async Task ReturningToEntriesWithNothingChangedKeepsTheListAndTheOpenEntry()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var favorites = fixture.Shell.Favorites;
        await favorites.SelectAsync(favorites.Items[0]);
        var rebuilds = 0;
        favorites.Items.CollectionChanged += (_, _) => rebuilds++;

        await fixture.Shell.NavigateAsync("Gerador");
        await fixture.Shell.NavigateAsync("Entradas");

        Assert.Equal(0, rebuilds);
        Assert.True(favorites.HasSelection);
        Assert.NotNull(favorites.Detail);
    }
}
