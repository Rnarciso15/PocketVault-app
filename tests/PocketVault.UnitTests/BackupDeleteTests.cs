// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;
using PocketVault.Infrastructure.Backups;

namespace PocketVault.UnitTests;

/// <summary>Apagar backups antigos: só com confirmação, só dentro da pasta de backups e só ficheiros de backup.</summary>
public sealed class BackupDeleteTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ConfirmedDeleteRemovesOnlyThatBackupAndRefreshesTheList()
    {
        var service = new FeaturePresentationTests.TestBackups { Listed = [new("a.pvbak", Now.AddDays(-9), 1), new("b.pvbak-full", Now.AddDays(-2), 1)] };
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        var statuses = new List<string>();
        var page = new BackupsViewModel(service, () => true, () => Task.CompletedTask, dialogs, statuses.Add, now: () => Now);
        await page.RefreshAsync();

        await page.DeleteItemCommand.ExecuteAsync(page.Rows[1]);

        Assert.Equal(["a.pvbak"], service.Deleted);
        Assert.Equal(1, dialogs.Confirmations);
        Assert.StartsWith("Apagar o backup de", dialogs.LastConfirmTitle);
        Assert.Contains("Backup apagado.", statuses);
    }

    [Fact]
    public async Task DecliningTheConfirmationDeletesNothing()
    {
        var service = new FeaturePresentationTests.TestBackups { Listed = [new("a.pvbak", Now.AddDays(-9), 1)] };
        var page = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new FeaturePresentationTests.TestDialogs { Confirm = false }, _ => { }, now: () => Now);
        await page.RefreshAsync();

        await page.DeleteItemCommand.ExecuteAsync(page.Rows[0]);

        Assert.Empty(service.Deleted);
    }

    [Fact]
    public async Task TheServiceDeletesBackupFilesAndRefusesAnythingElse()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVault-del-" + Guid.NewGuid().ToString("N"));
        var backups = Path.Combine(root, "backups"); Directory.CreateDirectory(backups);
        try
        {
            File.WriteAllText(Path.Combine(backups, "x.pvbak"), "synthetic");
            File.WriteAllText(Path.Combine(backups, "y.pvbak-full"), "synthetic");
            File.WriteAllText(Path.Combine(root, "vault.db"), "synthetic");
            File.WriteAllText(Path.Combine(backups, "notes.txt"), "synthetic");
            var service = new SqliteBackupService(Path.Combine(root, "vault.db"), backups);

            await service.DeleteAsync("x.pvbak");
            await service.DeleteAsync("y.pvbak-full");
            Assert.False(File.Exists(Path.Combine(backups, "x.pvbak")));
            Assert.False(File.Exists(Path.Combine(backups, "y.pvbak-full")));

            await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteAsync("notes.txt"));
            await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteAsync(@"..\vault.db"));
            await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteAsync(@"..\vault.pvbak"));
            Assert.True(File.Exists(Path.Combine(root, "vault.db")));
            Assert.True(File.Exists(Path.Combine(backups, "notes.txt")));
        }
        finally { Directory.Delete(root, true); }
    }
}
