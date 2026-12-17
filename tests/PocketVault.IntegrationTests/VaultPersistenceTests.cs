// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

public sealed class VaultPersistenceTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreateOpenAndCrudRoundTripWithOptimisticConcurrency()
    {
        var (repository, service) = CreateVault("vault.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await service.CreateAsync(password);
            var originalHeader = await repository.ReadHeaderAsync();
            await repository.UpdateHeaderAsync(originalHeader);
            Assert.Equal(originalHeader.WrappedVaultKey, (await repository.ReadHeaderAsync()).WrappedVaultKey);
            using var access = await service.OpenAsync(password);
            var created = await service.CreateEntryAsync(access, Entry());
            var read = await service.ReadEntryAsync(access, created.Id);
            Assert.NotNull(read);
            Assert.Equal(created.Password, read.Password);
            var updated = await service.UpdateEntryAsync(access, read with { Name = "Synthetic changed" });
            await Assert.ThrowsAsync<VaultConcurrencyException>(() => service.UpdateEntryAsync(access, read with { Name = "Stale" }));
            await service.DeleteEntryAsync(access, updated.Id, updated.Revision);
            Assert.Empty(await service.ReadEntriesAsync(access));
            Assert.NotEmpty((await repository.ReadHeaderAsync()).WrappedVaultKey);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ConflictingEntryBatchRollsBackEarlierUpdatesAndSyncIntents()
    {
        var (repository, service) = CreateVault("folder-rename-atomicity.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await service.CreateAsync(password);
            Assert.True(await repository.MigrateToSyncSchemaAsync());
            using var access = await service.OpenAsync(password);
            var first = await service.CreateEntryAsync(access, Entry() with { Name = "Synthetic first", Category = "Trabalho" });
            var second = await service.CreateEntryAsync(access, Entry() with { Name = "Synthetic second", Category = "Trabalho" });

            // Simulate another valid writer advancing the second entry after the rename read its snapshot.
            var concurrent = await service.UpdateEntryAsync(access, second with { Name = "Concurrent synthetic edit" });
            var outboxBefore = await repository.ReadSyncOutboxAsync();

            await Assert.ThrowsAsync<VaultConcurrencyException>(() => service.UpdateEntriesAsync(access,
                [first with { Category = "Escritório" }, second with { Category = "Escritório" }]));

            var firstAfter = Assert.IsType<LoginEntry>(await service.ReadEntryAsync(access, first.Id));
            var secondAfter = Assert.IsType<LoginEntry>(await service.ReadEntryAsync(access, second.Id));
            Assert.Equal("Trabalho", firstAfter.Category);
            Assert.Equal(first.Revision, firstAfter.Revision);
            Assert.Equal("Concurrent synthetic edit", secondAfter.Name);
            Assert.Equal(concurrent.Revision, secondAfter.Revision);
            Assert.Equal("Trabalho", secondAfter.Category);
            var outboxAfter = await repository.ReadSyncOutboxAsync();
            Assert.Equal(outboxBefore.Select(item => item.OperationId).Order(), outboxAfter.Select(item => item.OperationId).Order());
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task WrongPasswordAndTransplantedEntriesAreRejected()
    {
        var passwordA = "synthetic password A"u8.ToArray();
        var passwordB = "synthetic password B"u8.ToArray();
        try
        {
            var (repositoryA, serviceA) = CreateVault("a.db");
            var (repositoryB, serviceB) = CreateVault("b.db");
            await serviceA.CreateAsync(passwordA);
            await serviceB.CreateAsync(passwordB);
            await Assert.ThrowsAsync<VaultAuthenticationException>(() => serviceA.OpenAsync(passwordB));
            using var accessA = await serviceA.OpenAsync(passwordA);
            using var accessB = await serviceB.OpenAsync(passwordB);
            var entry = await serviceA.CreateEntryAsync(accessA, Entry());
            var encrypted = await repositoryA.ReadEntryAsync(entry.Id);
            await repositoryB.CreateEntryAsync(encrypted!);
            await Assert.ThrowsAsync<VaultFormatException>(() => serviceB.ReadEntryAsync(accessB, entry.Id));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordA);
            CryptographicOperations.ZeroMemory(passwordB);
        }
    }

    [Fact]
    public async Task SwappedEntryEnvelopesAreRejected()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("swap.db");
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            var first = await service.CreateEntryAsync(access, Entry());
            var second = await service.CreateEntryAsync(access, Entry());
            var secondBlob = await repository.ReadEntryAsync(second.Id);
            Assert.NotNull(secondBlob);
            Assert.True(await repository.UpdateEntryAsync(new EncryptedEntry(first.Id, second.Revision, secondBlob.Envelope), first.Revision));
            await Assert.ThrowsAsync<VaultFormatException>(() => service.ReadEntryAsync(access, first.Id));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task BackupRestoreRequiresConfirmationAndRestoresAValidatedSnapshot()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("backup.db");
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            await service.CreateEntryAsync(access, Entry());
            var backups = new SqliteBackupService(repository.DatabasePath, Path.Combine(_directory, "backups"));
            var backup = await backups.CreateAsync();
            await service.CreateEntryAsync(access, Entry());
            await Assert.ThrowsAsync<InvalidOperationException>(() => backups.RestoreAsync(backup.FileName, confirmed: false));
            await backups.RestoreAsync(backup.FileName, confirmed: true);
            Assert.Single(await service.ReadEntriesAsync(access));
            var backupDirectory = Path.Combine(_directory, "backups");
            Assert.DoesNotContain(Directory.EnumerateFiles(backupDirectory), path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(await backups.ListAsync(), item => item.FileName.StartsWith("pre-restore-", StringComparison.Ordinal));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task CancellingDuringLegacyRestoreCopyRemovesThePartialReplacement()
    {
        var (repository, service) = CreateVault("cancelled-restore-copy.db");
        var password = "synthetic restore-copy password"u8.ToArray();
        try
        {
            await service.CreateAsync(password);
            var backupDirectory = Path.Combine(_directory, "cancelled-restore-copy-backups");
            var backups = new SqliteBackupService(repository.DatabasePath, backupDirectory);
            var backup = await backups.CreateAsync();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backups.RestoreAsync(
                backup.FileName, confirmed: true, cancellation.Token));

            Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(repository.DatabasePath)!, ".cancelled-restore-copy.db.restore-*.tmp"));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task PreRestoreSnapshotCanRecoverTheStateThatWasReplaced()
    {
        var password = "synthetic pre-restore password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("pre-restore-recovery.db");
            await service.CreateAsync(password);
            using (var access = await service.OpenAsync(password))
            {
                await service.CreateEntryAsync(access, Entry());
                var backups = new SqliteBackupService(repository.DatabasePath, Path.Combine(_directory, "pre-restore-recovery"));
                var restorePoint = await backups.CreateAsync();
                await service.CreateEntryAsync(access, Entry());

                await backups.RestoreAsync(restorePoint.FileName, confirmed: true);
                Assert.Single(await service.ReadEntriesAsync(access));

                var preRestore = Assert.Single(await backups.ListAsync(), item => SqliteBackupService.IsPreRestore(item.FileName));
                await backups.RestoreAsync(preRestore.FileName, confirmed: true);
            }

            using var recovered = await service.OpenAsync(password);
            Assert.Equal(2, (await service.ReadEntriesAsync(recovered)).Count);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task MissingBackupIsRejectedWithoutChangingTheVault()
    {
        var password = "synthetic missing-backup password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("missing-backup.db");
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            var entry = await service.CreateEntryAsync(access, Entry());
            var backupDirectory = Path.Combine(_directory, "missing-backups");
            var backups = new SqliteBackupService(repository.DatabasePath, backupDirectory);

            await Assert.ThrowsAsync<FileNotFoundException>(() => backups.RestoreAsync("absent.pvbak", confirmed: true));

            Assert.Equal(entry.Password, (await service.ReadEntryAsync(access, entry.Id))!.Password);
            Assert.False(Directory.Exists(backupDirectory));
            Assert.DoesNotContain(Directory.EnumerateFiles(Path.GetDirectoryName(repository.DatabasePath)!), path => Path.GetFileName(path).Contains("restore-", StringComparison.Ordinal));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ChangingMasterPasswordRewrapsTheExistingVaultKey()
    {
        var oldPassword = "synthetic old master password"u8.ToArray();
        var newPassword = "synthetic new master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("change-master.db");
            await service.CreateAsync(oldPassword);
            using (var access = await service.OpenAsync(oldPassword))
            {
                var created = await service.CreateEntryAsync(access, Entry());
                await service.ChangeMasterPasswordAsync(access, oldPassword, newPassword);
                Assert.Equal(created.Password, (await service.ReadEntryAsync(access, created.Id))!.Password);
                Assert.Equal((await repository.ReadHeaderAsync()).Salt, access.Header.Salt);
            }
            await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.OpenAsync(oldPassword));
            using var reopened = await service.OpenAsync(newPassword);
            Assert.Single(await service.ReadEntriesAsync(reopened));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(oldPassword);
            CryptographicOperations.ZeroMemory(newPassword);
        }
    }

    [Fact]
    public async Task WrongCurrentMasterPasswordDoesNotChangeTheVaultHeader()
    {
        var currentPassword = "synthetic current master password"u8.ToArray();
        var wrongPassword = "synthetic wrong master password"u8.ToArray();
        var candidatePassword = "synthetic candidate master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("reject-wrong-current-master.db");
            await service.CreateAsync(currentPassword);
            var before = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(currentPassword);

            await Assert.ThrowsAsync<VaultAuthenticationException>(() =>
                service.ChangeMasterPasswordAsync(access, wrongPassword, candidatePassword));

            var after = await repository.ReadHeaderAsync();
            Assert.Equal(before.FormatVersion, after.FormatVersion);
            Assert.Equal(before.SchemaVersion, after.SchemaVersion);
            Assert.Equal(before.VaultId, after.VaultId);
            Assert.Equal(before.KdfAlgorithm, after.KdfAlgorithm);
            Assert.Equal(before.KdfParameters, after.KdfParameters);
            Assert.Equal(before.VaultKeyId, after.VaultKeyId);
            Assert.Equal(before.Salt, after.Salt);
            Assert.Equal(before.WrappedVaultKey, after.WrappedVaultKey);
            using var reopened = await service.OpenAsync(currentPassword);
            await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.OpenAsync(candidatePassword));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(currentPassword);
            CryptographicOperations.ZeroMemory(wrongPassword);
            CryptographicOperations.ZeroMemory(candidatePassword);
        }
    }

    [Fact]
    public async Task BackupRetentionKeepsRecentDailyAndWeeklyRecoveryPoints()
    {
        var password = "synthetic retention password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("retention.db");
            await service.CreateAsync(password);
            var directory = Path.Combine(_directory, "retention-backups");
            var backups = new SqliteBackupService(repository.DatabasePath, directory);
            var first = await backups.CreateAsync();
            var source = Path.Combine(directory, first.FileName);
            for (var day = 1; day <= 20; day++)
            {
                var copy = Path.Combine(directory, $"backup-synthetic-{day:D2}.pvbak");
                File.Copy(source, copy);
                File.SetCreationTimeUtc(copy, DateTime.UtcNow.AddDays(-day));
            }
            await backups.CreateAsync();
            var retained = await backups.ListAsync();
            Assert.True(retained.Count <= 15, "Retention must not keep every historical snapshot.");
            Assert.Contains(retained, backup => backup.FileName == first.FileName);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task CorruptBackupIsRejectedWithoutReplacingTheVault()
    {
        var password = "synthetic corrupt-backup password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("corrupt-backup.db");
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            var entry = await service.CreateEntryAsync(access, Entry());
            var directory = Path.Combine(_directory, "corrupt-backups");
            Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(Path.Combine(directory, "corrupt.pvbak"), [0x50, 0x56, 0x4C, 0x54]);
            var backups = new SqliteBackupService(repository.DatabasePath, directory);
            await Assert.ThrowsAsync<InvalidDataException>(() => backups.RestoreAsync("corrupt.pvbak", confirmed: true));
            Assert.Equal(entry.Password, (await service.ReadEntryAsync(access, entry.Id))!.Password);
            Assert.DoesNotContain(Directory.EnumerateFiles(directory), path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private (SqliteVaultRepository Repository, VaultService Service) CreateVault(string name)
    {
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(Path.Combine(_directory, name));
        return (repository, new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService()));
    }

    private static LoginEntry Entry() => new(Guid.Empty, "Synthetic entry", "synthetic@example.test", "synthetic-password", "https://example.test", "Synthetic notes", null, [], false, 0);

    public void Dispose()
    {
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
