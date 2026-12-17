// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Application.Backups;
using PocketVault.Core.Backups;

using Button = System.Windows.Controls.Button;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace PocketVault.UnitTests;

/// <summary>
/// «Criar backup» passa a criar o backup completo (ADR-0068): progresso, cancelamento, aviso de
/// tamanho, falta de espaço, documentos em falta, e o tipo de cada linha da lista.
/// </summary>
public sealed class FullBackupButtonTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);

    private static BackupsViewModel Page(TestFullBackup full, FeaturePresentationTests.TestBackups? backups = null,
        FeaturePresentationTests.TestDialogs? dialogs = null, List<string>? statuses = null,
        IExternalBackupDestinationStore? destinationStore = null, IBackupDestinationPicker? destinationPicker = null,
        IPostCommitBackupScheduler? automaticBackup = null) =>
        new(backups ?? new FeaturePresentationTests.TestBackups { Listed = [] }, () => true, () => Task.CompletedTask,
            dialogs ?? new FeaturePresentationTests.TestDialogs(), (statuses ?? []).Add, now: () => Now, full: full,
            destinationStore: destinationStore, destinationPicker: destinationPicker, automaticBackup: automaticBackup);

    [Fact]
    public async Task TheButtonCreatesTheFullBackupAndNotTheDatabaseOnlyOne()
    {
        var legacy = new FeaturePresentationTests.TestBackups { Listed = [new("backup-a.pvbak-full", Now, 2_000_000)] };
        var full = new TestFullBackup { Documents = 3 };
        var statuses = new List<string>();
        var page = Page(full, legacy, statuses: statuses);

        await page.CreateCommand.ExecuteAsync();

        Assert.Equal(1, full.Creates);
        Assert.Equal(0, legacy.Creates);
        Assert.Single(page.Rows);
        Assert.False(page.HasCreateError);
        Assert.Contains(statuses, status => status.StartsWith("✓ Backup completo criado", StringComparison.Ordinal) && status.Contains("3 documentos"));
    }

    [Fact]
    public async Task AVaultWithoutDocumentsSaysSoInsteadOfPluralisingZero()
    {
        var full = new TestFullBackup { Documents = 0 };
        var statuses = new List<string>();

        await Page(full, statuses: statuses).CreateCommand.ExecuteAsync();

        Assert.Contains(statuses, status => status.StartsWith("✓ Backup completo criado", StringComparison.Ordinal) && !status.Contains("0 documentos"));
    }

    [Fact]
    public async Task ProgressAndStateAreExposedWhileTheBackupRunsAndResetAfterwards()
    {
        var full = new TestFullBackup { Estimate = new FullBackupEstimate(1_000, 9_000, 2) };
        var page = Page(full);
        var seen = new List<(bool Creating, double Fraction, string Text)>();
        full.During = (progress, _) =>
        {
            seen.Add((page.IsCreating, page.CreateProgress, page.CreateProgressText));
            progress!.Report(5_000);
            seen.Add((page.IsCreating, page.CreateProgress, page.CreateProgressText));
            progress.Report(10_000);
            seen.Add((page.IsCreating, page.CreateProgress, page.CreateProgressText));
            return Task.CompletedTask;
        };

        await page.CreateCommand.ExecuteAsync();

        Assert.All(seen, item => Assert.True(item.Creating));
        Assert.Equal(0, seen[0].Fraction);
        Assert.Equal(0.5, seen[1].Fraction, 3);
        Assert.Equal(1, seen[2].Fraction, 3);
        Assert.Contains("50", seen[1].Text);
        Assert.False(page.IsCreating);
        Assert.Equal(0, page.CreateProgress);
        Assert.Equal("", page.CreateProgressText);
    }

    [Fact]
    public async Task ProgressNeverLeavesTheZeroToOneRange()
    {
        var full = new TestFullBackup { Estimate = new FullBackupEstimate(1_000, 0, 0) };
        var page = Page(full);
        double max = -1, min = 2;
        full.During = (progress, _) =>
        {
            foreach (var value in new long[] { 0, 500, 999_999, 5 })
            {
                progress!.Report(value);
                max = Math.Max(max, page.CreateProgress); min = Math.Min(min, page.CreateProgress);
            }
            return Task.CompletedTask;
        };

        await page.CreateCommand.ExecuteAsync();

        Assert.InRange(min, 0, 1);
        Assert.InRange(max, 0, 1);
    }

    [Fact]
    public async Task CancellingStopsTheBackupWithoutAnErrorAndResetsTheState()
    {
        var full = new TestFullBackup();
        var started = new TaskCompletionSource();
        full.During = async (_, token) => { started.SetResult(); await Task.Delay(Timeout.Infinite, token); };
        var statuses = new List<string>();
        var page = Page(full, statuses: statuses);

        var running = page.CreateCommand.ExecuteAsync();
        await started.Task;
        Assert.True(page.IsCreating);
        Assert.True(page.CancelCreateCommand.CanExecute(null));
        page.CancelCreateCommand.Execute(null);
        await running;

        Assert.False(page.IsCreating);
        Assert.False(page.HasCreateError);
        Assert.Contains("Criação da cópia cancelada.", statuses);
        Assert.Equal(0, page.CreateProgress);
        Assert.False(page.CancelCreateCommand.CanExecute(null));
    }

    [Fact]
    public async Task LockingTheVaultWhileCreatingCancelsTheBackup()
    {
        var full = new TestFullBackup();
        var started = new TaskCompletionSource();
        full.During = async (_, token) => { started.SetResult(); await Task.Delay(Timeout.Infinite, token); };
        var page = Page(full);

        var running = page.CreateCommand.ExecuteAsync();
        await started.Task;
        page.Clear();   // é o que o ShellViewModel faz ao bloquear
        await running;

        Assert.False(page.IsCreating);
        Assert.False(page.HasCreateError);
    }

    [Fact]
    public async Task ABigBackupAsksFirstSayingHowBigAndDecliningCreatesNothing()
    {
        var full = new TestFullBackup { Estimate = new FullBackupEstimate(2_000_000, 700L * 1024 * 1024, 5) };
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = false };
        var statuses = new List<string>();
        var page = Page(full, dialogs: dialogs, statuses: statuses);

        await page.CreateCommand.ExecuteAsync();

        Assert.Equal(1, dialogs.Confirmations);
        Assert.Contains("MB", dialogs.LastConfirmMessage);
        Assert.Contains("5 documentos", dialogs.LastConfirmMessage);
        Assert.Equal(0, full.Creates);
        Assert.Contains("Backup não criado.", statuses);

        dialogs.Confirm = true;
        await page.CreateCommand.ExecuteAsync();
        Assert.Equal(1, full.Creates);
    }

    [Fact]
    public async Task ASmallBackupDoesNotAskAnything()
    {
        var full = new TestFullBackup { Estimate = new FullBackupEstimate(500_000, 5_000_000, 3) };
        var dialogs = new FeaturePresentationTests.TestDialogs();

        await Page(full, dialogs: dialogs).CreateCommand.ExecuteAsync();

        Assert.Equal(0, dialogs.Confirmations);
        Assert.Equal(1, full.Creates);
    }

    [Fact]
    public async Task CancelingExternalDestinationPickerCreatesNoBackupAndSavesNoDestination()
    {
        var full = new TestFullBackup();
        var store = new TestDestinationStore();
        var picker = new TestDestinationPicker { Result = null };
        var page = Page(full, destinationStore: store, destinationPicker: picker);

        await page.CreateExternalCommand.ExecuteAsync();

        Assert.Equal(1, picker.Calls);
        Assert.Equal(0, store.Saves);
        Assert.Equal(0, full.ExternalCreates);
        Assert.Equal(0, full.Creates);
        Assert.Null(page.ExternalDestination);
    }

    [Fact]
    public async Task ExternalBackupCommandUsesAndPersistsTheExplicitlySelectedDirectory()
    {
        var destination = Path.Combine(Path.GetTempPath(), "PocketVault-ExternalBackupTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        try
        {
            var full = new TestFullBackup();
            var store = new TestDestinationStore();
            var picker = new TestDestinationPicker { Result = destination };
            var page = Page(full, destinationStore: store, destinationPicker: picker);

            await page.CreateExternalCommand.ExecuteAsync();

            Assert.Equal(Path.GetFullPath(destination), store.SavedDestination);
            Assert.Equal(Path.GetFullPath(destination), full.ExternalDestination);
            Assert.Equal(1, full.ExternalCreates);
            Assert.Equal(0, full.Creates);
            Assert.Equal(Path.GetFullPath(destination), page.ExternalDestination);
            Assert.False(page.HasExternalBackupError);
        }
        finally { TestDirectory.Delete(destination); }
    }

    [Fact]
    public async Task MissingSavedExternalDestinationIsNotRecreatedOrUsed()
    {
        var missing = Path.Combine(Path.GetTempPath(), "PocketVault-ExternalBackupTests", Guid.NewGuid().ToString("N"));
        var full = new TestFullBackup();
        var store = new TestDestinationStore { SavedDestination = missing };
        var picker = new TestDestinationPicker();
        var page = Page(full, destinationStore: store, destinationPicker: picker);

        await page.CreateExternalCommand.ExecuteAsync();

        Assert.False(Directory.Exists(missing));
        Assert.Equal(0, full.ExternalCreates);
        Assert.Equal(0, picker.Calls);
        Assert.True(page.HasExternalBackupError);
    }

    [Fact]
    public void ExternalBackupControlsAreVisibleAndNamedWhenTheirDependenciesAreWired()
    {
        WpfTestHost.Run(() =>
        {
            var page = Page(new TestFullBackup(), destinationStore: new TestDestinationStore(), destinationPicker: new TestDestinationPicker());
            var view = new PocketVault.App.Views.BackupsView { DataContext = page };
            var host = new Window { Content = view, Width = 900, Height = 700, ShowInTaskbar = false };
            try
            {
                host.Show();
                view.UpdateLayout();

                var card = (FrameworkElement)view.FindName("ExternalBackupCard");
                var choose = (Button)view.FindName("ChooseExternalDestinationButton");
                var create = (Button)view.FindName("CreateExternalButton");
                Assert.Equal(Visibility.Visible, card.Visibility);
                Assert.False(string.IsNullOrWhiteSpace((string)choose.GetValue(AutomationProperties.NameProperty)));
                Assert.False(string.IsNullOrWhiteSpace((string)create.GetValue(AutomationProperties.NameProperty)));
                Assert.True(create.IsEnabled);
            }
            finally { host.Close(); }
        });
    }

    [Fact]
    public void PendingAutomaticBackupIsVisibleAndCanBeRetriedAccessibly()
    {
        WpfTestHost.Run(() =>
        {
            var scheduler = new TestAutomaticBackupScheduler
            {
                State = new AutomaticBackupState(true, Now.AddMinutes(-1)),
                ClearOnRetry = true
            };
            var page = Page(new TestFullBackup(), destinationStore: new TestDestinationStore(),
                destinationPicker: new TestDestinationPicker(), automaticBackup: scheduler);
            var view = new PocketVault.App.Views.BackupsView { DataContext = page };
            var host = new Window { Content = view, Width = 900, Height = 700, ShowInTaskbar = false };
            try
            {
                host.Show();
                WpfTestHost.Pump(page.RefreshAsync());
                view.UpdateLayout();

                var button = (Button)view.FindName("RetryAutomaticBackupButton");
                Assert.True(page.HasPendingAutomaticBackup);
                Assert.True(button.IsEnabled);
                Assert.False(string.IsNullOrWhiteSpace((string)button.GetValue(AutomationProperties.NameProperty)));

                WpfTestHost.Pump(page.RetryAutomaticBackupCommand.ExecuteAsync());
                view.UpdateLayout();
                Assert.False(page.HasPendingAutomaticBackup);
                Assert.Equal(1, scheduler.Retries);
            }
            finally { host.Close(); }
        });
    }

    [Fact]
    public async Task NotEnoughSpaceSaysHowMuchIsNeededAndNothingTechnical()
    {
        var full = new TestFullBackup { Fail = new InsufficientBackupSpaceException(5L * 1024 * 1024 * 1024, 100L * 1024 * 1024) };
        var statuses = new List<string>();
        var page = Page(full, statuses: statuses);

        await page.CreateCommand.ExecuteAsync();

        Assert.True(page.HasCreateError);
        Assert.Contains("espaço", page.CreateError);
        Assert.Contains("GB", page.CreateError);
        Assert.Contains("Não foi possível criar o backup.", statuses);
        Assert.False(page.IsCreating);
    }

    [Fact]
    public async Task AnIoFailureKeepsTheGenericAdviceAndLeavesTheStateClean()
    {
        var full = new TestFullBackup { Fail = new IOException("synthetic io failure with C:\\secret\\path") };
        var page = Page(full);

        await page.CreateCommand.ExecuteAsync();

        Assert.True(page.HasCreateError);
        Assert.DoesNotContain("secret", page.CreateError);
        Assert.False(page.IsCreating);
        Assert.True(page.CreateCommand.CanExecute(null));
    }

    [Fact]
    public async Task DocumentsThatCouldNotBeFoundAreCountedInAWarningAndNeverNamed()
    {
        var full = new TestFullBackup { Documents = 4, Missing = 2 };
        var statuses = new List<string>();
        var page = Page(full, statuses: statuses);

        await page.CreateCommand.ExecuteAsync();

        Assert.True(page.HasCreateWarning);
        Assert.Contains("2 documentos", page.CreateWarning);
        Assert.Contains("não foram encontrados", page.CreateWarning);
        Assert.False(page.HasCreateError);

        full.Missing = 0;
        await page.CreateCommand.ExecuteAsync();
        Assert.False(page.HasCreateWarning);
    }

    [Fact]
    public async Task EachRowSaysTheKindAndTheSize()
    {
        var backups = new FeaturePresentationTests.TestBackups
        {
            Listed =
            [
                new("backup-a.pvbak-full", Now.AddHours(-1), 3_000_000),
                new("backup-b.pvbak", Now.AddDays(-3), 432_000),
                new("pre-restore-c.pvbak", Now.AddDays(-5), 428_000)
            ]
        };
        var page = Page(new TestFullBackup(), backups);

        await page.RefreshAsync();

        Assert.StartsWith("Completo · " + DocumentAppearances.Size(3_000_000), page.Rows[0].Subtitle);
        Assert.StartsWith("Só a base de dados · " + DocumentAppearances.Size(432_000), page.Rows[1].Subtitle);
        Assert.Contains("completo", page.Rows[0].AccessibleName);
        Assert.Contains("só a base de dados", page.Rows[1].AccessibleName);
        Assert.All(page.Rows, row => Assert.DoesNotContain("pvbak", row.Title + row.Subtitle + row.AccessibleName));
    }

    [Fact]
    public async Task ThePageSaysHowBigANewBackupWillBe()
    {
        var full = new TestFullBackup { Estimate = new FullBackupEstimate(1_000_000, 4_000_000, 3) };
        var page = Page(full);

        await page.RefreshAsync();

        Assert.Contains(DocumentAppearances.Size(5_000_000), page.SizeNote);
        Assert.Contains("3 documentos", page.SizeNote);
    }

    [Fact]
    public async Task WithoutTheFullBackupWiredTheOldBehaviourIsUntouched()
    {
        var legacy = new FeaturePresentationTests.TestBackups { Listed = [] };
        var page = new BackupsViewModel(legacy, () => true, () => Task.CompletedTask, new FeaturePresentationTests.TestDialogs(), _ => { });

        await page.CreateCommand.ExecuteAsync();

        Assert.Equal(1, legacy.Creates);
        Assert.False(page.IsCreating);
    }

    [Fact]
    public void TheViewShowsAnAccessibleProgressPanelThatIsOnlyVisibleWhileCreating()
    {
        WpfTestHost.Run(() =>
        {
            var full = new TestFullBackup();
            var page = Page(full);
            var view = new PocketVault.App.Views.BackupsView { DataContext = page };
            var host = new Window { Content = view, Width = 900, Height = 700, ShowInTaskbar = false };
            try
            {
                host.Show();
                view.UpdateLayout();

                var panel = (FrameworkElement)view.FindName("CreateProgressPanel");
                var bar = (ProgressBar)view.FindName("CreateProgressBar");
                var cancel = (Button)view.FindName("CancelCreateButton");
                Assert.NotNull(panel); Assert.NotNull(bar); Assert.NotNull(cancel);
                Assert.Equal(Visibility.Collapsed, panel.Visibility);
                Assert.Equal(System.Windows.Application.Current.FindResource("Pv.ProgressBar"), bar.Style);
                Assert.False(string.IsNullOrWhiteSpace((string)bar.GetValue(AutomationProperties.NameProperty)));
                Assert.False(string.IsNullOrWhiteSpace((string)cancel.GetValue(AutomationProperties.NameProperty)));
                Assert.Equal(1, bar.Maximum);

                var started = new TaskCompletionSource();
                var release = new TaskCompletionSource();
                full.During = async (progress, _) => { progress!.Report(1); started.SetResult(); await release.Task; };
                var running = page.CreateCommand.ExecuteAsync();
                WpfTestHost.Pump(started.Task);
                view.UpdateLayout();
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.True(cancel.IsEnabled);

                release.SetResult();
                WpfTestHost.Pump(running);
                view.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, panel.Visibility);
            }
            finally { host.Close(); }
        });
    }

    [Fact]
    public void TheWhereCardNowSaysDocumentsAreIncludedAndStillWarnsAboutTheSameComputer()
    {
        WpfTestHost.Run(() =>
        {
            var view = new PocketVault.App.Views.BackupsView { DataContext = Page(new TestFullBackup()) };
            var card = (FrameworkElement)view.FindName("WhereCard");
            var text = string.Join(" ", LogicalText(card));

            Assert.DoesNotContain("não entram", text);
            Assert.Contains("Documentos", text);
            Assert.Contains("computador", text);
            Assert.Contains("outro sítio", text);
        });
    }

    private static IEnumerable<string> LogicalText(DependencyObject root)
    {
        if (root is TextBlock block) yield return string.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text)) is { Length: > 0 } joined ? joined : block.Text;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var text in LogicalText(child)) yield return text;
    }

    internal sealed class TestFullBackup : IFullBackupCreation
    {
        public FullBackupEstimate Estimate { get; set; } = new(100_000, 0, 0);
        public int Documents { get; set; }
        public int Missing { get; set; }
        public int Creates { get; private set; }
        public int ExternalCreates { get; private set; }
        public string? ExternalDestination { get; private set; }
        public Exception? Fail { get; set; }
        public Func<IProgress<long>?, CancellationToken, Task>? During { get; set; }

        public Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default) => Task.FromResult(Estimate);

        public async Task<FullBackupSummary> CreateAsync(IProgress<long>? progress, CancellationToken cancellationToken = default)
        {
            Creates++;
            if (During is not null) await During(progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail is not null) throw Fail;
            return new FullBackupSummary(new BackupDescriptor("backup-sintetico.pvbak-full", Now, 4_200_000), Documents, Missing);
        }

        public Task<FullBackupSummary> CreateExternalAsync(string destinationDirectory, IProgress<long>? progress,
            CancellationToken cancellationToken = default)
        {
            ExternalCreates++;
            ExternalDestination = Path.GetFullPath(destinationDirectory);
            return CreateExternalCoreAsync(progress, cancellationToken);
        }

        private async Task<FullBackupSummary> CreateExternalCoreAsync(IProgress<long>? progress, CancellationToken cancellationToken)
        {
            if (During is not null) await During(progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail is not null) throw Fail;
            return new FullBackupSummary(new BackupDescriptor("backup-externo-sintetico.pvbak-full", Now, 4_200_000), Documents, Missing);
        }
    }

    private sealed class TestDestinationStore : IExternalBackupDestinationStore
    {
        public string? SavedDestination { get; set; }
        public int Saves { get; private set; }
        public Task<string?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(SavedDestination);
        public Task SaveAsync(string destinationDirectory, CancellationToken cancellationToken = default)
        {
            Saves++;
            SavedDestination = Path.GetFullPath(destinationDirectory);
            return Task.CompletedTask;
        }
        public Task ClearAsync(CancellationToken cancellationToken = default) { SavedDestination = null; return Task.CompletedTask; }
    }

    private sealed class TestDestinationPicker : IBackupDestinationPicker
    {
        public string? Result { get; init; }
        public int Calls { get; private set; }
        public Task<string?> PickDirectoryAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }
    }

    private sealed class TestAutomaticBackupScheduler : IPostCommitBackupScheduler
    {
        public event Action<AutomaticBackupState>? StateChanged;
        public AutomaticBackupState State { get; set; } = AutomaticBackupState.Empty;
        public bool ClearOnRetry { get; set; }
        public int Retries { get; private set; }
        public Task ScheduleAsync(CancellationToken cancellationToken = default)
        { State = new AutomaticBackupState(true, Now.AddMinutes(5)); StateChanged?.Invoke(State); return Task.CompletedTask; }
        public Task RetryPendingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RetryNowAsync(CancellationToken cancellationToken = default)
        {
            Retries++;
            if (ClearOnRetry) { State = AutomaticBackupState.Empty; StateChanged?.Invoke(State); }
            return Task.CompletedTask;
        }
        public Task<AutomaticBackupState> GetStateAsync(CancellationToken cancellationToken = default) => Task.FromResult(State);
        public Task MarkExternalBackupCompletedAsync(AutomaticBackupState observedState, CancellationToken cancellationToken = default)
        { if (State == observedState) State = AutomaticBackupState.Empty; StateChanged?.Invoke(State); return Task.CompletedTask; }
    }
}
