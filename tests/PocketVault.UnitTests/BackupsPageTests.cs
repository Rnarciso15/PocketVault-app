// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;

using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using Size = System.Windows.Size;

namespace PocketVault.UnitTests;

/// <summary>
/// Backups depois do redesenho: o último backup à vista, onde estão e o que levam, a lista com
/// Restaurar, e os erros que se podem resolver. Só backups sintéticos; criar e restaurar continuam
/// a passar pelo serviço e pela confirmação de sempre.
/// </summary>
public sealed class BackupsPageTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 15, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0.2, "há instantes")]
    [InlineData(5, "há 5 minutos")]
    [InlineData(1, "há 1 minuto")]
    [InlineData(60 * 3, "há 3 horas")]
    [InlineData(60 * 24 * 2, "há 2 dias")]
    [InlineData(60 * 24 * 90, "há 3 meses")]
    [InlineData(60 * 24 * 400, "há mais de um ano")]
    public void TheLatestBackupIsSaidInPlainWords(double minutesAgo, string expected)
    {
        Assert.Equal(expected, BackupsViewModel.Relative(Now.AddMinutes(-minutesAgo), Now));
    }

    [Fact]
    public void DatesAreWrittenOutWithFixedPortugueseNames()
    {
        var local = new DateTimeOffset(2026, 9, 13, 10, 28, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 9, 13, 10, 28, 0)));
        Assert.Equal("Domingo, 13 set 2026, 10:28", BackupsViewModel.LongDate(local.ToUniversalTime()));
    }

    [Fact]
    public async Task ThePageSaysWhenTheLastBackupWasAndListsTheRestNewestFirst()
    {
        var service = new FeaturePresentationTests.TestBackups
        {
            Listed =
            [
                new("backup-a.pvbak", Now.AddDays(-9), 421_000),
                new("backup-b.pvbak", Now.AddDays(-2), 432_000),
                new("pre-restore-c.pvbak", Now.AddDays(-5), 428_000)
            ]
        };
        var page = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new FeaturePresentationTests.TestDialogs(), _ => { }, now: () => Now);

        await page.RefreshAsync();

        Assert.True(page.HasLatest);
        Assert.Equal("Último backup há 2 dias", page.LatestTitle);
        Assert.EndsWith("· guardado neste computador", page.LatestDetail);
        Assert.Equal(new[] { "backup-b.pvbak", "pre-restore-c.pvbak", "backup-a.pvbak" }, page.Rows.Select(row => row.Backup.FileName));
        Assert.Equal($"Só a base de dados · {DocumentAppearances.Size(432_000)} · a mais recente", page.Rows[0].Subtitle);
        Assert.EndsWith("· guardado antes de um restauro", page.Rows[1].Subtitle);
        Assert.Equal($"Só a base de dados · {DocumentAppearances.Size(421_000)}", page.Rows[2].Subtitle);
        Assert.StartsWith("Backup de ", page.Rows[0].AccessibleName);
        // O nome do ficheiro não aparece em lado nenhum da linha.
        Assert.All(page.Rows, row => Assert.DoesNotContain(".pvbak", row.Title + row.Subtitle + row.AccessibleName));
        Assert.Equal(Path.Combine("data", "documents"), page.DocumentsFolder);
    }

    [Fact]
    public async Task WithoutBackupsThePageInvitesTheFirstOne()
    {
        var service = new FeaturePresentationTests.TestBackups { Listed = [] };
        var page = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new FeaturePresentationTests.TestDialogs(), _ => { }, now: () => Now);

        await page.RefreshAsync();

        Assert.False(page.HasLatest);
        Assert.Equal("Ainda não há backups", page.LatestTitle);
        Assert.True(page.IsEmptyState);
        Assert.Empty(page.Rows);
    }

    [Fact]
    public async Task AFailedCreateSaysWhatToDoAndTheNextSuccessClearsIt()
    {
        var service = new FeaturePresentationTests.TestBackups { Listed = [], FailCreate = true };
        var statuses = new List<string>();
        var page = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new FeaturePresentationTests.TestDialogs(), statuses.Add, now: () => Now);

        await page.CreateCommand.ExecuteAsync();

        Assert.True(page.HasCreateError);
        Assert.Contains("espaço livre", page.CreateError);
        Assert.Contains("Não foi possível criar o backup.", statuses);

        service.FailCreate = false;
        service.Listed = [new("backup-new.pvbak", Now, 1_000)];
        await page.CreateCommand.ExecuteAsync();

        Assert.False(page.HasCreateError);
        Assert.Equal(2, service.Creates);
        Assert.Single(page.Rows);
        Assert.Contains("✓ Backup criado", statuses);
    }

    [Fact]
    public async Task AFailedListCanBeTriedAgain()
    {
        var service = new FeaturePresentationTests.TestBackups { FailList = true };
        var page = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new FeaturePresentationTests.TestDialogs(), _ => { }, now: () => Now);

        await page.RefreshAsync();
        Assert.True(page.HasLoadError);
        Assert.False(page.IsEmptyState);

        service.FailList = false;
        service.Listed = [new("backup-a.pvbak", Now.AddHours(-3), 1_000)];
        await page.RefreshCommand.ExecuteAsync();
        Assert.False(page.HasLoadError);
        Assert.Equal("Último backup há 3 horas", page.LatestTitle);
    }

    /// <summary>Restaurar a partir de uma linha continua a pedir confirmação, e dizer «não» não mexe em nada.</summary>
    [Fact]
    public async Task RestoringARowAsksFirstNamingTheBackupAndLocksBeforeRestoring()
    {
        var service = new FeaturePresentationTests.TestBackups { Listed = [new("backup-a.pvbak", Now.AddDays(-5), 1_000), new("backup-b.pvbak", Now.AddDays(-1), 1_000)] };
        var dialogs = new FeaturePresentationTests.TestDialogs();
        var unlocked = true;
        var page = new BackupsViewModel(service, () => unlocked, () => { unlocked = false; service.Locked = true; return Task.CompletedTask; }, dialogs, _ => { }, now: () => Now);
        await page.RefreshAsync();
        var older = page.Rows.Single(row => row.Backup.FileName == "backup-a.pvbak");

        await page.RestoreItemCommand.ExecuteAsync(older);

        Assert.Equal(1, dialogs.Confirmations);
        Assert.Equal(0, service.Restores);
        Assert.True(unlocked);
        Assert.StartsWith("Restaurar o backup de ", dialogs.LastConfirmTitle);
        Assert.Contains(BackupsViewModel.LongDate(older.Backup.CreatedUtc).ToLowerInvariant(), dialogs.LastConfirmTitle);
        Assert.Contains("guarda um backup do estado atual", dialogs.LastConfirmMessage);

        dialogs.Confirm = true;
        await page.RestoreItemCommand.ExecuteAsync(older);
        Assert.Equal(1, service.Restores);
        Assert.False(unlocked);
    }

    [Fact]
    public void ThePageRendersEveryStateAtEverySizeAndTheRowIsReachableByKeyboard()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                var now = DateTimeOffset.UtcNow;
                fixture.Backups.Listed = [.. Enumerable.Range(0, 7).Select(index =>
                    new BackupDescriptor($"backup-{index}.pvbak", now.AddDays(-2 - index * 3).AddHours(-index), 432_000 - index * 2_000))];
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Backups"));
                var content = (FrameworkElement)window.Content;
                Assert.False(fixture.Shell.ShowShellHeader);

                RenderEverywhere(content, "Backups");

                var view = Descendants(content).OfType<PocketVault.App.Views.BackupsView>().Single();
                WindowLayout.Apply(content, 1180, 720);
                Layout(content, new Size(1180, 720));
                var list = (ListBox)view.FindName("BackupList");
                Assert.Equal(7, list.Items.Count);
                var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
                var buttons = Descendants(row).OfType<Button>().ToList();
                Assert.Equal(2, buttons.Count);
                var restore = buttons[0];
                Assert.Equal(Visibility.Hidden, ((FrameworkElement)restore.Parent).Visibility);
                Assert.True(restore.IsTabStop);
                Assert.StartsWith("Restaurar o backup de ", (string)restore.GetValue(AutomationProperties.NameProperty));
                Assert.StartsWith("Apagar o backup de ", (string)buttons[1].GetValue(AutomationProperties.NameProperty));
                Assert.True(buttons[1].IsTabStop);
                // A página dita o que se perde e o que fica de fora, sem precisar de scroll a 1180×720.
                var where = (FrameworkElement)view.FindName("WhereCard");
                Assert.True(where.TranslatePoint(new Point(0, where.ActualHeight), content).Y < 720);

                fixture.Backups.FailCreate = true;
                WpfTestHost.Pump(fixture.Shell.BackupPage.CreateCommand.ExecuteAsync());
                RenderEverywhere(content, "BackupsErro");
                AssertNoticeTextWraps(view);
                fixture.Backups.FailCreate = false;

                fixture.Backups.Listed = [];
                WpfTestHost.Pump(fixture.Shell.BackupPage.RefreshAsync());
                RenderEverywhere(content, "BackupsVazio");
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    /// <summary>1180×720, 900×560, 910×480 e o mínimo 840×450; 125 % e 150 % nos mais pequenos.</summary>
    internal static void RenderEverywhere(FrameworkElement content, string name)
    {
        EntriesRenderTests.RenderAll(content, name);
        WindowLayout.Apply(content, 840, 450);
        DesignSystemTests.Render(content, $"{name}-minimo", new Size(840, 450));
        DesignSystemTests.Render(content, $"{name}-minimo", new Size(840, 450), 1.5);
    }

    /// <summary>
    /// O texto de um aviso é conteúdo explícito, e o estilo implícito do modelo não lhe chega: sem
    /// estilo próprio, uma mensagem longa fica cortada a 840 px em vez de passar à linha seguinte.
    /// </summary>
    internal static void AssertNoticeTextWraps(FrameworkElement view)
    {
        foreach (var notice in Descendants(view).OfType<HeaderedContentControl>().Where(control => control.Content is not null))
            foreach (var text in LogicalTreeHelper.GetChildren(notice).OfType<DependencyObject>().Prepend(notice).SelectMany(Logical).OfType<TextBlock>())
                Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
    }

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Logical(child)) yield return descendant;
    }

    internal static void Layout(FrameworkElement content, Size size)
    {
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
