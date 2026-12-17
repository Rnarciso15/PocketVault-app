// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;

namespace PocketVault.UnitTests;

public sealed class AppDataVaultPathsTests
{
    [Fact]
    public void ResolveRootWithoutTestOverrideUsesLocalApplicationData()
    {
        var root = AppDataVaultPaths.ResolveRoot(null, @"C:\Temp", @"C:\Users\Synthetic\AppData\Local");

        Assert.Equal(@"C:\Users\Synthetic\AppData\Local\PocketVault", root);
    }

    [Fact]
    public void TestRunIsIsolatedFromTheRealUserProfile()
    {
        var realProfile = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PocketVault"));
        var testProfiles = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVault-TestProfiles"));

        Assert.NotEqual(realProfile, AppDataVaultPaths.Root, StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith(testProfiles + Path.DirectorySeparatorChar, AppDataVaultPaths.Root, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(AppDataVaultPaths.Root, AppDataVaultPaths.DatabasePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveRootAcceptsGuidChildOfTemporaryTestRoot()
    {
        var root = AppDataVaultPaths.ResolveRoot(
            @"C:\Temp\PocketVault-TestProfiles\0123456789abcdef0123456789abcdef",
            @"C:\Temp",
            @"C:\Users\Synthetic\AppData\Local");

        Assert.Equal(@"C:\Temp\PocketVault-TestProfiles\0123456789abcdef0123456789abcdef", root);
    }

    [Theory]
    [InlineData(@"C:\Users\Synthetic\AppData\Local\PocketVault")]
    [InlineData(@"C:\Temp\PocketVault-TestProfiles\not-a-guid")]
    [InlineData(@"C:\Temp\PocketVault-TestProfiles\0123456789abcdef0123456789abcdef\nested")]
    public void ResolveRootRejectsNonRunDirectory(string testRoot)
    {
        Assert.Throws<ArgumentException>(() => AppDataVaultPaths.ResolveRoot(
            testRoot, @"C:\Temp", @"C:\Users\Synthetic\AppData\Local"));
    }

    [Fact]
    public void ResolveRootRejectsRelativeTestRoot()
    {
        Assert.Throws<ArgumentException>(() => AppDataVaultPaths.ResolveRoot(
            @"PocketVault-TestProfiles\0123456789abcdef0123456789abcdef",
            @"C:\Temp",
            @"C:\Users\Synthetic\AppData\Local"));
    }

    [Fact]
    public void ResolveUnderRootRejectsEscapingPersistentPath()
    {
        Assert.Throws<ArgumentException>(() => AppDataVaultPaths.ResolveUnderRoot("..", "outside.json"));
    }

    [Fact]
    public void TestProfilePathRejectsReparsePointInPersistentSubdirectory()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVault-TestProfiles", Guid.NewGuid().ToString("N")));
        var redirectedDirectory = Path.Combine(root, "data");
        var candidate = Path.Combine(redirectedDirectory, "vault.db");

        var containsReparsePoint = AppDataVaultPaths.ContainsReparsePointBetween(
            root,
            candidate,
            path => string.Equals(path, redirectedDirectory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

        Assert.True(containsReparsePoint);
    }
}
