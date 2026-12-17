// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation.Peers;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>O esqueleto de carregamento: só depois de ~150 ms, com o formato do conteúdo, parado sem animações e legível por leitores de ecrã.</summary>
public sealed class SkeletonTests
{
    [Fact]
    public async Task AFastLoadNeverShowsTheSkeleton()
    {
        var changes = 0;
        var gate = new LoadingGate(() => changes++, TimeSpan.FromMilliseconds(500));
        using (gate.Begin()) await Task.Yield();
        await Task.Delay(700);

        Assert.False(gate.IsVisible);
        Assert.True(gate.HasCompleted);
        Assert.Equal(1, changes);                       // só o fim; nunca apareceu nem desapareceu
    }

    [Fact]
    public async Task ASlowLoadShowsTheSkeletonAfterTheDelayAndHidesItAtTheEnd()
    {
        var gate = new LoadingGate(() => { }, TimeSpan.FromMilliseconds(30));
        var load = gate.Begin();
        Assert.False(gate.IsVisible);                   // ainda dentro do atraso
        await Task.Delay(120);
        Assert.True(gate.IsVisible);
        Assert.False(gate.HasCompleted);
        load.Dispose();
        Assert.False(gate.IsVisible);
        Assert.True(gate.HasCompleted);
        Assert.Equal(150, LoadingGate.DelayMs);
    }

    [Fact]
    public async Task ResettingForgetsTheLoadAndAStaleLoadCannotShowItAgain()
    {
        var gate = new LoadingGate(() => { }, TimeSpan.FromMilliseconds(30));
        var load = gate.Begin();
        gate.Reset();
        await Task.Delay(100);
        Assert.False(gate.IsVisible);
        load.Dispose();
        Assert.False(gate.HasCompleted);                // o fim de um carregamento antigo não conta para a sessão nova
    }

    [Fact]
    public void TheShimmerRunsOnlyWhileVisibleAndWithAnimationsOn()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(true);
            try
            {
                var block = new Skeleton { Width = 200, Height = 12 };
                var host = new Window { Content = block, Width = 300, Height = 100, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                host.Show(); host.UpdateLayout();
                Assert.True(block.IsAnimating);
                block.Visibility = Visibility.Collapsed;
                Assert.False(block.IsAnimating, "Escondido, o relógio tem de sair da árvore de tempo.");
                block.Visibility = Visibility.Visible;
                Assert.True(block.IsAnimating);
                host.Close();
                Assert.False(block.IsAnimating);
            }
            finally { MotionPolicy.OverrideForTests(null); }
        });
    }

    [Fact]
    public void WithoutAnimationsTheBlockIsStatic()
    {
        WpfTestHost.Run(() =>
        {
            MotionPolicy.OverrideForTests(false);
            try
            {
                var block = new Skeleton { Width = 200, Height = 12 };
                var host = new Window { Content = block, Width = 300, Height = 100, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                host.Show(); host.UpdateLayout();
                Assert.False(block.IsAnimating);
                Assert.True(block.ActualWidth > 0);     // continua a ver-se, só não se mexe
                host.Close();
            }
            finally { MotionPolicy.OverrideForTests(null); }
        });
    }

    [Theory]
    [InlineData(SkeletonShape.Row, 5)]
    [InlineData(SkeletonShape.Card, 3)]
    [InlineData(SkeletonShape.Title, 1)]
    public void TheGroupHasTheShapeOfTheFinalContentAndIsAnnouncedAsLoading(SkeletonShape shape, int count)
    {
        WpfTestHost.Run(() =>
        {
            var rows = new SkeletonRows { Shape = shape, Count = count };
            var stack = (System.Windows.Controls.StackPanel)rows.Child;
            Assert.Equal(count, stack.Children.Count);
            Assert.False(rows.IsHitTestVisible);

            var peer = UIElementAutomationPeer.CreatePeerForElement(rows);
            Assert.Equal("A carregar", peer.GetName());
            Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            Assert.Empty(peer.GetChildren() ?? []);     // os blocos não poluem a árvore de acessibilidade
            Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite, System.Windows.Automation.AutomationProperties.GetLiveSetting(rows));
        });
    }

    [Fact]
    public async Task ThePageListsShowTheSkeletonInsteadOfAnEmptyStateWhileLoading()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PocketVault.App", "Views"));
        foreach (var view in new[] { "FavoritesView", "CategoriesView", "BackupsView", "NotesView", "DocumentsView", "EntryEditorView", "UpdatePopover", "SharingView" })
            Assert.Contains("p:SkeletonRows", await File.ReadAllTextAsync(Path.Combine(root, view + ".xaml")));
        foreach (var view in new[] { "FavoritesView", "CategoriesView", "BackupsView" })
            Assert.DoesNotContain("A carregar palavras-passe…", await File.ReadAllTextAsync(Path.Combine(root, view + ".xaml")));
    }
}
