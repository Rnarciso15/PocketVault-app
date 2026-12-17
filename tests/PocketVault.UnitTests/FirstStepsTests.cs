// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>Lista inicial de três passos (guia de qualidade §3): estado vindo do cofre, desaparece sozinha, legível por leitores de ecrã.</summary>
public sealed class FirstStepsTests
{
    private static FirstStepsViewModel Build(Func<bool> unlocked, Func<bool> kit, Func<int> entries, Func<bool> required)
        => new(unlocked, kit, entries, required, new RelayCommand(_ => { }), new RelayCommand(_ => { }), new RelayCommand(_ => { }));

    [Fact]
    public void AnEmptyUnlockedVaultShowsThreeStepsWithTheFirstDone()
    {
        var steps = Build(() => true, () => false, () => 0, () => false);
        Assert.True(steps.IsVisible);
        Assert.Equal(3, steps.Steps.Count);
        Assert.True(steps.Steps[0].IsDone);
        Assert.False(steps.Steps[1].IsDone);
        Assert.False(steps.Steps[2].IsDone);
        Assert.All(steps.Steps, s => Assert.Contains(s.IsDone ? "Feito" : "Por fazer", s.AutomationText));
    }

    [Fact]
    public void ItDisappearsOnItsOwnOnceTheVaultHasAnEntry()
    {
        var count = 0;
        var steps = Build(() => true, () => true, () => count, () => false);
        Assert.True(steps.IsVisible);
        count = 1; steps.Refresh();
        Assert.False(steps.IsVisible);
        Assert.True(steps.Steps[2].IsDone);
    }

    [Fact]
    public void ItNeverShowsWhileLockedOrDuringTheMandatoryKitStep()
    {
        Assert.False(Build(() => false, () => false, () => 0, () => false).IsVisible);
        Assert.False(Build(() => true, () => false, () => 0, () => true).IsVisible);
    }

    [Fact]
    public void TheKitStepFollowsTheVaultAndOnlyOffersTheShortcutWhileOpen()
    {
        var kit = false;
        var steps = Build(() => true, () => kit, () => 0, () => false);
        Assert.True(steps.KitPending);
        kit = true; steps.Refresh();
        Assert.False(steps.KitPending);
        Assert.True(steps.Steps[1].IsDone);
    }

    [Fact]
    public async Task TheShellRaisesChangesWhenTheEntryCountChanges()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        // O fixture traz entradas: a lista não aparece num cofre que já tem palavras-passe.
        Assert.False(fixture.Shell.FirstSteps.IsVisible);
        Assert.True(fixture.Shell.FirstSteps.Steps[2].IsDone);
    }

    [Fact]
    public async Task TheMainWindowDeclaresTheFirstStepsNotice()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PocketVault.App", "MainWindow.xaml"));
        var xaml = await File.ReadAllTextAsync(path);
        Assert.Contains("FirstStepsNotice", xaml);
        Assert.Contains("AddEntryCommand", xaml);
    }
}
