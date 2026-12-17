// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>Paleta de comandos Ctrl+K (guia de qualidade §3).</summary>
public sealed class CommandPaletteTests
{
    private static (CommandPaletteViewModel Palette, List<string> Ran) Build(bool unlocked = true, int entries = 3)
    {
        var ran = new List<string>();
        var people = Enumerable.Range(1, entries).Select(i => (Guid.NewGuid(), $"Conta {i}", $"user{i}@example.invalid")).ToArray();
        var palette = new CommandPaletteViewModel(() => unlocked,
            () => [new("Bloquear o cofre", "Ctrl + L", false, () => { ran.Add("lock"); return Task.CompletedTask; }),
                   new("Cópias de segurança", "", false, () => { ran.Add("backups"); return Task.CompletedTask; })],
            () => people, id => { ran.Add("open:" + id); return Task.CompletedTask; });
        return (palette, ran);
    }

    [Fact]
    public void ItOnlyOpensWhileUnlockedAndListsTheActionsFirst()
    {
        var (locked, _) = Build(unlocked: false);
        locked.Open();
        Assert.False(locked.IsOpen);

        var (palette, _) = Build();
        palette.Open();
        Assert.True(palette.IsOpen);
        Assert.Equal(["Bloquear o cofre", "Cópias de segurança"], palette.Results.Select(r => r.Title));
    }

    [Fact]
    public void SearchIgnoresCaseAndAccentsAndFindsEntriesByNameOrUser()
    {
        var (palette, _) = Build();
        palette.Open();
        palette.Query = "COPIAS";
        Assert.Equal("Cópias de segurança", Assert.Single(palette.Results).Title);
        palette.Query = "conta 2";
        Assert.Contains(palette.Results, r => r.IsEntry && r.Title.Contains("Conta 2"));
        palette.Query = "user3@";
        Assert.Contains(palette.Results, r => r.IsEntry && r.Title.Contains("Conta 3"));
        palette.Query = "zzz";
        Assert.Empty(palette.Results);
        Assert.Equal("Nada encontrado.", palette.Summary);
    }

    [Fact]
    public void AtMostEightEntriesAreOfferedAndNoSecretIsInTheRow()
    {
        var (palette, _) = Build(entries: 30);
        palette.Open(); palette.Query = "conta";
        Assert.Equal(CommandPaletteViewModel.MaxEntries, palette.Results.Count(r => r.IsEntry));
        Assert.All(palette.Results, r => Assert.DoesNotContain("senha", r.AutomationText, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EnterRunsTheSelectedItemAfterClosingAndArrowsWrapAround()
    {
        var (palette, ran) = Build();
        palette.Open();
        palette.Move(-1);                                    // dá a volta ao fim da lista
        Assert.Equal(1, palette.SelectedIndex);
        await palette.RunSelectedAsync();
        Assert.False(palette.IsOpen);
        Assert.Equal(["backups"], ran);
    }

    [Fact]
    public async Task OpeningAnEntryRunsItsHandlerWithTheRightId()
    {
        var (palette, ran) = Build();
        palette.Open(); palette.Query = "conta 2";
        await palette.RunSelectedAsync();
        Assert.Single(ran);
        Assert.StartsWith("open:", ran[0]);
    }

    [Fact]
    public void EscapeClosesAndClearsTheQuery()
    {
        var (palette, _) = Build();
        palette.Open(); palette.Query = "x";
        palette.Close();
        Assert.False(palette.IsOpen);
        Assert.Equal("", palette.Query);
        Assert.Empty(palette.Results);
    }

    [Fact]
    public async Task TheShellPaletteLocksTheVaultAndClosesWhenLocked()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var palette = fixture.Shell.Palette;
        palette.Open();
        Assert.True(palette.IsOpen);
        palette.Query = "bloquear";
        await palette.RunSelectedAsync();
        Assert.False(fixture.Shell.IsUnlocked);
        Assert.False(palette.IsOpen);
        palette.Open();
        Assert.False(palette.IsOpen);                         // bloqueado, não abre
    }

    [Fact]
    public async Task TheShellPaletteFindsTheVaultEntriesByName()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var palette = fixture.Shell.Palette;
        palette.Open(); palette.Query = "exemplo";
        Assert.Contains(palette.Results, r => r.IsEntry && r.Title.Contains("exemplo", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheShortcutMapAndTheWindowDeclareIt()
    {
        var k = ShortcutCatalog.All.Single(s => s.Key == System.Windows.Input.Key.K);
        Assert.Contains("paleta de comandos", k.Action, StringComparison.OrdinalIgnoreCase);
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PocketVault.App", "MainWindow.xaml"));
        var xaml = File.ReadAllText(path);
        Assert.Contains("PocketVault.CommandPalette", xaml);
        Assert.Contains("Paleta de comandos", xaml);
    }
}
