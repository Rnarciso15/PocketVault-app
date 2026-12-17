// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using PocketVault.Core.Security;
using PocketVault.Infrastructure.Security;

namespace PocketVault.UnitTests;

public sealed class JsonSecuritySettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppDataVaultPaths.Root, "tmp", "PocketVaultSettingsTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SavesAndLoadsOnlyValidatedSettings()
    {
        var store = new JsonSecuritySettingsStore(Path.Combine(_directory, "security.json"));
        await store.SaveAsync(new AutoLockSettings(15, true));
        Assert.Equal(new AutoLockSettings(15, true), await store.LoadAsync());
        Assert.DoesNotContain(Directory.EnumerateFiles(_directory), path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MalformedSettingsFailSafeToDefaults()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "security.json"), "not-json");
        var store = new JsonSecuritySettingsStore(Path.Combine(_directory, "security.json"));
        Assert.Equal(new AutoLockSettings(), await store.LoadAsync());
    }

    [Fact]
    public void RejectsSettingsOutsideAppDataRoot() =>
        Assert.Throws<ArgumentException>(() => new JsonSecuritySettingsStore(Path.Combine(Path.GetTempPath(), "outside-pocketvault-settings.json")));

    public void Dispose() { if (Directory.Exists(_directory)) TestDirectory.Delete(_directory); }
}
