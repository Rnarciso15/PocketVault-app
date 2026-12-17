// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Backups;

namespace PocketVault.UnitTests;

public sealed class ExternalBackupDestinationStoreTests : IDisposable
{
    private readonly string _root = AppDataVaultPaths.ResolveUnderRoot("tmp", "ExternalBackupDestinationTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExternalBackupDestinationStore_RoundTripsSelectedDirectory()
    {
        var destination = Path.Combine(_root, "drive");
        var path = Path.Combine(_root, "config", "destination.json");
        Directory.CreateDirectory(destination);
        var store = new JsonExternalBackupDestinationStore(path);

        await store.SaveAsync(destination);

        Assert.Equal(Path.GetFullPath(destination), await store.LoadAsync());
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal("destinationDirectory", Assert.Single(document.RootElement.EnumerateObject()).Name);
    }

    [Fact]
    public async Task InvalidDestination_IsNotUsed()
    {
        var store = new JsonExternalBackupDestinationStore(Path.Combine(_root, "config", "destination.json"));
        var missing = Path.Combine(_root, "missing-drive");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => store.SaveAsync(missing));

        Assert.Null(await store.LoadAsync());
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public async Task MissingSelectedDirectoryRemainsSavedForAReconnect()
    {
        var selected = Path.Combine(_root, "removable-drive");
        Directory.CreateDirectory(selected);
        var store = new JsonExternalBackupDestinationStore(Path.Combine(_root, "config", "destination.json"));
        await store.SaveAsync(selected);
        Directory.Delete(selected);

        Assert.Equal(Path.GetFullPath(selected), await store.LoadAsync());
    }

    [Fact]
    public async Task ClearAsyncRemovesOnlyTheDestinationSetting()
    {
        var selected = Path.Combine(_root, "drive");
        var store = new JsonExternalBackupDestinationStore(Path.Combine(_root, "config", "destination.json"));
        Directory.CreateDirectory(selected);
        await store.SaveAsync(selected);

        await store.ClearAsync();

        Assert.Null(await store.LoadAsync());
        Assert.True(Directory.Exists(selected));
    }

    [Fact]
    public void DestinationStore_RejectsPathOutsideAppData()
    {
        Assert.Throws<ArgumentException>(() => new JsonExternalBackupDestinationStore(
            Path.Combine(Path.GetTempPath(), "outside-pocketvault-destination.json")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }
}
