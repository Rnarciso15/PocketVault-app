// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.ExceptionServices;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository
{
    private const int SyncMigrationVersion = 3;
    private const int MaximumSyncEntryEnvelopeBytes = 1024 * 1024 + 128;
    private const int MaximumSyncNoteEnvelopeBytes = 512 * 1024 + 128;
    private const int MaximumSyncDocumentEnvelopeBytes = 64 * 1024 + 128;

    public async Task<bool> HasSyncSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        return await HasSyncSchemaAsync(connection, null, cancellationToken);
    }

    public async Task<bool> MigrateToSyncSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();

        using var header = connection.CreateCommand(); header.Transaction = transaction;
        header.CommandText = "SELECT schema_version FROM vault_header WHERE singleton=1;";
        if (await header.ExecuteScalarAsync(cancellationToken) is long schema
            && schema == VaultHeaderContextCodec.RecoveryKitSchemaVersion)
            throw new VaultFormatException("A sincronização deste schema requer o contrato Web do kit de recuperação.");

        if (await HasSyncSchemaAsync(connection, transaction, cancellationToken))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return false;
        }

        await EnsureSchemaTableAsync<SqliteSyncOutboxRow>(connection, transaction, CancellationToken.None);
        await EnsureSchemaTableAsync<SqliteSyncCursorRow>(connection, transaction, CancellationToken.None);
        await EnsureSchemaTableAsync<SqliteSyncTombstoneRow>(connection, transaction, CancellationToken.None);
        await EnsureSchemaTableAsync<SqliteVaultMigrationRow>(connection, transaction, CancellationToken.None);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO migrations (schema_version, applied_utc) VALUES ($schema, $applied);
            INSERT OR IGNORE INTO sync_cursor (singleton, store_version) VALUES (1, 0);
            """;
        command.Parameters.AddWithValue("$schema", SyncMigrationVersion);
        command.Parameters.AddWithValue("$applied", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(CancellationToken.None);

        await RequireShapeAsync(connection, transaction, "sync_outbox",
            ["operation_id", "record_type", "operation_kind", "record_id", "expected_revision", "revision",
                "envelope", "idempotency_key", "created_utc", "state"], CancellationToken.None);
        await RequireShapeAsync(connection, transaction, "sync_cursor", ["singleton", "store_version"], CancellationToken.None);
        await RequireShapeAsync(connection, transaction, "sync_tombstones", ["record_type", "record_id", "revision"], CancellationToken.None);

        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task EnqueueSyncIntentAsync(SyncOutboxItem item, CancellationToken cancellationToken = default)
    {
        ValidateOutboxItem(item);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var context = CreateDbContext(connection);
        context.Add(ToRow(item));
        await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
    }

    public async Task<IReadOnlyList<SyncOutboxItem>> ReadSyncOutboxAsync(SyncOutboxState state = SyncOutboxState.Pending,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        using var bounds = connection.CreateCommand();
        bounds.Transaction = transaction;
        bounds.CommandText = """
            SELECT EXISTS(SELECT 1 FROM sync_outbox WHERE state = $state AND (
                typeof(operation_id) <> 'blob' OR length(operation_id) <> 16 OR
                typeof(record_id) <> 'blob' OR length(record_id) <> 16 OR
                typeof(idempotency_key) <> 'blob' OR length(idempotency_key) <> 16 OR
                record_type NOT BETWEEN 1 AND 3 OR operation_kind NOT BETWEEN 1 AND 3 OR state NOT BETWEEN 1 AND 3 OR
                (envelope IS NOT NULL AND (typeof(envelope) <> 'blob' OR
                    (record_type = 1 AND length(envelope) > 1048704) OR
                    (record_type = 2 AND length(envelope) > 524416) OR
                    (record_type = 3 AND length(envelope) > 65664)))));
            """;
        bounds.Parameters.AddWithValue("$state", (byte)state);
        if (Convert.ToInt64(await bounds.ExecuteScalarAsync(cancellationToken)) != 0)
            throw new VaultFormatException("The vault contains an oversized value.");
        await using var context = CreateDbContext(connection, transaction);
        var rows = await context.Set<SqliteSyncOutboxRow>().AsNoTracking().Where(row => row.State == (int)state)
            .OrderBy(row => row.CreatedUtc).ThenBy(row => row.OperationId).ToListAsync(cancellationToken);
        return rows.Select(row => new SyncOutboxItem(new Guid(row.OperationId, bigEndian: true),
            ReadEnum<VaultRecordType>(row.RecordType), ReadEnum<SyncOperationKind>(row.OperationKind),
            new Guid(row.RecordId, bigEndian: true), row.ExpectedRevision, row.Revision, row.Envelope,
            new Guid(row.IdempotencyKey, bigEndian: true),
            DateTimeOffset.Parse(row.CreatedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind),
            ReadEnum<SyncOutboxState>(row.State))).ToArray();
    }

    public async Task MarkSyncIntentAsync(Guid operationId, SyncOutboxState state, CancellationToken cancellationToken = default)
    {
        if (operationId == Guid.Empty) throw new ArgumentException("An operation identifier is required.", nameof(operationId));
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(operationId);
        if (await context.Set<SqliteSyncOutboxRow>().Where(row => row.OperationId == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.State, (int)state), cancellationToken) != 1)
            throw new KeyNotFoundException("The sync operation does not exist.");
    }

    public async Task<IReadOnlyList<SyncConflict>> ReadSyncConflictsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, """
            SELECT EXISTS(SELECT 1 FROM sync_outbox WHERE state = 3 AND (
                typeof(operation_id) <> 'blob' OR length(operation_id) <> 16 OR
                record_type NOT BETWEEN 1 AND 3 OR operation_kind NOT BETWEEN 1 AND 3));
            """, cancellationToken);
        await using var context = CreateDbContext(connection, transaction);
        var rows = await context.Set<SqliteSyncOutboxRow>().AsNoTracking()
            .Where(row => row.State == (int)SyncOutboxState.Conflict)
            .OrderBy(row => row.CreatedUtc).ThenBy(row => row.OperationId)
            .Select(row => new { row.OperationId, row.RecordType, row.OperationKind }).ToListAsync(cancellationToken);
        return rows.Select(row => new SyncConflict(new Guid(row.OperationId, bigEndian: true),
            ReadEnum<VaultRecordType>(row.RecordType), ReadEnum<SyncOperationKind>(row.OperationKind))).ToArray();
    }

    public async Task DiscardSyncConflictAsync(Guid operationId, CancellationToken cancellationToken = default)
    {
        if (operationId == Guid.Empty) throw new ArgumentException("An operation identifier is required.", nameof(operationId));
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(operationId);
        if (await context.Set<SqliteSyncOutboxRow>().Where(row => row.OperationId == id && row.State == (int)SyncOutboxState.Conflict)
            .ExecuteDeleteAsync(cancellationToken) != 1)
            throw new InvalidOperationException("A operação de sync já não está em conflito.");
    }

    public async Task<bool> ReplaceSyncConflictAsync(Guid conflictOperationId, SyncOutboxItem replacement,
        CancellationToken cancellationToken = default)
    {
        if (conflictOperationId == Guid.Empty) throw new ArgumentException("An operation identifier is required.", nameof(conflictOperationId));
        ArgumentNullException.ThrowIfNull(replacement);
        ValidateOutboxItem(replacement);
        if (replacement.State != SyncOutboxState.Pending || replacement.OperationId == conflictOperationId)
            throw new ArgumentException("A replacement sync intent is invalid.", nameof(replacement));

        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await PrepareRecordTableAsync(connection, null, Table(replacement.RecordType), cancellationToken);
        await using var transaction = connection.BeginTransaction();

        int? conflictType;
        await using (var context = CreateDbContext(connection, transaction))
            conflictType = await context.Set<SqliteSyncOutboxRow>().Where(row => row.OperationId == ToBlob(conflictOperationId)
                    && row.State == (int)SyncOutboxState.Conflict)
                .Select(row => (int?)row.RecordType).SingleOrDefaultAsync(cancellationToken);
        if (conflictType is null)
            throw new InvalidOperationException("A operação de sync já não está em conflito.");
        if (conflictType.Value != (int)replacement.RecordType)
            throw new ArgumentException("The replacement record type must match the conflict.", nameof(replacement));

        var affected = await ApplyReplacementAsync(connection, transaction, replacement, cancellationToken);
        if (!affected)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return false;
        }

        await using (var context = CreateDbContext(connection, transaction))
        {
            if (await context.Set<SqliteSyncOutboxRow>().Where(row => row.OperationId == ToBlob(conflictOperationId)
                    && row.State == (int)SyncOutboxState.Conflict).ExecuteDeleteAsync(cancellationToken) != 1)
                throw new InvalidOperationException("A operação de sync já não está em conflito.");
        }
        if (cancellationToken.IsCancellationRequested)
            cancellationToken.ThrowIfCancellationRequested();
        await InsertSyncOutboxAsync(connection, transaction, replacement, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<SyncCursor> ReadSyncCursorAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var context = CreateDbContext(connection);
        var cursor = await context.Set<SqliteSyncCursorRow>().AsNoTracking()
            .Where(row => row.Singleton == 1).Select(row => (long?)row.StoreVersion).SingleOrDefaultAsync(cancellationToken);
        if (cursor is null) throw new VaultFormatException("The sync cursor is missing.");
        if (cursor.Value < 0) throw new VaultFormatException("The sync cursor is invalid.");
        return new SyncCursor(cursor.Value);
    }

    public async Task SaveSyncCursorAsync(SyncCursor cursor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        if (cursor.StoreVersion < 0) throw new ArgumentOutOfRangeException(nameof(cursor));
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);
        var row = await context.Set<SqliteSyncCursorRow>().SingleOrDefaultAsync(row => row.Singleton == 1, cancellationToken);
        if (row is null)
        {
            row = new SqliteSyncCursorRow { Singleton = 1, StoreVersion = cursor.StoreVersion };
            context.Add(row);
        }
        else row.StoreVersion = cursor.StoreVersion;
        await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SyncTombstone>> ReadSyncTombstonesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, """
            SELECT EXISTS(SELECT 1 FROM sync_tombstones WHERE typeof(record_id) <> 'blob' OR length(record_id) <> 16
                OR record_type NOT BETWEEN 1 AND 3);
            """, cancellationToken);
        await using var context = CreateDbContext(connection, transaction);
        var rows = await context.Set<SqliteSyncTombstoneRow>().AsNoTracking()
            .OrderBy(row => row.RecordType).ThenBy(row => row.RecordId).ToListAsync(cancellationToken);
        return rows.Select(row => new SyncTombstone(ReadEnum<VaultRecordType>(row.RecordType),
            new Guid(row.RecordId, bigEndian: true), row.Revision)).ToArray();
    }

    public async Task SaveSyncTombstoneAsync(SyncTombstone tombstone, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tombstone);
        ValidateRecord(tombstone.RecordType, tombstone.RecordId, tombstone.Revision);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);
        var type = (int)tombstone.RecordType;
        var id = ToBlob(tombstone.RecordId);
        var row = await context.Set<SqliteSyncTombstoneRow>()
            .SingleOrDefaultAsync(row => row.RecordType == type && row.RecordId == id, cancellationToken);
        if (row is null)
        {
            row = new SqliteSyncTombstoneRow { RecordType = type, RecordId = id, Revision = tombstone.Revision };
            context.Add(row);
        }
        else row.Revision = tombstone.Revision;
        await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ApplyRemoteSyncBatchAsync(SyncRemoteApplyBatch batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ValidateRemoteBatch(batch);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        foreach (var mutation in batch.Mutations)
            await PrepareRecordTableAsync(connection, null, Table(mutation.RecordType), cancellationToken);

        await using var transaction = connection.BeginTransaction();
        var currentCursor = await ReadSyncCursorAsync(connection, transaction, cancellationToken);
        if (batch.Cursor < currentCursor)
            throw new VaultFormatException("O cursor remoto recua a posição local.");

        foreach (var mutation in batch.Mutations)
        {
            await RejectPendingLocalIntentAsync(connection, transaction, mutation, cancellationToken);
            if (mutation.IsDeleted)
                await CompleteMatchingDeleteConflictAsync(connection, transaction, mutation, cancellationToken);
            if (mutation.IsDeleted)
                await ApplyRemoteDeleteAsync(connection, transaction, mutation, cancellationToken);
            else
                await ApplyRemoteRecordAsync(connection, transaction, mutation, cancellationToken);
        }

        await using (var context = CreateDbContext(connection, transaction))
        {
            if (await context.Set<SqliteSyncCursorRow>().Where(row => row.Singleton == 1)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.StoreVersion, batch.Cursor), cancellationToken) != 1)
                throw new VaultFormatException("O cursor local não existe.");
        }
        if (cancellationToken.IsCancellationRequested)
            cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ReplaceWithSyncSnapshotRecoveryAsync(SyncSnapshotRecovery recovery,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recovery);
        ValidateSnapshotRecovery(recovery);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await EnsureNotesSchemaAsync(connection, null, cancellationToken);
        foreach (var mutation in recovery.SnapshotMutations)
            await PrepareRecordTableAsync(connection, null, Table(mutation.RecordType), cancellationToken);
        foreach (var batch in recovery.SubsequentBatches)
            foreach (var mutation in batch.Mutations)
                await PrepareRecordTableAsync(connection, null, Table(mutation.RecordType), cancellationToken);

        await using var transaction = connection.BeginTransaction();
        if (await HasUnresolvedSyncIntentAsync(connection, transaction, cancellationToken))
            throw new SyncLocalConflictException();

        await DeleteRemoteProjectionAsync(connection, transaction, cancellationToken);
        foreach (var mutation in recovery.SnapshotMutations)
            await ApplyRemoteRecordAsync(connection, transaction, mutation, cancellationToken);

        var cursor = recovery.SnapshotStoreVersion;
        foreach (var batch in recovery.SubsequentBatches)
        {
            foreach (var mutation in batch.Mutations)
            {
                if (mutation.IsDeleted)
                    await ApplyRemoteDeleteAsync(connection, transaction, mutation, cancellationToken);
                else
                    await ApplyRemoteRecordAsync(connection, transaction, mutation, cancellationToken);
            }
            cursor = batch.Cursor;
        }

        await using (var context = CreateDbContext(connection, transaction))
        {
            if (await context.Set<SqliteSyncCursorRow>().Where(row => row.Singleton == 1)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.StoreVersion, cursor), cancellationToken) != 1)
                throw new VaultFormatException("O cursor local não existe.");
        }
        if (cancellationToken.IsCancellationRequested)
            cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken);
    }

    public Task CreateEntryWithSyncIntentAsync(EncryptedEntry entry, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        CreateRecordWithSyncIntentAsync("entries", entry.EntryId, entry.Revision, entry.Envelope,
            expectedRevision: null, intent, cancellationToken);

    public async Task<bool> UpdateEntriesWithSyncIntentsAsync(
        IReadOnlyList<(EncryptedEntry Entry, long ExpectedRevision, SyncOutboxItem Intent)> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var updates = new (EncryptedEntry Entry, long ExpectedRevision)[entries.Count];
        var intents = new SyncOutboxItem[entries.Count];
        for (var index = 0; index < entries.Count; index++)
        {
            var (entry, expectedRevision, intent) = entries[index];
            ValidateEntryForSync(entry);
            if (!VaultRecordRevision.IsValid(expectedRevision) || entry.Revision == expectedRevision)
                throw new ArgumentException("The entry revision is invalid.", nameof(entries));
            ValidateRecordIntent(intent, entry.EntryId, entry.Revision, expectedRevision, entry.Envelope, isDelete: false);
            if (intent.RecordType != VaultRecordType.Entry || intent.OperationKind != SyncOperationKind.Update)
                throw new ArgumentException("The sync intent must update an entry.", nameof(entries));
            updates[index] = (entry, expectedRevision);
            intents[index] = intent;
        }
        return await UpdateEntriesCoreAsync(updates, intents, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> UpdateEntriesCoreAsync(
        IReadOnlyList<(EncryptedEntry Entry, long ExpectedRevision)> entries,
        IReadOnlyList<SyncOutboxItem>? intents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (intents is not null && intents.Count != entries.Count)
            throw new ArgumentException("Each entry update must have one sync intent.", nameof(intents));
        if (entries.Count == 0) return true;

        var ids = new HashSet<Guid>();
        for (var index = 0; index < entries.Count; index++)
        {
            var (entry, expectedRevision) = entries[index];
            if (entry is null || !VaultRecordRevision.IsValid(expectedRevision)
                || entry.Revision == expectedRevision || !ids.Add(entry.EntryId))
                throw new ArgumentException("The entry batch is invalid.", nameof(entries));
            if (intents is null) ValidateEntry(entry);
            else ValidateEntryForSync(entry);
        }

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        if (intents is not null)
        {
            await RequireSyncSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
            await PrepareRecordTableAsync(connection, null, "entries", cancellationToken).ConfigureAwait(false);
        }
        await using var transaction = connection.BeginTransaction();
        try
        {
            for (var index = 0; index < entries.Count; index++)
            {
                var (entry, expectedRevision) = entries[index];
                await using var context = CreateDbContext(connection, transaction);
                if (await context.Set<SqliteVaultEntryRow>().Where(row => row.Id == ToBlob(entry.EntryId)
                        && row.Revision == expectedRevision)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, entry.Revision)
                        .SetProperty(row => row.Envelope, entry.Envelope), cancellationToken).ConfigureAwait(false) != 1)
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    return false;
                }
                if (intents is not null)
                    await InsertSyncOutboxAsync(connection, transaction, intents[index], cancellationToken).ConfigureAwait(false);
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch
        {
            try { await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
            catch (InvalidOperationException) { }
            throw;
        }
    }

    public async Task CreateEntriesWithSyncIntentsAsync(
        IReadOnlyList<(EncryptedEntry Entry, SyncOutboxItem Intent)> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0) return;
        foreach (var (entry, intent) in entries)
        {
            ValidateEntryForSync(entry);
            ValidateRecordIntent(intent, entry.EntryId, entry.Revision, expectedRevision: null, entry.Envelope, isDelete: false);
        }

        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using (var context = CreateDbContext(connection, transaction))
        {
            foreach (var (entry, intent) in entries)
            {
                context.Add(new SqliteVaultEntryRow { Id = ToBlob(entry.EntryId), Revision = entry.Revision, Envelope = entry.Envelope });
                await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
                context.ChangeTracker.Clear();
                await InsertSyncOutboxAsync(connection, transaction, intent, cancellationToken);
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public Task<bool> UpdateEntryWithSyncIntentAsync(EncryptedEntry entry, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        UpdateRecordWithSyncIntentAsync("entries", entry.EntryId, entry.Revision, entry.Envelope,
            expectedRevision, intent, cancellationToken);

    public Task<bool> DeleteEntryWithSyncIntentAsync(Guid entryId, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        DeleteRecordWithSyncIntentAsync("entries", entryId, expectedRevision, intent, cancellationToken);

    public Task CreateNoteWithSyncIntentAsync(EncryptedNote note, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        CreateRecordWithSyncIntentAsync("notes", note.NoteId, note.Revision, note.Envelope,
            expectedRevision: null, intent, cancellationToken);

    public Task<bool> UpdateNoteWithSyncIntentAsync(EncryptedNote note, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        UpdateRecordWithSyncIntentAsync("notes", note.NoteId, note.Revision, note.Envelope,
            expectedRevision, intent, cancellationToken);

    public Task<bool> DeleteNoteWithSyncIntentAsync(Guid noteId, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        DeleteRecordWithSyncIntentAsync("notes", noteId, expectedRevision, intent, cancellationToken);

    public Task CreateDocumentWithSyncIntentAsync(EncryptedDocument document, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        CreateRecordWithSyncIntentAsync("documents", document.DocumentId, document.Revision,
            document.Envelope, expectedRevision: null, intent, cancellationToken);

    public Task<bool> UpdateDocumentWithSyncIntentAsync(EncryptedDocument document, long expectedRevision,
        SyncOutboxItem intent, CancellationToken cancellationToken = default) =>
        UpdateRecordWithSyncIntentAsync("documents", document.DocumentId, document.Revision,
            document.Envelope, expectedRevision, intent, cancellationToken);

    public Task<bool> DeleteDocumentWithSyncIntentAsync(Guid documentId, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default) =>
        DeleteRecordWithSyncIntentAsync("documents", documentId, expectedRevision, intent, cancellationToken);

    private async Task CreateRecordWithSyncIntentAsync(string table, Guid recordId, long revision,
        byte[] envelope, long? expectedRevision, SyncOutboxItem intent, CancellationToken cancellationToken)
    {
        ValidateRecordIntent(intent, recordId, revision, expectedRevision, envelope, isDelete: false);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await PrepareRecordTableAsync(connection, null, table, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using (var context = CreateDbContext(connection, transaction))
        {
            AddEncryptedRecord(context, table, ToBlob(recordId), revision, envelope);
            await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
        }
        await InsertSyncOutboxAsync(connection, transaction, intent, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<bool> UpdateRecordWithSyncIntentAsync(string table, Guid recordId,
        long revision, byte[] envelope, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken)
    {
        ValidateRecordIntent(intent, recordId, revision, expectedRevision, envelope, isDelete: false);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await PrepareRecordTableAsync(connection, null, table, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using (var context = CreateDbContext(connection, transaction))
        {
            if (await UpdateEncryptedRecordAsync(context, table, ToBlob(recordId), revision, envelope, expectedRevision, cancellationToken) != 1)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return false;
            }
        }

        await InsertSyncOutboxAsync(connection, transaction, intent, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<bool> DeleteRecordWithSyncIntentAsync(string table, Guid recordId,
        long expectedRevision, SyncOutboxItem intent, CancellationToken cancellationToken)
    {
        ValidateRecordIntent(intent, recordId, intent.Revision, expectedRevision, envelope: null, isDelete: true);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireSyncSchemaAsync(connection, cancellationToken);
        await PrepareRecordTableAsync(connection, null, table, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using (var context = CreateDbContext(connection, transaction))
        {
            if (await DeleteEncryptedRecordAsync(context, table, ToBlob(recordId), expectedRevision, cancellationToken) != 1)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return false;
            }
        }

        await InsertSyncOutboxAsync(connection, transaction, intent, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task PrepareRecordTableAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string table, CancellationToken cancellationToken)
    {
        if (table == "notes") await EnsureNotesSchemaAsync(connection, transaction, cancellationToken);
        else if (table == "documents" && !await DocumentsTableExistsAsync(connection, transaction, cancellationToken))
            throw new VaultFormatException("Este cofre ainda não tem o cofre de documentos ativado.");
    }

    private static async Task<bool> ApplyReplacementAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncOutboxItem replacement, CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        var id = ToBlob(replacement.RecordId);
        if (replacement.OperationKind == SyncOperationKind.Create)
        {
            AddEncryptedRecord(context, Table(replacement.RecordType), id, replacement.Revision, replacement.Envelope!);
            await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
            return true;
        }

        if (replacement.OperationKind == SyncOperationKind.Update)
            return await UpdateEncryptedRecordAsync(context, Table(replacement.RecordType), id, replacement.Revision,
                replacement.Envelope!, replacement.ExpectedRevision!.Value, cancellationToken) == 1;
        if (replacement.OperationKind == SyncOperationKind.Delete)
            return await DeleteEncryptedRecordAsync(context, Table(replacement.RecordType), id,
                replacement.ExpectedRevision!.Value, cancellationToken) == 1;
        throw new ArgumentOutOfRangeException(nameof(replacement));
    }

    private static void AddEncryptedRecord(SqliteVaultDbContext context, string table, byte[] id, long revision, byte[] envelope)
    {
        switch (table)
        {
            case "entries": context.Add(new SqliteVaultEntryRow { Id = id, Revision = revision, Envelope = envelope }); break;
            case "notes": context.Add(new SqliteVaultNoteRow { Id = id, Revision = revision, Envelope = envelope }); break;
            case "documents": context.Add(new SqliteVaultDocumentRow { Id = id, Revision = revision, Envelope = envelope }); break;
            default: throw new ArgumentOutOfRangeException(nameof(table));
        }
    }

    private static Task<int> UpdateEncryptedRecordAsync(SqliteVaultDbContext context, string table, byte[] id,
        long revision, byte[] envelope, long expectedRevision, CancellationToken cancellationToken) => table switch
    {
        "entries" => context.Set<SqliteVaultEntryRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, revision).SetProperty(row => row.Envelope, envelope), cancellationToken),
        "notes" => context.Set<SqliteVaultNoteRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, revision).SetProperty(row => row.Envelope, envelope), cancellationToken),
        "documents" => context.Set<SqliteVaultDocumentRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, revision).SetProperty(row => row.Envelope, envelope), cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(table))
    };

    private static Task<int> DeleteEncryptedRecordAsync(SqliteVaultDbContext context, string table, byte[] id,
        long expectedRevision, CancellationToken cancellationToken) => table switch
    {
        "entries" => context.Set<SqliteVaultEntryRow>().Where(row => row.Id == id && row.Revision == expectedRevision).ExecuteDeleteAsync(cancellationToken),
        "notes" => context.Set<SqliteVaultNoteRow>().Where(row => row.Id == id && row.Revision == expectedRevision).ExecuteDeleteAsync(cancellationToken),
        "documents" => context.Set<SqliteVaultDocumentRow>().Where(row => row.Id == id && row.Revision == expectedRevision).ExecuteDeleteAsync(cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(table))
    };

    private static async Task<long> ReadSyncCursorAsync(SqliteConnection connection, SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        var value = await context.Set<SqliteSyncCursorRow>().AsNoTracking()
            .Where(row => row.Singleton == 1).Select(row => (long?)row.StoreVersion)
            .SingleOrDefaultAsync(cancellationToken);
        if (value is null or < 0)
            throw new VaultFormatException("O cursor local não existe.");
        return value.Value;
    }

    private static async Task RejectPendingLocalIntentAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncRemoteMutation mutation, CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        if (await context.Set<SqliteSyncOutboxRow>().AnyAsync(row => row.State == (int)SyncOutboxState.Pending
                && row.RecordType == (int)mutation.RecordType && row.RecordId == ToBlob(mutation.RecordId), cancellationToken))
            throw new SyncLocalConflictException();
    }

    private static async Task<bool> HasUnresolvedSyncIntentAsync(SqliteConnection connection, SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        return await context.Set<SqliteSyncOutboxRow>()
            .AnyAsync(row => row.State != (int)SyncOutboxState.Applied, cancellationToken);
    }

    /// <summary>Dois deletes para o mesmo registo convergem para ausência; não exigem escolher conteúdo.</summary>
    private static async Task CompleteMatchingDeleteConflictAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncRemoteMutation mutation, CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        await context.Set<SqliteSyncOutboxRow>().Where(row => row.State == (int)SyncOutboxState.Conflict
                && row.RecordType == (int)mutation.RecordType && row.RecordId == ToBlob(mutation.RecordId)
                && row.OperationKind == (int)SyncOperationKind.Delete)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.State, (int)SyncOutboxState.Applied), cancellationToken);
    }

    private static async Task DeleteRemoteProjectionAsync(SqliteConnection connection, SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        await context.Set<SqliteVaultEntryRow>().ExecuteDeleteAsync(cancellationToken);
        await context.Set<SqliteVaultNoteRow>().ExecuteDeleteAsync(cancellationToken);
        if (await DocumentsTableExistsAsync(connection, transaction, cancellationToken))
            await context.Set<SqliteVaultDocumentRow>().ExecuteDeleteAsync(cancellationToken);
        await context.Set<SqliteSyncTombstoneRow>().ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task ApplyRemoteRecordAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncRemoteMutation mutation, CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        var id = ToBlob(mutation.RecordId);
        switch (mutation.RecordType)
        {
            case VaultRecordType.Entry:
                await UpsertRemoteRecordAsync(context, context.Set<SqliteVaultEntryRow>(), static () => new SqliteVaultEntryRow(),
                    id, mutation, cancellationToken);
                break;
            case VaultRecordType.Note:
                await UpsertRemoteRecordAsync(context, context.Set<SqliteVaultNoteRow>(), static () => new SqliteVaultNoteRow(),
                    id, mutation, cancellationToken);
                break;
            case VaultRecordType.Document:
                await UpsertRemoteRecordAsync(context, context.Set<SqliteVaultDocumentRow>(), static () => new SqliteVaultDocumentRow(),
                    id, mutation, cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }
        await context.Set<SqliteSyncTombstoneRow>()
            .Where(row => row.RecordType == (int)mutation.RecordType && row.RecordId == id)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task UpsertRemoteRecordAsync<TEntity>(SqliteVaultDbContext context, DbSet<TEntity> records,
        Func<TEntity> create, byte[] id, SyncRemoteMutation mutation, CancellationToken cancellationToken)
        where TEntity : SqliteEncryptedRecordRow
    {
        var record = await records.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (record is null)
        {
            record = create();
            record.Id = id;
            record.Revision = mutation.Revision;
            record.Envelope = mutation.Envelope!;
            records.Add(record);
        }
        else
        {
            record.Revision = mutation.Revision;
            record.Envelope = mutation.Envelope!;
        }
        await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
    }

    private static async Task ApplyRemoteDeleteAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncRemoteMutation mutation, CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        var id = ToBlob(mutation.RecordId);
        switch (mutation.RecordType)
        {
            case VaultRecordType.Entry:
                await context.Set<SqliteVaultEntryRow>().Where(row => row.Id == id).ExecuteDeleteAsync(cancellationToken);
                break;
            case VaultRecordType.Note:
                await context.Set<SqliteVaultNoteRow>().Where(row => row.Id == id).ExecuteDeleteAsync(cancellationToken);
                break;
            case VaultRecordType.Document:
                await context.Set<SqliteVaultDocumentRow>().Where(row => row.Id == id).ExecuteDeleteAsync(cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var tombstones = context.Set<SqliteSyncTombstoneRow>();
        var tombstone = await tombstones.SingleOrDefaultAsync(row => row.RecordType == (int)mutation.RecordType
            && row.RecordId == id, cancellationToken);
        if (tombstone is null)
            tombstones.Add(new SqliteSyncTombstoneRow
            {
                RecordType = (int)mutation.RecordType,
                RecordId = id,
                Revision = mutation.Revision
            });
        else tombstone.Revision = mutation.Revision;
        await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
    }

    private static void ValidateRemoteBatch(SyncRemoteApplyBatch batch)
    {
        if (batch.Cursor < 0) throw new ArgumentOutOfRangeException(nameof(batch));
        ArgumentNullException.ThrowIfNull(batch.Mutations);
        var identities = new HashSet<(VaultRecordType Type, Guid Id)>();
        foreach (var mutation in batch.Mutations)
        {
            ArgumentNullException.ThrowIfNull(mutation);
            ValidateRecord(mutation.RecordType, mutation.RecordId, mutation.Revision);
            if (!identities.Add((mutation.RecordType, mutation.RecordId)))
                throw new ArgumentException("A remote sync batch repeats a record.", nameof(batch));
            if (mutation.IsDeleted)
            {
                if (mutation.Envelope is not null)
                    throw new ArgumentException("A remote tombstone cannot carry an envelope.", nameof(batch));
            }
            else if (mutation.Envelope is null || mutation.Envelope.Length == 0
                || mutation.Envelope.Length > MaximumEnvelopeFor(mutation.RecordType))
                throw new ArgumentException("A remote record requires a bounded envelope.", nameof(batch));
        }
    }

    private static void ValidateSnapshotRecovery(SyncSnapshotRecovery recovery)
    {
        if (recovery.SnapshotId == Guid.Empty || recovery.SnapshotStoreVersion < 0)
            throw new ArgumentException("A recuperação remota é inválida.", nameof(recovery));
        ArgumentNullException.ThrowIfNull(recovery.SnapshotMutations);
        ArgumentNullException.ThrowIfNull(recovery.SubsequentBatches);
        var identities = new HashSet<(VaultRecordType Type, Guid Id)>();
        foreach (var mutation in recovery.SnapshotMutations)
        {
            ArgumentNullException.ThrowIfNull(mutation);
            ValidateRecord(mutation.RecordType, mutation.RecordId, mutation.Revision);
            if (mutation.IsDeleted || mutation.Envelope is null || mutation.Envelope.Length == 0
                || mutation.Envelope.Length > MaximumEnvelopeFor(mutation.RecordType)
                || !identities.Add((mutation.RecordType, mutation.RecordId)))
                throw new ArgumentException("A recuperação remota é inválida.", nameof(recovery));
        }
        var cursor = recovery.SnapshotStoreVersion;
        foreach (var batch in recovery.SubsequentBatches)
        {
            ValidateRemoteBatch(batch);
            if (batch.Mutations.Count == 0 || batch.Cursor <= cursor)
                throw new ArgumentException("A recuperação remota é inválida.", nameof(recovery));
            cursor = batch.Cursor;
        }
    }

    private static string Table(VaultRecordType type) => type switch
    {
        VaultRecordType.Entry => "entries",
        VaultRecordType.Note => "notes",
        VaultRecordType.Document => "documents",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static async Task InsertSyncOutboxAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncOutboxItem item, CancellationToken cancellationToken)
    {
        await using var context = CreateDbContext(connection, transaction);
        context.Add(ToRow(item));
        await SaveChangesPreservingSqliteExceptionAsync(context, cancellationToken);
    }

    private static async Task SaveChangesPreservingSqliteExceptionAsync(DbContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException sqliteException)
        {
            ExceptionDispatchInfo.Capture(sqliteException).Throw();
            throw;
        }
    }

    private static SqliteSyncOutboxRow ToRow(SyncOutboxItem item) => new()
    {
        OperationId = ToBlob(item.OperationId),
        RecordType = (byte)item.RecordType,
        OperationKind = (byte)item.OperationKind,
        RecordId = ToBlob(item.RecordId),
        ExpectedRevision = item.ExpectedRevision,
        Revision = item.Revision,
        Envelope = item.Envelope,
        IdempotencyKey = ToBlob(item.IdempotencyKey),
        CreatedUtc = item.CreatedUtc.ToUniversalTime().ToString("O"),
        State = (byte)item.State
    };

    private static void ValidateRecordIntent(SyncOutboxItem intent, Guid recordId, long revision,
        long? expectedRevision, byte[]? envelope, bool isDelete)
    {
        ValidateOutboxItem(intent);
        if (intent.RecordId != recordId || intent.Revision != revision || intent.ExpectedRevision != expectedRevision
            || (isDelete ? intent.Envelope is not null : intent.Envelope is null || envelope is null ||
                !intent.Envelope.AsSpan().SequenceEqual(envelope)))
            throw new ArgumentException("The sync intent does not match the local mutation.", nameof(intent));
    }

    private static void ValidateEntryForSync(EncryptedEntry entry)
    {
        if (entry.EntryId == Guid.Empty || !VaultRecordRevision.IsValid(entry.Revision)
            || entry.Envelope is null || entry.Envelope.Length is 0 || entry.Envelope.Length > MaximumSyncEntryEnvelopeBytes)
            throw new VaultFormatException("The encrypted entry is invalid.");
    }

    private static async Task<bool> HasSyncSchemaAsync(SqliteConnection connection, SqliteTransaction? transaction,
        CancellationToken cancellationToken)
    {
        using var migration = connection.CreateCommand();
        migration.Transaction = transaction;
        migration.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('sync_outbox', 'sync_cursor', 'sync_tombstones');";
        if (Convert.ToInt64(await migration.ExecuteScalarAsync(cancellationToken)) != 3) return false;
        migration.CommandText = "SELECT COUNT(*) FROM migrations WHERE schema_version = $schema;";
        migration.Parameters.AddWithValue("$schema", SyncMigrationVersion);
        if (Convert.ToInt64(await migration.ExecuteScalarAsync(cancellationToken)) != 1) return false;
        await RequireShapeAsync(connection, transaction, "sync_outbox",
            ["operation_id", "record_type", "operation_kind", "record_id", "expected_revision", "revision",
                "envelope", "idempotency_key", "created_utc", "state"], cancellationToken);
        await RequireShapeAsync(connection, transaction, "sync_cursor", ["singleton", "store_version"], cancellationToken);
        await RequireShapeAsync(connection, transaction, "sync_tombstones", ["record_type", "record_id", "revision"], cancellationToken);
        return true;
    }

    private static async Task RequireSyncSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        if (!await HasSyncSchemaAsync(connection, null, cancellationToken))
            throw new VaultFormatException("Este cofre ainda não tem a estrutura local de sync ativada.");
    }

    private static async Task RequireShapeAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string table, IReadOnlyList<string> expected, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var columns = new List<string>();
        while (await reader.ReadAsync(cancellationToken)) columns.Add(reader.GetString(0));
        if (!columns.SequenceEqual(expected, StringComparer.Ordinal))
            throw new VaultFormatException($"A tabela local `{table}` não tem a forma esperada.");
    }

    private static void ValidateOutboxItem(SyncOutboxItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.OperationId == Guid.Empty) throw new ArgumentException("An operation identifier is required.", nameof(item));
        if (item.IdempotencyKey == Guid.Empty) throw new ArgumentException("An idempotency key is required.", nameof(item));
        ValidateRecord(item.RecordType, item.RecordId, item.Revision);
        if (!Enum.IsDefined(item.OperationKind) || !Enum.IsDefined(item.State))
            throw new ArgumentOutOfRangeException(nameof(item));
        if (item.OperationKind == SyncOperationKind.Create && item.ExpectedRevision is not null)
            throw new ArgumentException("A create operation cannot have an expected revision.", nameof(item));
        if (item.OperationKind != SyncOperationKind.Create && (!item.ExpectedRevision.HasValue ||
            !VaultRecordRevision.IsValid(item.ExpectedRevision.Value)))
            throw new ArgumentException("An update or delete operation requires a valid expected revision.", nameof(item));
        if (item.OperationKind == SyncOperationKind.Delete && item.Envelope is not null)
            throw new ArgumentException("A delete operation cannot carry an envelope.", nameof(item));
        if (item.OperationKind != SyncOperationKind.Delete && (item.Envelope is null ||
            item.Envelope.Length == 0 || item.Envelope.Length > MaximumEnvelopeFor(item.RecordType)))
            throw new ArgumentException("A create or update operation requires a bounded envelope.", nameof(item));
    }

    private static void ValidateRecord(VaultRecordType type, Guid recordId, long revision)
    {
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
        if (recordId == Guid.Empty) throw new ArgumentException("A record identifier is required.", nameof(recordId));
        if (!VaultRecordRevision.IsValid(revision)) throw new ArgumentOutOfRangeException(nameof(revision));
    }

    private static int MaximumEnvelopeFor(VaultRecordType type) => type switch
    {
        VaultRecordType.Entry => MaximumSyncEntryEnvelopeBytes,
        VaultRecordType.Note => MaximumSyncNoteEnvelopeBytes,
        VaultRecordType.Document => MaximumSyncDocumentEnvelopeBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static T ReadEnum<T>(SqliteDataReader reader, int ordinal) where T : struct, Enum
    {
        return ReadEnum<T>(ReadInt64(reader, ordinal));
    }

    private static T ReadEnum<T>(long rawValue) where T : struct, Enum
    {
        var value = checked((byte)rawValue);
        return Enum.IsDefined((T)(object)value)
            ? (T)(object)value
            : throw new VaultFormatException("The sync database contains an unknown enum value.");
    }
}
