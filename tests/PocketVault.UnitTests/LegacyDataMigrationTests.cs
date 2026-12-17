// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Storage;

namespace PocketVault.UnitTests;

/// <summary>Migração MSI/Inno → pacote MSIX: cópia verificada, nunca altera a origem. Dados sintéticos em pastas temporárias.</summary>
public sealed class LegacyDataMigrationTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "pv-mig-" + Guid.NewGuid().ToString("N"));
    private string Legacy => Path.Combine(_base, "legacy");
    private string Target => Path.Combine(_base, "profile", "PocketVault");

    public void Dispose() { try { Directory.Delete(_base, true); } catch (IOException) { } }

    private void SeedLegacy()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "data", "documents"));
        Directory.CreateDirectory(Path.Combine(Legacy, "data", ".open"));
        Directory.CreateDirectory(Path.Combine(Legacy, "backups"));
        Directory.CreateDirectory(Path.Combine(Legacy, "logs"));
        File.WriteAllBytes(Path.Combine(Legacy, "data", "vault.db"), RandomNumberGenerator.GetBytes(4096));
        File.WriteAllBytes(Path.Combine(Legacy, "data", "vault.db-wal"), RandomNumberGenerator.GetBytes(512));
        File.WriteAllBytes(Path.Combine(Legacy, "data", "documents", "a.bin"), RandomNumberGenerator.GetBytes(100));
        File.WriteAllBytes(Path.Combine(Legacy, "data", ".open", "plain.txt"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(Legacy, "backups", "b.pvbak"), RandomNumberGenerator.GetBytes(64));
        File.WriteAllText(Path.Combine(Legacy, "logs", "x.log"), "log");
    }

    private static Dictionary<string, string> Snapshot(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(root, f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

    [Fact]
    public async Task CopiesVerifiedAndLeavesSourceUntouched()
    {
        SeedLegacy();
        var before = Snapshot(Legacy);
        var result = await LegacyDataMigration.RunAsync(Legacy, Target, () => LegacyMigrationChoice.Copy);
        Assert.Equal(LegacyMigrationOutcome.Copied, result.Outcome);
        Assert.Equal(before, Snapshot(Legacy));
        var copied = Snapshot(Target);
        Assert.Equal(before["data\\vault.db"], copied["data\\vault.db"]);
        Assert.Equal(before["data\\vault.db-wal"], copied["data\\vault.db-wal"]);
        Assert.Equal(before["backups\\b.pvbak"], copied["backups\\b.pvbak"]);
        Assert.DoesNotContain(copied.Keys, k => k.StartsWith("data\\.open") || k.StartsWith("logs"));
        Assert.Contains(LegacyDataMigration.MarkerFileName, copied.Keys);
        Assert.Empty(Directory.EnumerateDirectories(Path.GetDirectoryName(Target)!, "PocketVault.migrating-*"));
    }

    [Fact]
    public async Task NothingToDoWithoutLegacyVaultOrWhenCurrentVaultExists()
    {
        Assert.Equal(LegacyMigrationOutcome.NotNeeded, (await LegacyDataMigration.RunAsync(Legacy, Target, () => throw new InvalidOperationException())).Outcome);
        SeedLegacy();
        Directory.CreateDirectory(Path.Combine(Target, "data"));
        File.WriteAllBytes(Path.Combine(Target, "data", "vault.db"), [9]);
        Assert.Equal(LegacyMigrationOutcome.NotNeeded, (await LegacyDataMigration.RunAsync(Legacy, Target, () => throw new InvalidOperationException())).Outcome);
        Assert.Equal([9], File.ReadAllBytes(Path.Combine(Target, "data", "vault.db")));
    }

    [Fact]
    public async Task ExitCreatesNothing()
    {
        SeedLegacy();
        var result = await LegacyDataMigration.RunAsync(Legacy, Target, () => LegacyMigrationChoice.Exit);
        Assert.Equal(LegacyMigrationOutcome.ExitRequested, result.Outcome);
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public async Task StartEmptyRecordsDecisionAndKeepsLegacy()
    {
        SeedLegacy();
        var before = Snapshot(Legacy);
        var result = await LegacyDataMigration.RunAsync(Legacy, Target, () => LegacyMigrationChoice.StartEmpty);
        Assert.Equal(LegacyMigrationOutcome.StartedEmpty, result.Outcome);
        Assert.Equal(before, Snapshot(Legacy));
        Assert.False(File.Exists(Path.Combine(Target, "data", "vault.db")));
        // Decisão registada: não volta a perguntar nem a copiar por cima.
        Assert.Equal(LegacyMigrationOutcome.NotNeeded, (await LegacyDataMigration.RunAsync(Legacy, Target, () => throw new InvalidOperationException())).Outcome);
    }

    [Fact]
    public async Task NonEmptyTargetIsNeverReplaced()
    {
        SeedLegacy();
        Directory.CreateDirectory(Target);
        File.WriteAllBytes(Path.Combine(Target, "other.txt"), [1]);
        var result = await LegacyDataMigration.RunAsync(Legacy, Target, () => LegacyMigrationChoice.Copy);
        Assert.Equal(LegacyMigrationOutcome.Failed, result.Outcome);
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(Target, "other.txt")));
        Assert.Empty(Directory.EnumerateDirectories(Path.GetDirectoryName(Target)!, "PocketVault.migrating-*"));
        Assert.True(File.Exists(Path.Combine(Legacy, "data", "vault.db")));
    }

    [Fact]
    public void PackagedRootIsUnderTheProfileAndOnlyForRealProfiles()
    {
        var root = AppDataVaultPaths.ResolvePackagedRoot(@"C:\Users\Synthetic");
        Assert.Equal(@"C:\Users\Synthetic\PocketVault", root);
        Assert.Equal(root, AppDataVaultPaths.ResolveRoot(null, @"C:\Temp", @"C:\Users\Synthetic\AppData\Local", root));
        Assert.Equal(@"C:\Users\Synthetic\AppData\Local\PocketVault", AppDataVaultPaths.ResolveRoot(null, @"C:\Temp", @"C:\Users\Synthetic\AppData\Local"));
    }
}
