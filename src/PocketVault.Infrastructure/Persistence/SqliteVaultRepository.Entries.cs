// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository
{
    private const int MaximumEnvelopeBytes = 1024 * 1024 + 128;

    public async Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM entries WHERE typeof(entry_id) <> 'blob' OR length(entry_id) <> 16
                OR typeof(envelope) <> 'blob' OR length(envelope) = 0 OR length(envelope) > {MaximumEnvelopeBytes} OR revision < 1);
            """, cancellationToken);
        await using var context = CreateDbContext(connection, transaction);
        // O rowid preserva a ordem de inserção; ordenar por entry_id foi medido 6,4× mais lento com 20 000 linhas.
        return await context.Set<SqliteVaultEntryRow>().AsNoTracking()
            .OrderBy(row => EF.Property<long>(row, "rowid"))
            .Select(row => new EncryptedEntry(new Guid(row.Id, bigEndian: true), row.Revision, row.Envelope))
            .ToListAsync(cancellationToken);
    }

    public async Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        var id = ToBlob(entryId);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM entries WHERE entry_id = $id AND (
                typeof(entry_id) <> 'blob' OR length(entry_id) <> 16 OR typeof(envelope) <> 'blob'
                OR length(envelope) = 0 OR length(envelope) > {MaximumEnvelopeBytes} OR revision < 1));
            """, cancellationToken, id);
        await using var context = CreateDbContext(connection, transaction);
        var row = await context.Set<SqliteVaultEntryRow>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return row is null ? null : new EncryptedEntry(new Guid(row.Id, bigEndian: true), row.Revision, row.Envelope);
    }

    public async Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default)
    {
        ValidateEntry(entry);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);
        context.Add(new SqliteVaultEntryRow { Id = ToBlob(entry.EntryId), Revision = entry.Revision, Envelope = entry.Envelope });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0) return;
        foreach (var entry in entries) ValidateEntry(entry);

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);
        context.AddRange(entries.Select(entry => new SqliteVaultEntryRow
        {
            Id = ToBlob(entry.EntryId), Revision = entry.Revision, Envelope = entry.Envelope
        }));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default)
    {
        ValidateEntry(entry);
        await using var connection = await OpenAsync(cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(entry.EntryId);
        return await context.Set<SqliteVaultEntryRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, entry.Revision)
                .SetProperty(row => row.Envelope, entry.Envelope), cancellationToken) == 1;
    }

    public Task<bool> UpdateEntriesAsync(IReadOnlyList<(EncryptedEntry Entry, long ExpectedRevision)> entries,
        CancellationToken cancellationToken = default) => UpdateEntriesCoreAsync(entries, null, cancellationToken);

    public async Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(entryId);
        return await context.Set<SqliteVaultEntryRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteDeleteAsync(cancellationToken) == 1;
    }

    private static void ValidateEntry(EncryptedEntry entry)
    {
        if (entry.EntryId == Guid.Empty || entry.Revision < 1 || entry.Envelope is null || entry.Envelope.Length is 0 || entry.Envelope.Length > MaximumEnvelopeBytes)
            throw new VaultFormatException("The encrypted entry is invalid.");
    }
}
