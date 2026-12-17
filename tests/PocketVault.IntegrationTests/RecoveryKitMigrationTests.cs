// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Application.Recovery;
using PocketVault.Application.Vaults;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class RecoveryKitMigrationTests : IAsyncLifetime
{
    private static readonly byte[] Password = "synthetic-recovery-migration"u8.ToArray();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PocketVault-recovery-migration", Guid.NewGuid().ToString("N"));
    private string DatabasePath => Path.Combine(_root, "vault.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var vault = new VaultService(new SqliteVaultRepository(DatabasePath), new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        await vault.CreateAsync(Password);
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task MigrationCreatesAndDeeplyValidatesBackupBeforeAtomicCommit()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var vault = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        using var access = await vault.OpenAsync(Password);
        var expected = await repository.ReadAsync();
        var record = new RecoveryKitRecord(1, access.Header.VaultId, access.Header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);
        var replacement = new RecoveryKitReplacement(access.Header with { SchemaVersion = 4 }, record, null);
        var backupDirectory = Path.Combine(_root, "backups");
        var contentRoot = Path.Combine(_root, "documents");
        var crypto = new AesGcmCryptoService();
        var derivation = new Argon2idKeyDerivationService();
        var backup = new SqliteBackupService(DatabasePath, backupDirectory);
        var restore = new VaultRestoreCoordinator(new VaultRestoreService(DatabasePath, contentRoot, backupDirectory, derivation, crypto), backupDirectory);
        var service = new RecoveryKitMigrationService(repository, backup, restore);

        Assert.True(await service.CommitAsync(access, expected, replacement, Password));

        Assert.Equal(4u, (await repository.ReadHeaderAsync()).SchemaVersion);
        Assert.Single(Directory.GetFiles(backupDirectory, "*.pvbak"));
    }

    [Fact]
    public async Task IncompleteBackupPreventsCommitAndLeavesSchemaUntouched()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var vault = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        using var access = await vault.OpenAsync(Password);
        var expected = await repository.ReadAsync();
        var record = new RecoveryKitRecord(1, access.Header.VaultId, access.Header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);
        var replacement = new RecoveryKitReplacement(access.Header with { SchemaVersion = 4 }, record, null);
        var backup = new RecordingBackupService(new RestorePlan(Guid.NewGuid(), access.Header.VaultId, 0, 0, 0, 0,
            [new MissingDocument(Guid.NewGuid(), Guid.NewGuid(), "synthetic.pvdoc", 1)], []));
        var service = new RecoveryKitMigrationService(repository, backup, backup);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.CommitAsync(access, expected, replacement, Password));

        Assert.Equal(["create", "validate"], backup.Events);
        Assert.Equal(1u, (await repository.ReadHeaderAsync()).SchemaVersion);
        Assert.False(await TableExistsAsync("vault_recovery_kit"));
    }

    [Fact]
    public async Task PreKitBackupCannotReplaceAnActiveSchemaFourVault()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var vault = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        using var access = await vault.OpenAsync(Password);
        var backupDirectory = Path.Combine(_root, "backups");
        var backups = new SqliteBackupService(DatabasePath, backupDirectory);
        var oldBackup = await backups.CreateAsync();
        var expected = await repository.ReadAsync();
        var record = new RecoveryKitRecord(1, access.Header.VaultId, access.Header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);
        Assert.True(await repository.TryCommitAsync(expected,
            new RecoveryKitReplacement(access.Header with { SchemaVersion = 4 }, record, null)));

        var restore = new VaultRestoreService(DatabasePath, Path.Combine(_root, "documents"), backupDirectory,
            new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        await Assert.ThrowsAsync<RestoreRefusedException>(() => restore.PrepareAsync(
            Path.Combine(backupDirectory, oldBackup.FileName), Password));

        Assert.Equal(4u, (await repository.ReadHeaderAsync()).SchemaVersion);
        Assert.Equal(record.RecoveryId, (await repository.ReadAsync()).Kit!.RecoveryId);
    }

    private async Task<bool> TableExistsAsync(string name)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await connection.OpenAsync();
        var command = connection.CreateCommand(); command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name;";
        command.Parameters.AddWithValue("$name", name);
        return await command.ExecuteScalarAsync() is not null;
    }

    private sealed class RecordingBackupService(RestorePlan plan) : IPreMigrationBackupService, IVaultRestoreCoordinator
    {
        public List<string> Events { get; } = [];
        public Task<BackupDescriptor> CreateAndValidateAsync(Func<BackupDescriptor, CancellationToken, Task> validateAsync,
            CancellationToken cancellationToken = default) => Create(validateAsync, cancellationToken);

        private async Task<BackupDescriptor> Create(Func<BackupDescriptor, CancellationToken, Task> validateAsync, CancellationToken cancellationToken)
        {
            Events.Add("create");
            var descriptor = new BackupDescriptor("synthetic.pvbak", DateTimeOffset.UtcNow, 1);
            await validateAsync(descriptor, cancellationToken);
            Events.Add("commit");
            return descriptor;
        }

        public Task<IRestorePreparation> PrepareForValidationAsync(string fileName, ReadOnlyMemory<byte> masterPassword,
            VaultAccess liveSession, CancellationToken cancellationToken)
        {
            Events.Add("validate");
            return Task.FromResult<IRestorePreparation>(new Preparation(plan));
        }

        public Task<IRestorePreparation> PrepareAsync(string fileName, string masterPassword, IProgress<RestoreProgress>? progress,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        private sealed class Preparation(RestorePlan plan) : IRestorePreparation
        {
            public RestorePlan Plan => plan;
            public bool CanRecordPartialRestore => false;
            public Task<RestoreOutcome> CompleteAsync(bool allowPartial, CancellationToken cancellationToken) => throw new NotSupportedException();
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
