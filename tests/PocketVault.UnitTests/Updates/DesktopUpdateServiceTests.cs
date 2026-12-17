// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class DesktopUpdateServiceTests
{
    [Fact]
    public async Task CheckAsync_ReturnsAvailableOnlyForNewerStableX64Release()
    {
        var feed = new FakeUpdateFeed(Release("0.5.2"));
        var service = new DesktopUpdateService(feed);

        var result = await service.CheckAsync("0.5.2-alpha.1", CancellationToken.None);

        Assert.Equal(UpdateCheckState.Available, result.State);
        Assert.Equal("0.5.2", result.Release?.Version);
    }

    [Theory]
    [InlineData("0.5.2", "0.5.2", "stable", "win-x64")]
    [InlineData("0.5.2", "0.5.1", "stable", "win-x64")]
    [InlineData("0.5.2", "0.5.3-rc.1", "stable", "win-x64")]
    [InlineData("0.5.2", "0.5.3", "preview", "win-x64")]
    [InlineData("0.5.2", "0.5.3", "stable", "win-arm64")]
    public async Task CheckAsync_HidesDowngradesAndIncompatibleReleases(
        string installed, string offered, string channel, string architecture)
    {
        var result = await new DesktopUpdateService(new FakeUpdateFeed(Release(offered, channel, architecture)))
            .CheckAsync(installed, CancellationToken.None);

        Assert.Equal(UpdateCheckState.Unavailable, result.State);
        Assert.Null(result.Release);
    }

    [Fact]
    public async Task CheckAsync_ReportsCurrentWhenFeedHasNoUpdate()
    {
        var result = await new DesktopUpdateService(new FakeUpdateFeed(null))
            .CheckAsync("0.5.2", CancellationToken.None);

        Assert.Equal(UpdateCheckState.Current, result.State);
    }

    [Fact]
    public async Task CheckAsync_ReportsUnavailableWithoutExposingFeedException()
    {
        var result = await new DesktopUpdateService(new FakeUpdateFeed(new UpdateFeedUnavailableException()))
            .CheckAsync("0.5.2", CancellationToken.None);

        Assert.Equal(new UpdateCheckResult(UpdateCheckState.Unavailable, null), result);
    }

    [Fact]
    public async Task CheckAsync_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DesktopUpdateService(new FakeUpdateFeed(null)).CheckAsync("0.5.2", cancellation.Token));
    }

    private static UpdateRelease Release(string version, string channel = "stable", string architecture = "win-x64") =>
        new(version, channel, architecture, new Uri("https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v1.0.0/PocketVaultSetup.exe"),
            1024, new string('0', 64), "Notas sintéticas.");

    private sealed class FakeUpdateFeed(object? response) : IUpdateFeed
    {
        public Task<UpdateRelease?> CheckAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (response is UpdateFeedUnavailableException exception) throw exception;
            return Task.FromResult((UpdateRelease?)response);
        }
    }
}
