// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.UnitTests;

/// <summary>
/// A lista de Entradas do redesign: o título e a contagem seguem o âmbito, a pasta aberta a partir
/// de Pastas tem saída, e a pesquisa encontra pelo site, como o campo promete.
/// </summary>
public sealed class EntriesListPresentationTests
{
    [Fact]
    public async Task TitleAndCountFollowTheScope()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        Assert.Equal("Palavras-passe", fixture.Shell.Favorites.Title);
        Assert.Equal(2, fixture.Shell.Favorites.TotalCount);

        await fixture.Shell.NavigateAsync("Favoritos");
        Assert.Equal("Favoritos", fixture.Shell.Favorites.Title);
        Assert.Equal(1, fixture.Shell.Favorites.TotalCount);
    }

    [Fact]
    public async Task TheCountIsTheScopeNotTheSearchResult()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.Favorites.Search = "inexistente";
        fixture.Shell.Favorites.ApplyFilter();

        Assert.Empty(fixture.Shell.Favorites.Items);
        Assert.Equal(2, fixture.Shell.Favorites.TotalCount);
        Assert.Equal("Nada encontrado para “inexistente”", fixture.Shell.Favorites.NoResultsTitle);
    }

    [Fact]
    public async Task SearchFindsAnEntryByItsWebsite()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.Favorites.Search = "example.invalid";
        fixture.Shell.Favorites.ApplyFilter();

        var found = Assert.Single(fixture.Shell.Favorites.Items);
        Assert.Equal("Conta de exemplo", found.Name);
    }

    [Fact]
    public async Task AFolderOpenedFromPastasCanBeLeft()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.Workspace.ReloadEntriesAsync();
        var folder = fixture.Shell.Workspace.CategorySummaries.First(summary => summary.Name == "Trabalho");

        await fixture.Shell.Workspace.OpenCategoryCommand.ExecuteAsync(folder);

        Assert.True(fixture.Shell.Favorites.HasCategoryFilter);
        Assert.Single(fixture.Shell.Favorites.Items);

        fixture.Shell.Favorites.ClearCategoryCommand.Execute(null);

        Assert.False(fixture.Shell.Favorites.HasCategoryFilter);
        Assert.Equal(2, fixture.Shell.Favorites.Items.Count);
    }

    [Fact]
    public async Task RowsCarryAnInitialAndASpokenNameButNoSecret()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        var row = fixture.Shell.Favorites.Items.First(item => item.IsFavorite);

        Assert.Equal("C", row.Initial);
        Assert.Equal("Conta de exemplo, utilizador.demo, favorito", row.AccessibleName);
        Assert.DoesNotContain(row.GetType().GetProperties(), property => property.Name.Contains("Palavra-passe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EveryPageDrawsItsOwnTitleSoTheGenericHeaderNeverShows()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        Assert.False(fixture.Shell.ShowShellHeader);

        // Com Definições migrada, todas as páginas desenham o próprio título.
        foreach (var page in new[] { "Gerador", "Categorias", "Backups", "Importar", "Segurança", "Atalhos", "Sobre", "Notas", "Documentos", "Favoritos" })
        {
            await fixture.Shell.NavigateAsync(page);
            Assert.Equal(page, fixture.Shell.Section);
            Assert.False(fixture.Shell.ShowShellHeader);
        }
    }
}
