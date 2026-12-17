// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.UnitTests;

public sealed class FavoritesPresentationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task TypingDoesNotFilterOnEveryKeystroke()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Favoritos");
        Assert.NotEmpty(fixture.Shell.Favorites.Items);

        fixture.Shell.Favorites.Search = "inexistente";

        // Ainda não filtrou: o texto é adiado. Sem isto, cada tecla reconstruía a lista
        // inteira de cartões na thread da interface.
        Assert.NotEmpty(fixture.Shell.Favorites.Items);
        fixture.Shell.Favorites.ApplyFilter();
        Assert.Empty(fixture.Shell.Favorites.Items);
    }

    [Fact]
    public async Task ReturningToTheListWithoutChangesDoesNotRebuildIt()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var rebuilds = 0;
        fixture.Shell.Favorites.Items.CollectionChanged += (_, _) => rebuilds++;

        // Sair e voltar sem nada ter mudado: os cartões que lá estavam continuam a ser os certos.
        await fixture.Shell.NavigateAsync("Gerador");
        await fixture.Shell.NavigateAsync("Acesso rápido");
        Assert.Equal(0, rebuilds);
        Assert.Equal(2, fixture.Shell.Favorites.Items.Count);

        // Uma gravação muda a projeção de sessão, e a lista tem de o mostrar.
        var item = fixture.Shell.Favorites.Items.First(i => !i.IsFavorite);
        await fixture.Shell.Favorites.ToggleFavoriteCommand.ExecuteAsync(item);
        Assert.True(rebuilds > 0);
        Assert.True(fixture.Shell.Favorites.Items.Single(i => i.Id == item.Id).IsFavorite);

        // Uma leitura fresca também reconstrói.
        rebuilds = 0;
        fixture.Entries.ClearSessionProjection(null);
        await fixture.Shell.Favorites.ReloadSafeAsync();
        Assert.True(rebuilds > 0);

        // E bloquear esquece de onde veio a lista: o desbloqueio seguinte volta a construí-la.
        await fixture.Shell.LockAsync();
        rebuilds = 0;
        await fixture.UnlockAsync();
        Assert.True(rebuilds > 0);
        Assert.Equal(2, fixture.Shell.Favorites.Items.Count);
    }

    [Fact]
    public async Task AChosenFilterAppliesImmediatelyUnlikeTypedText()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Favoritos");

        // Uma escolha discreta muda uma vez por clique. Adiá-la faria a interface parecer
        // avariada em vez de rápida.
        fixture.Shell.Favorites.Category = "Trabalho";

        Assert.Empty(fixture.Shell.Favorites.Items);
    }

    [Fact]
    public async Task FilteringPublishesTheListWithASingleNotification()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        for (var index = 0; index < 40; index++)
            fixture.Vault.Items.Add(new(Guid.NewGuid(), $"Conta {index:D2}", $"user{index}.synthetic", "synthetic-only",
                "", "", "Pessoal", [], false, 1));
        // A projeção da sessão ficou em cache ao desbloquear e escrever direto no cofre falso
        // não a invalida, ao contrário de uma gravação a sério. Bloquear deita-a fora.
        await fixture.Shell.LockAsync();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Acesso rápido");
        Assert.Equal(42, fixture.Shell.Favorites.Items.Count);
        var notifications = 0;
        fixture.Shell.Favorites.Items.CollectionChanged += (_, _) => notifications++;

        fixture.Shell.Favorites.ApplyFilter();

        // Uma notificação, não uma por cartão: o painel não virtualiza, por isso cada
        // inserção custava criar o cartão e remedir o painel inteiro.
        Assert.Equal(1, notifications);
        Assert.Equal(42, fixture.Shell.Favorites.Items.Count);
    }

    [Fact]
    public async Task ProjectionContainsOnlyFavoritesAndFiltersLocally()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Favoritos");
        Assert.Single(fixture.Shell.Favorites.Items);
        Assert.All(fixture.Shell.Favorites.Items, item => Assert.Equal("Conta de exemplo", item.Name));
        // O texto é adiado; quem quer o resultado já pede-o, como o recarregamento faz.
        fixture.Shell.Favorites.Search = "inexistente";
        fixture.Shell.Favorites.ApplyFilter();
        Assert.Empty(fixture.Shell.Favorites.Items);
        Assert.True(fixture.Shell.Favorites.HasNoResults);
        fixture.Shell.Favorites.Search = "demo";
        fixture.Shell.Favorites.ApplyFilter();
        Assert.Single(fixture.Shell.Favorites.Items);
        fixture.Shell.Favorites.Category = "Trabalho";
        Assert.Empty(fixture.Shell.Favorites.Items);
    }

    [Fact]
    public async Task QuickCopyUsesGuardedClipboardWithoutRetainingPasswordInCard()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        var card = Assert.Single(fixture.Shell.Favorites.Items);
        Assert.DoesNotContain(card.GetType().GetProperties(), property => property.Name.Contains("Palavra-passe", StringComparison.OrdinalIgnoreCase));
        await fixture.Shell.Favorites.CopyUsernameCommand.ExecuteAsync(card);
        Assert.Equal(1, fixture.Clipboard.Copies);
        Assert.Equal(card.Username.Length, fixture.Clipboard.LastLength);
        Assert.Equal(TimeSpan.FromSeconds(30), fixture.Clipboard.LastLifetime);
        await fixture.Shell.Favorites.CopyPasswordCommand.ExecuteAsync(card);
        Assert.Equal(2, fixture.Clipboard.Copies);
        Assert.Equal(TimeSpan.FromSeconds(30), fixture.Clipboard.LastLifetime);
    }

    [Fact]
    public async Task RemovingFavoriteUpdatesTheDashboard()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        var card = Assert.Single(fixture.Shell.Favorites.Items);
        await fixture.Shell.Favorites.ToggleFavoriteCommand.ExecuteAsync(card);
        Assert.Empty(fixture.Shell.Favorites.Items);
        Assert.True(fixture.Shell.Favorites.IsEmpty);
        Assert.False(fixture.Vault.Items.Single(entry => entry.Id == card.Id).IsFavorite);
    }

    [Fact]
    public async Task EditUsesExistingWorkspaceAndLeavesPasswordOutOfDraft()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        var card = Assert.Single(fixture.Shell.Favorites.Items);
        await fixture.Shell.Favorites.EditCommand.ExecuteAsync(card);
        Assert.Equal("Favoritos", fixture.Shell.Section);
        Assert.Equal(card.Name, fixture.Shell.Workspace.Draft.Name);
        Assert.Empty(fixture.Shell.Workspace.Draft.Password);
    }

    [Fact]
    public async Task WebsiteActionRejectsMissingOrInvalidUrlAndOpensValidHttpUrl()
    {
        await using var fixture = new PresentationFixture();
        fixture.Vault.Items[0] = fixture.Vault.Items[0] with { Url = "not-a-url" };
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        var invalid = Assert.Single(fixture.Shell.Favorites.Items);
        Assert.False(invalid.HasWebsite);
        await fixture.Shell.Favorites.OpenWebsiteCommand.ExecuteAsync(invalid);
        Assert.Equal(0, fixture.Launcher.Opens);
        fixture.Vault.Items[0] = fixture.Vault.Items[0] with { Url = "https://example.invalid/account" };
        // This test intentionally mutates the fake vault outside SessionVaultService.
        // Production writes invalidate automatically; an out-of-band change must do so explicitly.
        fixture.Entries.ClearSessionProjection(null);
        await fixture.Shell.Favorites.ReloadAsync();
        var valid = Assert.Single(fixture.Shell.Favorites.Items);
        await fixture.Shell.Favorites.OpenWebsiteCommand.ExecuteAsync(valid);
        Assert.Equal(1, fixture.Launcher.Opens);
        Assert.Equal("https", fixture.Launcher.LastUri!.Scheme);
    }

    [Fact]
    public async Task LockDuringPasswordReadPreventsLateClipboardWriteAndRepopulation()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        var card = Assert.Single(fixture.Shell.Favorites.Items);
        fixture.Vault.PendingEntryRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var copy = fixture.Shell.Favorites.CopyPasswordCommand.ExecuteAsync(card);
        var locking = fixture.Shell.LockAsync();
        fixture.Vault.PendingEntryRead.SetResult(fixture.Vault.Items.Single(entry => entry.Id == card.Id));
        await Task.WhenAll(copy, locking).WaitAsync(Timeout);
        Assert.Equal(0, fixture.Clipboard.Copies);
        Assert.Empty(fixture.Shell.Favorites.Items);
        Assert.True(fixture.Shell.Favorites.IsEmpty);
    }

    [Fact]
    public async Task LateFavoriteListCannotRepopulateAfterLock()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        fixture.Vault.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var reload = fixture.Shell.Favorites.ReloadSafeAsync();
        var locking = fixture.Shell.LockAsync();
        fixture.Vault.PendingRead.SetResult(fixture.Vault.Items.ToArray());
        await Task.WhenAll(reload, locking).WaitAsync(Timeout);
        Assert.Empty(fixture.Shell.Favorites.Items);
        Assert.True(fixture.Shell.IsLocked);
    }

    [Fact]
    public async Task NoFavoritesShowsDedicatedEmptyState()
    {
        await using var fixture = new PresentationFixture();
        for (var index = 0; index < fixture.Vault.Items.Count; index++) fixture.Vault.Items[index] = fixture.Vault.Items[index] with { IsFavorite = false };
        await fixture.UnlockAsync(); await fixture.Shell.NavigateAsync("Favoritos");
        Assert.True(fixture.Shell.Favorites.IsEmpty);
        Assert.False(fixture.Shell.Favorites.HasNoResults);
        Assert.Empty(fixture.Shell.Favorites.Items);
    }
}
