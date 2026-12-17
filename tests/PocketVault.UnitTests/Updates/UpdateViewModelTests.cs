// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Updates;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdateViewModelTests
{
    [Fact]
    public async Task CheckNowCommand_ReportsValidatedUpdateAndLaterKeepsItAvailable()
    {
        var release = Release("1.1.0");
        var downloader = new FakeDownloader();
        using var viewModel = Create(new FakeFeed(release), downloader, new FakeHandoff(), () => false, () => Task.FromResult(true));

        await viewModel.CheckNowCommand.ExecuteAsync();
        Assert.Equal(UpdatePresentationState.Available, viewModel.State);
        Assert.Equal("1.1.0", viewModel.AvailableVersion);
        Assert.True(viewModel.CanInstall);

        await viewModel.LaterCommand.ExecuteAsync();
        Assert.False(viewModel.IsPanelOpen);
        Assert.Equal(UpdatePresentationState.Available, viewModel.State);
        Assert.Equal(0, downloader.Calls);
    }

    [Fact]
    public async Task StartupOfflineStateIsQuietUntilManualCheckOpensPanel()
    {
        using var viewModel = Create(new FakeFeed(new UpdateFeedUnavailableException()), new FakeDownloader(), new FakeHandoff(),
            () => false, () => Task.FromResult(true));

        viewModel.CheckOnStartup();
        await WaitUntilAsync(() => viewModel.State == UpdatePresentationState.Offline);

        Assert.False(viewModel.IsPanelOpen);
        await viewModel.CheckNowCommand.ExecuteAsync();
        Assert.True(viewModel.IsPanelOpen);
        Assert.Equal(UpdatePresentationState.Offline, viewModel.State);
        Assert.DoesNotContain("synthetic", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstallCommand_DoesNotDownloadUntilEntryDraftIsResolved()
    {
        var downloader = new FakeDownloader();
        using var viewModel = Create(new FakeFeed(Release("1.1.0")), downloader, new FakeHandoff(),
            () => false, () => Task.FromResult(false));
        await viewModel.CheckNowCommand.ExecuteAsync();

        await viewModel.InstallCommand.ExecuteAsync();

        Assert.Equal(0, downloader.Calls);
        Assert.Equal(UpdatePresentationState.Available, viewModel.State);
        Assert.Contains("rascunho", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PreparingEntryDraftBlocksConcurrentManualCheck()
    {
        var resolver = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var feed = new FakeFeed(Release("1.1.0"));
        var downloader = new FakeDownloader();
        using var viewModel = Create(feed, downloader, new FakeHandoff(), () => false, () => resolver.Task);
        await viewModel.CheckNowCommand.ExecuteAsync();

        var install = viewModel.InstallCommand.ExecuteAsync();
        await WaitUntilAsync(() => viewModel.IsPreparingInstall);
        Assert.False(viewModel.CheckNowCommand.CanExecute(null));
        await viewModel.CheckNowCommand.ExecuteAsync();
        Assert.Equal(1, feed.Calls);
        Assert.Equal(0, downloader.Calls);

        resolver.SetResult(true);
        await install;
        Assert.Equal(1, downloader.Calls);
    }

    [Fact]
    public async Task InstallCommand_BlocksUnsavedNotesOrDocumentMetadataBeforeDownload()
    {
        var downloader = new FakeDownloader();
        using var viewModel = Create(new FakeFeed(Release("1.1.0")), downloader, new FakeHandoff(),
            () => true, () => Task.FromResult(true));
        await viewModel.CheckNowCommand.ExecuteAsync();

        await viewModel.InstallCommand.ExecuteAsync();

        Assert.Equal(0, downloader.Calls);
        Assert.False(viewModel.CanInstall);
        Assert.Contains("guarda", viewModel.InstallBlockedReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstallCommand_TransfersOnlyAfterApprovalAndHandsOffVerifiedPackage()
    {
        var release = Release("1.1.0");
        var package = new DownloadedUpdatePackage("installer", "manifest", "signature");
        var downloader = new FakeDownloader(package);
        var handoff = new FakeHandoff();
        using var viewModel = Create(new FakeFeed(release), downloader, handoff, () => false, () => Task.FromResult(true));
        await viewModel.CheckNowCommand.ExecuteAsync();

        Assert.Equal(0, downloader.Calls);
        await viewModel.InstallCommand.ExecuteAsync();

        Assert.Equal(1, downloader.Calls);
        Assert.Same(package, handoff.Package);
        Assert.Equal(UpdatePresentationState.Applying, viewModel.State);
    }

    [Fact]
    public async Task CancelDownloadCommand_CancelsTransferWithoutCallingInstaller()
    {
        var downloader = new FakeDownloader(blockUntilCanceled: true);
        var handoff = new FakeHandoff();
        using var viewModel = Create(new FakeFeed(Release("1.1.0")), downloader, handoff, () => false, () => Task.FromResult(true));
        await viewModel.CheckNowCommand.ExecuteAsync();
        var install = viewModel.InstallCommand.ExecuteAsync();
        await downloader.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await viewModel.CancelDownloadCommand.ExecuteAsync();
        await install;

        Assert.Equal(UpdatePresentationState.Available, viewModel.State);
        Assert.False(viewModel.IsDownloading);
        Assert.Null(handoff.Package);
    }

    [Fact]
    public async Task UpdateButtonIsHiddenUntilThereIsAnUpdateToApply()
    {
        using var viewModel = Create(new FakeFeed(Release("1.1.0")), new FakeDownloader(), new FakeHandoff(), () => false, () => Task.FromResult(true));
        Assert.False(viewModel.ShowUpdateAction, "antes de qualquer verificação o botão não aparece");

        await viewModel.CheckNowCommand.ExecuteAsync();
        Assert.True(viewModel.ShowUpdateAction, "com atualização disponível o botão aparece");
    }

    [Fact]
    public async Task UpdateButtonStaysHiddenWhenAlreadyUpToDate()
    {
        using var viewModel = Create(new FakeFeed((UpdateRelease?)null), new FakeDownloader(), new FakeHandoff(), () => false, () => Task.FromResult(true));
        await viewModel.CheckNowCommand.ExecuteAsync();
        Assert.False(viewModel.HasUpdate);
        Assert.False(viewModel.ShowUpdateAction);
    }

    [Fact]
    public async Task UpdateButtonNeverAppearsOnStoreManagedInstallations()
    {
        using var viewModel = new UpdateViewModel(new FakeFeed(Release("1.1.0")), new FakeDownloader(), new FakeHandoff(), "1.0.0",
            () => false, () => Task.FromResult(true), storeManaged: true);
        await viewModel.CheckNowCommand.ExecuteAsync();
        Assert.False(viewModel.ShowUpdateAction);
    }

    private static UpdateViewModel Create(IUpdateFeed feed, IUpdatePackageDownloader downloader,
        IUpdateInstallerHandoff handoff, Func<bool> hasUnsavedChanges, Func<Task<bool>> resolveDraft) =>
        new(feed, downloader, handoff, "1.0.0", hasUnsavedChanges, resolveDraft);

    private static UpdateRelease Release(string version) => new(version, "stable", "win-x64",
        new Uri("https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v1.1.0/PocketVaultSetup.exe"),
        8, new string('0', 64), "Notas sintéticas.");

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!predicate()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeFeed(object response) : IUpdateFeed
    {
        public int Calls { get; private set; }
        public Task<UpdateRelease?> CheckAsync(CancellationToken cancellationToken)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            if (response is UpdateFeedUnavailableException exception) throw exception;
            return Task.FromResult((UpdateRelease?)response);
        }
    }

    private sealed class FakeDownloader(DownloadedUpdatePackage? package = null, bool blockUntilCanceled = false) : IUpdatePackageDownloader
    {
        public int Calls { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<DownloadedUpdatePackage> DownloadAndVerifyAsync(UpdateRelease release,
            IProgress<UpdateDownloadProgress> progress, CancellationToken cancellationToken)
        {
            Calls++;
            Started.TrySetResult();
            progress.Report(new UpdateDownloadProgress(8, 8));
            if (blockUntilCanceled)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return package ?? new DownloadedUpdatePackage("installer", "manifest", "signature");
        }
    }

    private sealed class FakeHandoff : IUpdateInstallerHandoff
    {
        public DownloadedUpdatePackage? Package { get; private set; }
        public Task StartApplyAsync(DownloadedUpdatePackage package, UpdateRelease release, CancellationToken cancellationToken)
        { Package = package; return Task.CompletedTask; }
    }
}
