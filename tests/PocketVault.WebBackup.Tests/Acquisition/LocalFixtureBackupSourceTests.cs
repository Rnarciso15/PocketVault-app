// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Acquisition;

namespace PocketVault.WebBackup.Tests.Acquisition;

public sealed class LocalFixtureBackupSourceTests
{
    [Fact]
    public async Task Lists_and_downloads_synthetic_files_with_hashes()
    {
        using var fixture = new Fixture();
        var source = new LocalFixtureBackupSource(fixture.SourceRoot);
        var items = await source.ListAsync(CancellationToken.None);
        var item = Assert.Single(items);
        var destination = Path.Combine(fixture.StagingRoot, "download", "fixture.bak");

        var acquired = await source.DownloadAsync(item, destination, CancellationToken.None);

        Assert.Equal(item.Length, acquired.Length);
        Assert.Equal(item.Sha256, acquired.Sha256);
        Assert.False(acquired.WasAlreadyPresent);
        Assert.Equal("synthetic backup", await File.ReadAllTextAsync(destination));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(destination)!, "*.part"));
    }

    [Fact]
    public async Task Reuses_identical_existing_file_without_downloading_again()
    {
        using var fixture = new Fixture();
        var source = new LocalFixtureBackupSource(fixture.SourceRoot);
        var item = Assert.Single(await source.ListAsync(CancellationToken.None));
        var destination = Path.Combine(fixture.StagingRoot, "fixture.bak");
        var first = await source.DownloadAsync(item, destination, CancellationToken.None);

        var repeated = await source.DownloadAsync(item, destination, CancellationToken.None);

        Assert.False(first.WasAlreadyPresent);
        Assert.True(repeated.WasAlreadyPresent);
        Assert.Equal(first.Sha256, repeated.Sha256);
    }

    [Fact]
    public async Task Cancellation_does_not_promote_a_partial_file()
    {
        using var fixture = new Fixture();
        var source = new LocalFixtureBackupSource(fixture.SourceRoot);
        var item = Assert.Single(await source.ListAsync(CancellationToken.None));
        var destination = Path.Combine(fixture.StagingRoot, "cancelled.bak");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.DownloadAsync(item, destination, cancellation.Token));

        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(fixture.StagingRoot, "*.part", SearchOption.AllDirectories));
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "pv-source-test-" + Guid.NewGuid().ToString("N"));
        public string SourceRoot => Path.Combine(Root, "remote");
        public string StagingRoot => Path.Combine(Root, "stage");

        public Fixture()
        {
            Directory.CreateDirectory(SourceRoot);
            Directory.CreateDirectory(StagingRoot);
            File.WriteAllText(Path.Combine(SourceRoot, "fixture.bak"), "synthetic backup");
        }

        public void Dispose()
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }
    }
}
