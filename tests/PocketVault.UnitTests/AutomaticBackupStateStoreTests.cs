// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Application.Backups;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Backups;

namespace PocketVault.UnitTests;

public sealed class AutomaticBackupStateStoreTests : IDisposable
{
    private readonly string _root = AppDataVaultPaths.ResolveUnderRoot("tmp", "AutomaticBackupStateTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AutomaticBackupState_RoundTripsUnderAppDataWithoutSecrets()
    {
        var path = Path.Combine(_root, "config", "automatic-backup.json");
        var store = new JsonAutomaticBackupStateStore(path);
        var expected = new AutomaticBackupState(true, DateTimeOffset.Parse("2026-11-15T10:15:00Z"),
            DateTimeOffset.Parse("2026-11-15T10:10:00Z"));

        await store.SaveAsync(expected);
        var actual = await store.LoadAsync();

        Assert.Equal(expected, actual);
        Assert.StartsWith(AppDataVaultPaths.Root, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal(new[] { "FirstPendingUtc", "HasPendingBackup", "RunAfterUtc" }, json.RootElement.EnumerateObject()
            .Select(property => property.Name).OrderBy(name => name).ToArray());
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public async Task CorruptState_RestoresAsPendingForRetry()
    {
        var path = Path.Combine(_root, "config", "automatic-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "not-json");

        var state = await new JsonAutomaticBackupStateStore(path).LoadAsync();

        Assert.True(state.HasPendingBackup);
        Assert.Equal(DateTimeOffset.MinValue, state.RunAfterUtc);
    }

    [Fact]
    public void StateStore_RejectsPathOutsideAppData()
    {
        Assert.Throws<ArgumentException>(() => new JsonAutomaticBackupStateStore(
            Path.Combine(Path.GetTempPath(), "outside-pocketvault-backup-state.json")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }
}
