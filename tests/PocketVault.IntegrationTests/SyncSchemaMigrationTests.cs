// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SyncSchemaMigrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task MigrationCreatesDurableSyncStateAfterAValidatedBackupAndPreservesTheVault()
    {
        var path = NewPath("vault.db");
        var password = "synthetic sync migration password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            using (var access = await service.OpenAsync(password))
                await service.CreateEntryAsync(access, Entry("antes da migração"));

            var backup = new RecordingBackupService();
            var migration = new SyncSchemaMigrationService(repository, backup);
            var result = await migration.EnsureAsync();

            Assert.True(result.Migrated);
            Assert.NotNull(result.PreMigrationBackup);
            Assert.Equal(1, backup.Creates);
            Assert.True(await repository.HasSyncSchemaAsync());
            Assert.Equal(1L, Scalar(path, "SELECT schema_version FROM vault_header WHERE singleton = 1;"));
            Assert.Equal(1L, Scalar(path, "SELECT COUNT(*) FROM migrations WHERE schema_version = 3;"));
            Assert.Equal(["sync_cursor", "sync_outbox", "sync_tombstones"], Tables(path));

            using var reopened = await service.OpenAsync(password);
            var entries = await service.ReadEntriesAsync(reopened);
            Assert.Single(entries);
            Assert.Equal("antes da migração", entries[0].Name);

            var second = await migration.EnsureAsync();
            Assert.False(second.Migrated);
            Assert.Null(second.PreMigrationBackup);
            Assert.Equal(1, backup.Creates);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task OutboxCursorAndTombstoneRoundTripWithoutPlaintext()
    {
        var path = NewPath("state.db");
        var repository = await MigratedRepositoryAsync(path);
        var operation = new SyncOutboxItem(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            VaultRecordType.Entry, SyncOperationKind.Update, Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            41, 42, [1, 2, 250], Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
            new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));

        await repository.EnqueueSyncIntentAsync(operation);
        var pending = await repository.ReadSyncOutboxAsync();
        var pendingItem = Assert.Single(pending);
        Assert.Equal(operation with { Envelope = null }, pendingItem with { Envelope = null });
        Assert.Equal(operation.Envelope, pendingItem.Envelope);

        await repository.MarkSyncIntentAsync(operation.OperationId, SyncOutboxState.Conflict);
        var conflict = await repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict);
        Assert.Equal(operation.OperationId, Assert.Single(conflict).OperationId);
        Assert.Equal(new SyncConflict(operation.OperationId, VaultRecordType.Entry, SyncOperationKind.Update),
            Assert.Single(await repository.ReadSyncConflictsAsync()));
        await repository.DiscardSyncConflictAsync(operation.OperationId);
        Assert.Empty(await repository.ReadSyncConflictsAsync());
        Assert.Empty(await repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.DiscardSyncConflictAsync(operation.OperationId));

        await repository.SaveSyncCursorAsync(new SyncCursor(77));
        Assert.Equal(77, (await repository.ReadSyncCursorAsync()).StoreVersion);

        var tombstone = new SyncTombstone(VaultRecordType.Note,
            Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"), 88);
        await repository.SaveSyncTombstoneAsync(tombstone);
        Assert.Equal(tombstone, Assert.Single(await repository.ReadSyncTombstonesAsync()));
    }

    [Fact]
    public async Task ReplacingAConflictUpdatesTheProjectionAndOutboxAtomically()
    {
        var repository = await MigratedRepositoryAsync(NewPath("replace-conflict.db"));
        var recordId = Guid.Parse("abababab-abab-abab-abab-abababababab");
        var seed = Intent(VaultRecordType.Entry, SyncOperationKind.Create, recordId, null, 5, [1]);
        await repository.CreateEntryWithSyncIntentAsync(new EncryptedEntry(recordId, 5, [1]), seed);
        await repository.MarkSyncIntentAsync(seed.OperationId, SyncOutboxState.Applied);
        await repository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
            [new SyncRemoteMutation(VaultRecordType.Entry, recordId, 7, [2], false)]));

        var conflict = Intent(VaultRecordType.Entry, SyncOperationKind.Update, recordId, 5, 6, [3]) with
        {
            State = SyncOutboxState.Conflict
        };
        await repository.EnqueueSyncIntentAsync(conflict);
        var replacement = Intent(VaultRecordType.Entry, SyncOperationKind.Update, recordId, 7, 8, [4]);

        var stale = replacement with { ExpectedRevision = 6 };
        Assert.False(await repository.ReplaceSyncConflictAsync(conflict.OperationId, stale));
        Assert.Equal(7, (await repository.ReadEntryAsync(recordId))!.Revision);
        Assert.Equal(conflict.OperationId, Assert.Single(await repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict)).OperationId);
        Assert.Empty(await repository.ReadSyncOutboxAsync());

        Assert.True(await repository.ReplaceSyncConflictAsync(conflict.OperationId, replacement));
        var projection = await repository.ReadEntryAsync(recordId);
        Assert.Equal(8, projection!.Revision);
        Assert.Equal([4], projection.Envelope);
        Assert.Empty(await repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
        var pending = Assert.Single(await repository.ReadSyncOutboxAsync());
        Assert.Equal(replacement with { Envelope = null }, pending with { Envelope = null });
        Assert.Equal(replacement.Envelope, pending.Envelope);
    }

    [Fact]
    public async Task KeepingALocalEntryUpdateReciphersItOverTheRemoteRevision()
    {
        var firstPath = NewPath("keep-local-a.db");
        var secondPath = NewPath("keep-local-b.db");
        var password = "synthetic keep-local conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        byte[]? localEnvelope = null;
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            LoginEntry shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstService.CreateEntryAsync(access, Entry("base comum"));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstService.UpdateEntryAsync(access, shared with { Name = "versão local" });
            using (var access = await secondService.OpenAsync(password))
                await secondService.UpdateEntryAsync(access, shared with { Name = "versão remota" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            localEnvelope = localIntent.Envelope!;
            var remote = (await secondRepository.ReadEntryAsync(shared.Id))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, remote.EntryId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new EntrySyncConflictResolutionService(firstRepository, firstService);
                await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var chosen = await firstService.ReadEntryAsync(reopened, shared.Id);
            Assert.Equal("versão local", chosen!.Name);
            Assert.NotEqual(localIntent.Revision, chosen.Revision);
            Assert.NotEqual(remote.Revision, chosen.Revision);
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Update, pending.OperationKind);
            Assert.Equal(remote.Revision, pending.ExpectedRevision);
            Assert.Equal(chosen.Revision, pending.Revision);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            if (localEnvelope is not null) CryptographicOperations.ZeroMemory(localEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingBothEntryUpdatesCreatesANewIdentityForTheLocalVersion()
    {
        var firstPath = NewPath("keep-both-a.db");
        var secondPath = NewPath("keep-both-b.db");
        var password = "synthetic keep-both conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            LoginEntry shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstService.CreateEntryAsync(access, Entry("base comum"));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstService.UpdateEntryAsync(access, shared with { Name = "versão local" });
            using (var access = await secondService.OpenAsync(password))
                await secondService.UpdateEntryAsync(access, shared with { Name = "versão remota" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await secondRepository.ReadEntryAsync(shared.Id))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, remote.EntryId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new EntrySyncConflictResolutionService(firstRepository, firstService);
                await resolver.KeepBothAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var entries = await firstService.ReadEntriesAsync(reopened);
            Assert.Contains(entries, entry => entry.Id == shared.Id && entry.Name == "versão remota");
            var local = Assert.Single(entries, entry => entry.Name == "versão local");
            Assert.NotEqual(shared.Id, local.Id);
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Create, pending.OperationKind);
            Assert.Equal(local.Id, pending.RecordId);
            Assert.Null(pending.ExpectedRevision);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingBothNoteUpdatesCreatesANewIdentityForTheLocalVersion()
    {
        var firstPath = NewPath("keep-both-note-a.db");
        var secondPath = NewPath("keep-both-note-b.db");
        var password = "synthetic keep-both note conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstNotes = new VaultNoteService(firstRepository, crypto);
            await firstService.CreateAsync(password);
            Note shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstNotes.CreateNoteAsync(access,
                    new Note(Guid.Empty, "base comum", "conteúdo base", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), crypto);
            var secondNotes = new VaultNoteService(secondRepository, crypto);
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstNotes.UpdateNoteAsync(access, shared with { Title = "versão local" });
            using (var access = await secondService.OpenAsync(password))
                await secondNotes.UpdateNoteAsync(access, shared with { Title = "versão remota" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await secondRepository.ReadNoteAsync(shared.Id))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Note, remote.NoteId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new NoteSyncConflictResolutionService(firstRepository, firstNotes);
                await resolver.KeepBothAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var notes = await firstNotes.ReadNotesAsync(reopened);
            Assert.Contains(notes, note => note.Id == shared.Id && note.Title == "versão remota");
            var local = Assert.Single(notes, note => note.Title == "versão local");
            Assert.NotEqual(shared.Id, local.Id);
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Create, pending.OperationKind);
            Assert.Equal(local.Id, pending.RecordId);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingALocalNoteUpdateReciphersItOverTheRemoteRevision()
    {
        var firstPath = NewPath("keep-local-note-a.db");
        var secondPath = NewPath("keep-local-note-b.db");
        var password = "synthetic keep-local note conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstNotes = new VaultNoteService(firstRepository, crypto);
            await firstService.CreateAsync(password);
            Note shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstNotes.CreateNoteAsync(access,
                    new Note(Guid.Empty, "base comum", "conteúdo base", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), crypto);
            var secondNotes = new VaultNoteService(secondRepository, crypto);
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstNotes.UpdateNoteAsync(access, shared with { Title = "versão local" });
            using (var access = await secondService.OpenAsync(password))
                await secondNotes.UpdateNoteAsync(access, shared with { Title = "versão remota" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await secondRepository.ReadNoteAsync(shared.Id))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Note, remote.NoteId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new NoteSyncConflictResolutionService(firstRepository, firstNotes);
                await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var chosen = await firstNotes.ReadNoteAsync(reopened, shared.Id);
            Assert.Equal("versão local", chosen!.Title);
            Assert.NotEqual(localIntent.Revision, chosen.Revision);
            Assert.NotEqual(remote.Revision, chosen.Revision);
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Update, pending.OperationKind);
            Assert.Equal(remote.Revision, pending.ExpectedRevision);
            Assert.Equal(chosen.Revision, pending.Revision);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingALocalDocumentUpdateReciphersMetadataWithoutChangingItsContentIdentity()
    {
        var firstPath = NewPath("keep-local-document-a.db");
        var secondPath = NewPath("keep-local-document-b.db");
        var contentRoot = Path.Combine(_directory, "keep-local-document-content");
        var password = "synthetic keep-local document conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstDocuments = new VaultDocumentService(firstRepository, new DocumentContentStore(contentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstService.CreateAsync(password);
            using (var access = await firstService.OpenAsync(password))
            {
                await DocumentActivationFactory.Create(firstRepository, new Argon2idKeyDerivationService(), crypto,
                    Path.Combine(Path.GetDirectoryName(firstPath)!, "documents"))
                    .ActivateAsync(access, password);
            }

            DocumentMetadata shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstDocuments.ImportAsync(access, new DocumentImportRequest("base.bin", "application/octet-stream"),
                    new MemoryStream([1, 2, 3, 4]), 4);

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), crypto);
            var secondDocuments = new VaultDocumentService(secondRepository, new DocumentContentStore(contentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstDocuments.UpdateAsync(access, shared with { FileName = "local.bin" });
            using (var access = await secondService.OpenAsync(password))
                await secondDocuments.UpdateAsync(access, shared with { FileName = "remote.bin" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await secondRepository.ReadDocumentAsync(shared.DocumentId))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Document, remote.DocumentId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new DocumentSyncConflictResolutionService(firstRepository, firstDocuments);
                await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var chosen = await firstDocuments.ReadAsync(reopened, shared.DocumentId);
            Assert.Equal("local.bin", chosen!.FileName);
            Assert.Equal(shared.ContentId, chosen.ContentId);
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Update, pending.OperationKind);
            Assert.Equal(remote.Revision, pending.ExpectedRevision);
            Assert.Equal(chosen.Revision, pending.Revision);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingALocalDocumentDeletePublishesATombstoneOverTheRemoteRevision()
    {
        var firstPath = NewPath("keep-local-document-delete-a.db");
        var secondPath = NewPath("keep-local-document-delete-b.db");
        var firstContentRoot = Path.Combine(_directory, "keep-local-document-delete-a-content");
        var secondContentRoot = Path.Combine(_directory, "keep-local-document-delete-b-content");
        var password = "synthetic keep-local document delete conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstDocuments = new VaultDocumentService(firstRepository, new DocumentContentStore(firstContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstService.CreateAsync(password);
            using (var access = await firstService.OpenAsync(password))
                await DocumentActivationFactory.Create(firstRepository, new Argon2idKeyDerivationService(), crypto,
                    Path.Combine(Path.GetDirectoryName(firstPath)!, "documents"))
                    .ActivateAsync(access, password);

            DocumentMetadata shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstDocuments.ImportAsync(access, new DocumentImportRequest("base.bin", "application/octet-stream"),
                    new MemoryStream([5, 6, 7, 8]), 4);

            File.Copy(firstPath, secondPath);
            CopyDirectory(firstContentRoot, secondContentRoot);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), crypto);
            var secondDocuments = new VaultDocumentService(secondRepository, new DocumentContentStore(secondContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstDocuments.DeleteAsync(access, shared.DocumentId, shared.Revision);
            using (var access = await secondService.OpenAsync(password))
                await secondDocuments.UpdateAsync(access, shared with { FileName = "remote.bin" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await secondRepository.ReadDocumentAsync(shared.DocumentId))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Document, remote.DocumentId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new DocumentSyncConflictResolutionService(firstRepository, firstDocuments);
                await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            Assert.Null(await firstRepository.ReadDocumentAsync(shared.DocumentId));
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Delete, pending.OperationKind);
            Assert.Equal(remote.Revision, pending.ExpectedRevision);
            Assert.NotEqual(remote.Revision, pending.Revision);
            Assert.True(VaultRecordRevision.IsValid(pending.Revision));
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingALocalDocumentUpdateAfterRemoteDeleteReciphersItUnderANewIdentity()
    {
        var firstPath = NewPath("keep-local-document-recreate-a.db");
        var secondPath = NewPath("keep-local-document-recreate-b.db");
        var firstContentRoot = Path.Combine(_directory, "keep-local-document-recreate-a-content");
        var secondContentRoot = Path.Combine(_directory, "keep-local-document-recreate-b-content");
        var password = "synthetic recreate document conflict password"u8.ToArray();
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstDocuments = new VaultDocumentService(firstRepository, new DocumentContentStore(firstContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstService.CreateAsync(password);
            using (var access = await firstService.OpenAsync(password))
                await DocumentActivationFactory.Create(firstRepository, new Argon2idKeyDerivationService(), crypto,
                    Path.Combine(Path.GetDirectoryName(firstPath)!, "documents"))
                    .ActivateAsync(access, password);

            var plaintext = new byte[] { 3, 1, 4, 1, 5 };
            DocumentMetadata shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstDocuments.ImportAsync(access, new DocumentImportRequest("base.bin", "application/octet-stream"),
                    new MemoryStream(plaintext), plaintext.Length);

            File.Copy(firstPath, secondPath);
            CopyDirectory(firstContentRoot, secondContentRoot);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), crypto);
            var secondDocuments = new VaultDocumentService(secondRepository, new DocumentContentStore(secondContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstDocuments.UpdateAsync(access, shared with { FileName = "local.bin" });
            using (var access = await secondService.OpenAsync(password))
                await secondDocuments.DeleteAsync(access, shared.DocumentId, shared.Revision);

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remoteDelete = Assert.Single(await secondRepository.ReadSyncOutboxAsync());
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Document, shared.DocumentId, remoteDelete.Revision, null, true)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new DocumentSyncConflictResolutionService(firstRepository, firstDocuments);
                await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var chosen = Assert.Single(await firstDocuments.ReadAllAsync(reopened));
            Assert.Equal("local.bin", chosen.FileName);
            Assert.NotEqual(shared.DocumentId, chosen.DocumentId);
            Assert.NotEqual(shared.ContentId, chosen.ContentId);
            using var restored = new MemoryStream();
            await firstDocuments.ReadContentAsync(reopened, chosen, restored);
            Assert.Equal(plaintext, restored.ToArray());
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Create, pending.OperationKind);
            Assert.Equal(chosen.DocumentId, pending.RecordId);
            Assert.Null(pending.ExpectedRevision);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task KeepingBothDocumentUpdatesPreservesTheRemoteAndReciphersTheLocalVersion()
    {
        var firstPath = NewPath("keep-both-document-a.db");
        var secondPath = NewPath("keep-both-document-b.db");
        var firstContentRoot = Path.Combine(_directory, "keep-both-document-a-content");
        var secondContentRoot = Path.Combine(_directory, "keep-both-document-b-content");
        var password = "synthetic keep-both document conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstDocuments = new VaultDocumentService(firstRepository, new DocumentContentStore(firstContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstService.CreateAsync(password);
            using (var access = await firstService.OpenAsync(password))
                await DocumentActivationFactory.Create(firstRepository, new Argon2idKeyDerivationService(), crypto,
                    Path.Combine(Path.GetDirectoryName(firstPath)!, "documents"))
                    .ActivateAsync(access, password);

            var plaintext = new byte[] { 2, 7, 1, 8 };
            DocumentMetadata shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstDocuments.ImportAsync(access, new DocumentImportRequest("base.bin", "application/octet-stream"),
                    new MemoryStream(plaintext), plaintext.Length);

            File.Copy(firstPath, secondPath);
            CopyDirectory(firstContentRoot, secondContentRoot);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), crypto);
            var secondDocuments = new VaultDocumentService(secondRepository, new DocumentContentStore(secondContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstDocuments.UpdateAsync(access, shared with { FileName = "local.bin" });
            using (var access = await secondService.OpenAsync(password))
                await secondDocuments.UpdateAsync(access, shared with { FileName = "remote.bin" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await secondRepository.ReadDocumentAsync(shared.DocumentId))!;
            remoteEnvelope = remote.Envelope;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Document, remote.DocumentId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new DocumentSyncConflictResolutionService(firstRepository, firstDocuments);
                await resolver.KeepBothAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var documents = await firstDocuments.ReadAllAsync(reopened);
            Assert.Contains(documents, document => document.DocumentId == shared.DocumentId && document.FileName == "remote.bin");
            var local = Assert.Single(documents, document => document.FileName == "local.bin");
            Assert.NotEqual(shared.DocumentId, local.DocumentId);
            Assert.NotEqual(shared.ContentId, local.ContentId);
            using var restored = new MemoryStream();
            await firstDocuments.ReadContentAsync(reopened, local, restored);
            Assert.Equal(plaintext, restored.ToArray());
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Create, pending.OperationKind);
            Assert.Equal(local.DocumentId, pending.RecordId);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task KeepingALocalDocumentCreateWithARemoteIdentityCreatesANewDocumentAndContentIdentity()
    {
        var firstPath = NewPath("keep-local-document-create-a.db");
        var secondPath = NewPath("keep-local-document-create-b.db");
        var firstContentRoot = Path.Combine(_directory, "keep-local-document-create-a-content");
        var password = "synthetic document create conflict password"u8.ToArray();
        byte[]? remoteEnvelope = null;
        try
        {
            var crypto = new AesGcmCryptoService();
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), crypto);
            var firstDocuments = new VaultDocumentService(firstRepository, new DocumentContentStore(firstContentRoot, crypto), crypto,
                new FileDocumentExportWriter());
            await firstService.CreateAsync(password);
            using (var access = await firstService.OpenAsync(password))
                await DocumentActivationFactory.Create(firstRepository, new Argon2idKeyDerivationService(), crypto,
                    Path.Combine(Path.GetDirectoryName(firstPath)!, "documents"))
                    .ActivateAsync(access, password);

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            var plaintext = new byte[] { 1, 6, 1, 8 };
            DocumentMetadata local;
            using (var access = await firstService.OpenAsync(password))
                local = await firstDocuments.ImportAsync(access, new DocumentImportRequest("local.bin", "application/octet-stream"),
                    new MemoryStream(plaintext), plaintext.Length);

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var remote = (await firstRepository.ReadDocumentAsync(local.DocumentId))!;
            remoteEnvelope = remote.Envelope.ToArray();
            await secondRepository.CreateDocumentWithSyncIntentAsync(new EncryptedDocument(remote.DocumentId, remote.Revision, remoteEnvelope),
                Intent(VaultRecordType.Document, SyncOperationKind.Create, remote.DocumentId, null, remote.Revision, remoteEnvelope));
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Document, remote.DocumentId, remote.Revision, remoteEnvelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new DocumentSyncConflictResolutionService(firstRepository, firstDocuments);
                await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            using var reopened = await firstService.OpenAsync(password);
            var documents = await firstDocuments.ReadAllAsync(reopened);
            Assert.Contains(documents, document => document.DocumentId == local.DocumentId);
            var recreated = Assert.Single(documents, document => document.DocumentId != local.DocumentId);
            Assert.NotEqual(local.ContentId, recreated.ContentId);
            using var restored = new MemoryStream();
            await firstDocuments.ReadContentAsync(reopened, recreated, restored);
            Assert.Equal(plaintext, restored.ToArray());
            Assert.Empty(await firstRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Create, pending.OperationKind);
            Assert.Equal(recreated.DocumentId, pending.RecordId);
        }
        finally
        {
            if (remoteEnvelope is not null) CryptographicOperations.ZeroMemory(remoteEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task DeleteIntentHasNoEnvelopeAndInvalidIntentNeverReachesSqlite()
    {
        var repository = await MigratedRepositoryAsync(NewPath("validation.db"));
        var delete = new SyncOutboxItem(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            VaultRecordType.Document, SyncOperationKind.Delete, Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            41, 42, null, Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"), DateTimeOffset.UtcNow);
        await repository.EnqueueSyncIntentAsync(delete);
        var stored = Assert.Single(await repository.ReadSyncOutboxAsync());
        Assert.Null(stored.Envelope);

        var invalid = delete with { Envelope = [1] };
        await Assert.ThrowsAsync<ArgumentException>(() => repository.EnqueueSyncIntentAsync(invalid));
    }

    [Fact]
    public async Task EntryCrudCommitsTheCiphertextAndItsIntentTogetherAfterMigration()
    {
        var path = NewPath("entry-crud.db");
        var password = "synthetic entry sync password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            using var access = await service.OpenAsync(password);

            var created = await service.CreateEntryAsync(access, Entry("sync create"));
            Assert.Single(await repository.ReadSyncOutboxAsync());
            Assert.NotNull(await repository.ReadEntryAsync(created.Id));

            var updated = await service.UpdateEntryAsync(access, created with { Name = "sync update" });
            Assert.Equal(2, (await repository.ReadSyncOutboxAsync()).Count);
            Assert.Equal(updated.Revision, (await repository.ReadEntryAsync(created.Id))!.Revision);

            await Assert.ThrowsAsync<VaultConcurrencyException>(() => service.UpdateEntryAsync(access,
                created with { Name = "stale update" }));
            Assert.Equal(2, (await repository.ReadSyncOutboxAsync()).Count);

            await service.DeleteEntryAsync(access, updated.Id, updated.Revision);
            Assert.Equal(3, (await repository.ReadSyncOutboxAsync()).Count);
            Assert.Null(await repository.ReadEntryAsync(updated.Id));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task UnlockRunsTheMigrationOnceAndCreatesTheRequiredBackup()
    {
        var path = NewPath("unlock-migration.db");
        var password = "synthetic unlock migration password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            var backup = new RecordingBackupService();
            await using var sessions = new VaultSessionManager(service,
                new SyncSchemaMigrationService(repository, backup));

            await using (var session = await sessions.UnlockAsync(password))
                Assert.True(session.IsUnlocked);

            Assert.True(await repository.HasSyncSchemaAsync());
            Assert.Equal(1, backup.Creates);
            await using (var session = await sessions.UnlockAsync(password))
                Assert.True(session.IsUnlocked);
            Assert.Equal(1, backup.Creates);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task EmergencyLockRevokesAnAccessWhileUnlockWaitsForTheMigrationBackup()
    {
        var path = NewPath("lock-during-unlock-migration.db");
        var password = "synthetic lock during migration password"u8.ToArray();
        var backup = new BlockingBackupService();
        VaultSessionManager? sessions = null;
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            var capturingService = new CapturingVaultService(service);
            sessions = new VaultSessionManager(capturingService,
                new SyncSchemaMigrationService(repository, backup));

            var unlock = sessions.UnlockAsync(password);
            await backup.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(sessions.Current);

            sessions.RevokeCurrent();
            Assert.True(capturingService.OpenedAccess!.IsRevoked);
            backup.Continue();

            await Assert.ThrowsAsync<VaultLockedException>(() => unlock);
            Assert.Null(sessions.Current);
            Assert.True(await repository.HasSyncSchemaAsync());

            await using var recovered = await sessions.UnlockAsync(password);
            Assert.True(recovered.IsUnlocked);
            Assert.Same(recovered, sessions.Current);
        }
        finally
        {
            backup.Continue();
            if (sessions is not null) await sessions.DisposeAsync();
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task CsvStyleBatchImportWritesOneIntentPerEntryInTheSameBatchTransaction()
    {
        var path = NewPath("batch-import.db");
        var password = "synthetic batch import password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            using var access = await service.OpenAsync(password);

            var count = await service.ImportEntriesAsync(access, Rows(), batchSize: 2, written: null);

            Assert.Equal(3, count);
            var intents = await repository.ReadSyncOutboxAsync();
            Assert.Equal(3, intents.Count);
            Assert.All(intents, intent => Assert.Equal(SyncOperationKind.Create, intent.OperationKind));
            Assert.All(intents, intent => Assert.NotNull(intent.Envelope));
            Assert.Equal(3, (await repository.ReadEntriesAsync()).Count);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task BatchFailureRollsBackBothCiphertextsAndIntents()
    {
        var repository = await MigratedRepositoryAsync(NewPath("batch-rollback.db"));
        var id = Guid.Parse("12121212-1212-1212-1212-121212121212");
        var first = new EncryptedEntry(id, 10, [1, 2]);
        var second = new EncryptedEntry(id, 11, [3, 4]);
        var batch = new[]
        {
            (first, Intent(VaultRecordType.Entry, SyncOperationKind.Create, id, null, first.Revision, first.Envelope)),
            (second, Intent(VaultRecordType.Entry, SyncOperationKind.Create, id, null, second.Revision, second.Envelope))
        };

        await Assert.ThrowsAsync<SqliteException>(() => repository.CreateEntriesWithSyncIntentsAsync(batch));
        Assert.Empty(await repository.ReadEntriesAsync());
        Assert.Empty(await repository.ReadSyncOutboxAsync());
    }

    [Fact]
    public async Task PendingIntentSurvivesAccessRevocationAndRepositoryReopen()
    {
        var path = NewPath("pending-after-lock.db");
        var password = "synthetic pending intent password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            LoginEntry created;
            using (var access = await service.OpenAsync(password))
                created = await service.CreateEntryAsync(access, Entry("fica pendente"));

            var beforeLock = Assert.Single(await repository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOutboxState.Pending, beforeLock.State);

            var reopenedRepository = new SqliteVaultRepository(path);
            var reopenedService = new VaultService(reopenedRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            using var reopenedAccess = await reopenedService.OpenAsync(password);
            var afterReopen = Assert.Single(await reopenedRepository.ReadSyncOutboxAsync());

            Assert.Equal(beforeLock with { Envelope = null }, afterReopen with { Envelope = null });
            Assert.Equal(beforeLock.Envelope, afterReopen.Envelope);
            Assert.NotNull(await reopenedRepository.ReadEntryAsync(created.Id));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task RemoteBatchReplacesCiphertextTracksTombstoneAndAdvancesCursorAtomically()
    {
        var path = NewPath("remote-batch.db");
        var password = "synthetic remote batch password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            LoginEntry local;
            using (var access = await service.OpenAsync(password))
                local = await service.CreateEntryAsync(access, Entry("estado antigo"));
            await repository.MigrateToSyncSchemaAsync();

            await repository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(7,
                [new SyncRemoteMutation(VaultRecordType.Entry, local.Id, 99, [9, 8, 7], false)]));

            var updated = await repository.ReadEntryAsync(local.Id);
            Assert.NotNull(updated);
            Assert.Equal(99, updated!.Revision);
            Assert.Equal([9, 8, 7], updated.Envelope);
            Assert.Equal(7, (await repository.ReadSyncCursorAsync()).StoreVersion);
            Assert.Empty(await repository.ReadSyncTombstonesAsync());

            await repository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(8,
                [new SyncRemoteMutation(VaultRecordType.Entry, local.Id, 100, null, true)]));

            Assert.Null(await repository.ReadEntryAsync(local.Id));
            Assert.Equal(new SyncTombstone(VaultRecordType.Entry, local.Id, 100),
                Assert.Single(await repository.ReadSyncTombstonesAsync()));
            Assert.Equal(8, (await repository.ReadSyncCursorAsync()).StoreVersion);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task RemoteBatchNeverOverwritesAnEntryWithPendingLocalIntent()
    {
        var path = NewPath("remote-pending-conflict.db");
        var password = "synthetic remote pending conflict password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            LoginEntry local;
            using (var access = await service.OpenAsync(password))
                local = await service.CreateEntryAsync(access, Entry("trabalho local"));

            await Assert.ThrowsAsync<SyncLocalConflictException>(() => repository.ApplyRemoteSyncBatchAsync(
                new SyncRemoteApplyBatch(4,
                    [new SyncRemoteMutation(VaultRecordType.Entry, local.Id, 99, [9], false)])));

            Assert.Equal(0, (await repository.ReadSyncCursorAsync()).StoreVersion);
            Assert.Equal(local.Revision, (await repository.ReadEntryAsync(local.Id))!.Revision);
            Assert.Single(await repository.ReadSyncOutboxAsync());
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task RemoteBatchKeepsTheLocalEnvelopeWhenTheIntentIsAlreadyAConflict()
    {
        var path = NewPath("remote-known-conflict.db");
        var password = "synthetic known conflict password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            LoginEntry local;
            using (var access = await service.OpenAsync(password))
                local = await service.CreateEntryAsync(access, Entry("alteração local"));
            var intent = Assert.Single(await repository.ReadSyncOutboxAsync());
            var localEnvelope = intent.Envelope!.ToArray();
            await repository.MarkSyncIntentAsync(intent.OperationId, SyncOutboxState.Conflict);

            await repository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(4,
                [new SyncRemoteMutation(VaultRecordType.Entry, local.Id, 99, [9, 8], false)]));

            var remote = await repository.ReadEntryAsync(local.Id);
            Assert.Equal(99, remote!.Revision);
            Assert.Equal([9, 8], remote.Envelope);
            var conflict = Assert.Single(await repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            Assert.Equal(localEnvelope, conflict.Envelope);
            Assert.Equal(4, (await repository.ReadSyncCursorAsync()).StoreVersion);
            CryptographicOperations.ZeroMemory(localEnvelope);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task TwoOfflineClientsPreserveBothEncryptedUpdatesUntilAnExplicitChoice()
    {
        var firstPath = NewPath("client-a.db");
        var secondPath = NewPath("client-b.db");
        var password = "synthetic two-client conflict password"u8.ToArray();
        byte[]? acceptedEnvelope = null;
        byte[]? conflictingEnvelope = null;
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            LoginEntry shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstService.CreateEntryAsync(access, Entry("base comum"));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstService.UpdateEntryAsync(access, shared with { Name = "alteração do cliente A" });
            using (var access = await secondService.OpenAsync(password))
                await secondService.UpdateEntryAsync(access, shared with { Name = "alteração do cliente B" });

            var accepted = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var conflicting = Assert.Single(await secondRepository.ReadSyncOutboxAsync());
            acceptedEnvelope = accepted.Envelope!;
            conflictingEnvelope = conflicting.Envelope!;

            // A aceitação de A e o 409 de B são resultados do Server simulados por estados duráveis,
            // antes de B aplicar a alteração remota já aceite. Não se escolhe conteúdo neste passo.
            await firstRepository.MarkSyncIntentAsync(accepted.OperationId, SyncOutboxState.Applied);
            await secondRepository.MarkSyncIntentAsync(conflicting.OperationId, SyncOutboxState.Conflict);
            await secondRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, shared.Id, accepted.Revision, acceptedEnvelope, false)]));

            var projection = await secondRepository.ReadEntryAsync(shared.Id);
            Assert.Equal(accepted.Revision, projection!.Revision);
            Assert.Equal(acceptedEnvelope, projection.Envelope);
            var preserved = Assert.Single(await secondRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            Assert.Equal(conflictingEnvelope, preserved.Envelope);
            Assert.Equal(1, (await secondRepository.ReadSyncCursorAsync()).StoreVersion);
        }
        finally
        {
            if (acceptedEnvelope is not null) CryptographicOperations.ZeroMemory(acceptedEnvelope);
            if (conflictingEnvelope is not null) CryptographicOperations.ZeroMemory(conflictingEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task RemoteDeleteKeepsAnOfflineUpdateAsAConflictUntilThePersonChooses()
    {
        var firstPath = NewPath("delete-client-a.db");
        var secondPath = NewPath("delete-client-b.db");
        var password = "synthetic edit-delete conflict password"u8.ToArray();
        byte[]? conflictingEnvelope = null;
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            LoginEntry shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstService.CreateEntryAsync(access, Entry("base comum"));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstService.DeleteEntryAsync(access, shared.Id, shared.Revision);
            using (var access = await secondService.OpenAsync(password))
                await secondService.UpdateEntryAsync(access, shared with { Name = "edição offline B" });

            var acceptedDelete = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var conflictingUpdate = Assert.Single(await secondRepository.ReadSyncOutboxAsync());
            conflictingEnvelope = conflictingUpdate.Envelope!;
            Assert.Equal(SyncOperationKind.Delete, acceptedDelete.OperationKind);
            Assert.Equal(SyncOperationKind.Update, conflictingUpdate.OperationKind);

            await firstRepository.MarkSyncIntentAsync(acceptedDelete.OperationId, SyncOutboxState.Applied);
            await secondRepository.MarkSyncIntentAsync(conflictingUpdate.OperationId, SyncOutboxState.Conflict);
            await secondRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, shared.Id, acceptedDelete.Revision, null, true)]));

            Assert.Null(await secondRepository.ReadEntryAsync(shared.Id));
            Assert.Equal(new SyncTombstone(VaultRecordType.Entry, shared.Id, acceptedDelete.Revision),
                Assert.Single(await secondRepository.ReadSyncTombstonesAsync()));
            var preserved = Assert.Single(await secondRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            Assert.Equal(conflictingEnvelope, preserved.Envelope);
        }
        finally
        {
            if (conflictingEnvelope is not null) CryptographicOperations.ZeroMemory(conflictingEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task RemoteUpdateKeepsAnOfflineDeleteAsAConflictUntilThePersonChooses()
    {
        var firstPath = NewPath("update-client-a.db");
        var secondPath = NewPath("delete-client-b.db");
        var password = "synthetic delete-edit conflict password"u8.ToArray();
        byte[]? acceptedEnvelope = null;
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            LoginEntry shared;
            using (var access = await firstService.OpenAsync(password))
                shared = await firstService.CreateEntryAsync(access, Entry("base comum"));

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstService.UpdateEntryAsync(access, shared with { Name = "edição remota A" });
            using (var access = await secondService.OpenAsync(password))
                await secondService.DeleteEntryAsync(access, shared.Id, shared.Revision);

            var acceptedUpdate = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var conflictingDelete = Assert.Single(await secondRepository.ReadSyncOutboxAsync());
            acceptedEnvelope = acceptedUpdate.Envelope!;
            Assert.Equal(SyncOperationKind.Update, acceptedUpdate.OperationKind);
            Assert.Equal(SyncOperationKind.Delete, conflictingDelete.OperationKind);

            await firstRepository.MarkSyncIntentAsync(acceptedUpdate.OperationId, SyncOutboxState.Applied);
            await secondRepository.MarkSyncIntentAsync(conflictingDelete.OperationId, SyncOutboxState.Conflict);
            await secondRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, shared.Id, acceptedUpdate.Revision, acceptedEnvelope, false)]));

            var projection = await secondRepository.ReadEntryAsync(shared.Id);
            Assert.Equal(acceptedUpdate.Revision, projection!.Revision);
            Assert.Equal(acceptedEnvelope, projection.Envelope);
            var preserved = Assert.Single(await secondRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            Assert.Equal(SyncOperationKind.Delete, preserved.OperationKind);
            Assert.Null(preserved.Envelope);
        }
        finally
        {
            if (acceptedEnvelope is not null) CryptographicOperations.ZeroMemory(acceptedEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task TwoOfflineCreatesWithTheSameIdentityPreserveBothCiphertextsForKeepBoth()
    {
        var firstPath = NewPath("create-client-a.db");
        var secondPath = NewPath("create-client-b.db");
        var password = "synthetic create-create conflict password"u8.ToArray();
        byte[]? acceptedEnvelope = null;
        byte[]? conflictingEnvelope = null;
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            var sharedId = Guid.Parse("11111111-2222-3333-4444-555555555555");
            using (var access = await firstService.OpenAsync(password))
                await firstService.CreateEntryAsync(access, Entry("criação A") with { Id = sharedId });
            using (var access = await secondService.OpenAsync(password))
                await secondService.CreateEntryAsync(access, Entry("criação B") with { Id = sharedId });

            var accepted = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            var conflicting = Assert.Single(await secondRepository.ReadSyncOutboxAsync());
            acceptedEnvelope = accepted.Envelope!;
            conflictingEnvelope = conflicting.Envelope!;
            Assert.Equal(SyncOperationKind.Create, accepted.OperationKind);
            Assert.Equal(SyncOperationKind.Create, conflicting.OperationKind);

            await firstRepository.MarkSyncIntentAsync(accepted.OperationId, SyncOutboxState.Applied);
            await secondRepository.MarkSyncIntentAsync(conflicting.OperationId, SyncOutboxState.Conflict);
            await secondRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, sharedId, accepted.Revision, acceptedEnvelope, false)]));

            var projection = await secondRepository.ReadEntryAsync(sharedId);
            Assert.Equal(accepted.Revision, projection!.Revision);
            Assert.Equal(acceptedEnvelope, projection.Envelope);
            var preserved = Assert.Single(await secondRepository.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
            Assert.Equal(conflictingEnvelope, preserved.Envelope);
        }
        finally
        {
            if (acceptedEnvelope is not null) CryptographicOperations.ZeroMemory(acceptedEnvelope);
            if (conflictingEnvelope is not null) CryptographicOperations.ZeroMemory(conflictingEnvelope);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task MatchingRemoteAndLocalDeletesCompleteTheConflictWithoutChoosingContent()
    {
        var path = NewPath("matching-deletes.db");
        var password = "synthetic matching deletes password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            LoginEntry local;
            using (var access = await service.OpenAsync(password))
            {
                local = await service.CreateEntryAsync(access, Entry("para apagar"));
                var create = Assert.Single(await repository.ReadSyncOutboxAsync());
                await repository.MarkSyncIntentAsync(create.OperationId, SyncOutboxState.Applied);
                await service.DeleteEntryAsync(access, local.Id, local.Revision);
            }
            var delete = Assert.Single(await repository.ReadSyncOutboxAsync());
            Assert.Equal(SyncOperationKind.Delete, delete.OperationKind);
            await repository.MarkSyncIntentAsync(delete.OperationId, SyncOutboxState.Conflict);

            await repository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(4,
                [new SyncRemoteMutation(VaultRecordType.Entry, local.Id, 99, null, true)]));

            Assert.Null(await repository.ReadEntryAsync(local.Id));
            Assert.Contains((await repository.ReadSyncOutboxAsync(SyncOutboxState.Applied)),
                item => item.OperationId == delete.OperationId && item.State == SyncOutboxState.Applied);
            Assert.Empty(await repository.ReadSyncConflictsAsync());
            Assert.Equal(new SyncTombstone(VaultRecordType.Entry, local.Id, 99),
                Assert.Single(await repository.ReadSyncTombstonesAsync()));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task SnapshotRecoveryReplacesTheProjectionAndAppliesItsTailInOneTransaction()
    {
        var path = NewPath("snapshot-recovery.db");
        var password = "synthetic snapshot recovery password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            LoginEntry obsolete;
            using (var access = await service.OpenAsync(password))
                obsolete = await service.CreateEntryAsync(access, Entry("estado antigo"));
            await repository.MigrateToSyncSchemaAsync();

            var currentId = Guid.Parse("aaaaaaaa-1111-1111-1111-111111111111");
            var deletedId = Guid.Parse("bbbbbbbb-2222-2222-2222-222222222222");
            var recovery = new SyncSnapshotRecovery(Guid.Parse("cccccccc-3333-3333-3333-333333333333"), 7,
                [new SyncRemoteMutation(VaultRecordType.Entry, currentId, 80, [8, 0], false),
                 new SyncRemoteMutation(VaultRecordType.Note, deletedId, 81, [8, 1], false)],
                [new SyncRemoteApplyBatch(8, [new SyncRemoteMutation(VaultRecordType.Note, deletedId, 82, null, true)])]);

            await repository.ReplaceWithSyncSnapshotRecoveryAsync(recovery);

            Assert.Null(await repository.ReadEntryAsync(obsolete.Id));
            var current = await repository.ReadEntryAsync(currentId);
            Assert.NotNull(current);
            Assert.Equal(80, current!.Revision);
            Assert.Equal([8, 0], current.Envelope);
            Assert.Null(await repository.ReadNoteAsync(deletedId));
            Assert.Equal(new SyncTombstone(VaultRecordType.Note, deletedId, 82),
                Assert.Single(await repository.ReadSyncTombstonesAsync()));
            Assert.Equal(8, (await repository.ReadSyncCursorAsync()).StoreVersion);
            Assert.Empty(await repository.ReadSyncOutboxAsync());
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task SnapshotRecoveryLeavesTheLocalProjectionUntouchedWhenTheOutboxIsUnresolved()
    {
        var path = NewPath("snapshot-recovery-conflict.db");
        var password = "synthetic snapshot conflict password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            LoginEntry local;
            using (var access = await service.OpenAsync(password))
                local = await service.CreateEntryAsync(access, Entry("não substituir"));
            var recovery = new SyncSnapshotRecovery(Guid.Parse("dddddddd-3333-3333-3333-333333333333"), 7,
                [new SyncRemoteMutation(VaultRecordType.Entry, Guid.NewGuid(), 80, [8], false)], []);

            await Assert.ThrowsAsync<SyncLocalConflictException>(() => repository.ReplaceWithSyncSnapshotRecoveryAsync(recovery));

            Assert.Equal(local.Revision, (await repository.ReadEntryAsync(local.Id))!.Revision);
            Assert.Equal(0, (await repository.ReadSyncCursorAsync()).StoreVersion);
            Assert.Single(await repository.ReadSyncOutboxAsync());
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task RemoteApplyUsesTheSessionGateAndRejectsWorkAfterLock()
    {
        var path = NewPath("remote-session-gate.db");
        var password = "synthetic remote session password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var vaults = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await vaults.CreateAsync(password);
            await repository.MigrateToSyncSchemaAsync();
            await using var sessions = new VaultSessionManager(vaults);
            var session = await sessions.UnlockAsync(password);
            await sessions.LockAsync();
            var remote = new SyncRemoteApplyService(repository);

            await Assert.ThrowsAsync<VaultLockedException>(() => remote.ApplyAsync(session,
                new SyncRemoteApplyBatch(1,
                    [new SyncRemoteMutation(VaultRecordType.Entry, Guid.NewGuid(), 7, [1], false)])));

            Assert.Equal(0, (await repository.ReadSyncCursorAsync()).StoreVersion);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task NoteAndDocumentRepositoryWritesShareTheSameAtomicBoundary()
    {
        var path = NewPath("other-records.db");
        var password = "synthetic note document password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);
            var activation = DocumentActivationFactory.Create(repository, new Argon2idKeyDerivationService(),
                new AesGcmCryptoService(), Path.Combine(Path.GetDirectoryName(path)!, "documents"));
            await activation.ActivateAsync(access, password);
            await repository.MigrateToSyncSchemaAsync();

            var noteId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
            var note = new EncryptedNote(noteId, 11, [1, 2]);
            await repository.CreateNoteWithSyncIntentAsync(note, Intent(VaultRecordType.Note,
                SyncOperationKind.Create, noteId, null, 11, note.Envelope));

            var documentId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
            var document = new EncryptedDocument(documentId, 12, [3, 4]);
            await repository.CreateDocumentWithSyncIntentAsync(document, Intent(VaultRecordType.Document,
                SyncOperationKind.Create, documentId, null, 12, document.Envelope));

            Assert.Equal(2, (await repository.ReadSyncOutboxAsync()).Count);
            Assert.NotNull(await repository.ReadNoteAsync(noteId));
            Assert.NotNull(await repository.ReadDocumentAsync(documentId));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    private async Task<SqliteVaultRepository> MigratedRepositoryAsync(string path)
    {
        var repository = new SqliteVaultRepository(path);
        var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        await service.CreateAsync("synthetic password"u8.ToArray());
        await repository.MigrateToSyncSchemaAsync();
        return repository;
    }

    private string NewPath(string fileName)
    {
        Directory.CreateDirectory(_directory);
        return Path.Combine(_directory, fileName);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)));
    }

    private static long Scalar(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static IReadOnlyList<string> Tables(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'sync_%' ORDER BY name;";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    private static LoginEntry Entry(string name) =>
        new(Guid.Empty, name, "synthetic@example.test", "synthetic-password", "https://example.test", "Synthetic notes", null, [], false, 0);

    private static async IAsyncEnumerable<LoginEntry> Rows()
    {
        yield return Entry("batch one");
        await Task.Yield();
        yield return Entry("batch two");
        await Task.Yield();
        yield return Entry("batch three");
    }

    private static SyncOutboxItem Intent(VaultRecordType type, SyncOperationKind kind, Guid recordId,
        long? expected, long revision, byte[]? envelope) =>
        new(NewId(), type, kind, recordId, expected, revision, envelope, NewId(), DateTimeOffset.UtcNow);

    private static Guid NewId() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }

    private sealed class RecordingBackupService : IBackupService
    {
        public int Creates { get; private set; }

        public Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BackupDescriptor>>([]);

        public Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default)
        {
            Creates++;
            return Task.FromResult(new BackupDescriptor("synthetic-pre-sync.pvbak", DateTimeOffset.UtcNow, 1));
        }

        public Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class BlockingBackupService : IBackupService
    {
        private readonly TaskCompletionSource _continue = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BackupDescriptor>>([]);

        public async Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            await _continue.Task.WaitAsync(cancellationToken);
            return new BackupDescriptor("synthetic-blocked-pre-sync.pvbak", DateTimeOffset.UtcNow, 1);
        }

        public void Continue() => _continue.TrySetResult();

        public Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class CapturingVaultService(IVaultService inner) : IVaultService
    {
        public VaultAccess? OpenedAccess { get; private set; }

        public Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) =>
            inner.CreateAsync(masterPassword, cancellationToken);

        public async Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default) =>
            OpenedAccess = await inner.OpenAsync(masterPassword, cancellationToken);

        public Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword,
            ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default) =>
            inner.ChangeMasterPasswordAsync(access, currentMasterPassword, newMasterPassword, cancellationToken);

        public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default) =>
            inner.ReadEntriesAsync(access, cancellationToken);

        public Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default) =>
            inner.ReadEntryAsync(access, entryId, cancellationToken);

        public Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) =>
            inner.CreateEntryAsync(access, entry, cancellationToken);

        public Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize,
            IProgress<int>? written, CancellationToken cancellationToken = default) =>
            inner.ImportEntriesAsync(access, entries, batchSize, written, cancellationToken);

        public Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default) =>
            inner.UpdateEntryAsync(access, entry, cancellationToken);

        public Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision,
            CancellationToken cancellationToken = default) =>
            inner.DeleteEntryAsync(access, entryId, expectedRevision, cancellationToken);
    }
}
