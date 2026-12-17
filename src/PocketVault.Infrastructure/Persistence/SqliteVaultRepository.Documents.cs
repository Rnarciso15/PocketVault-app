// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository
{
    public async Task<IReadOnlyList<EncryptedDocument>> ReadDocumentsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        if (!await DocumentsTableExistsAsync(connection, null, cancellationToken)) return [];
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM documents WHERE typeof(document_id) <> 'blob' OR length(document_id) <> 16
                OR typeof(envelope) <> 'blob' OR length(envelope) = 0 OR length(envelope) > {MaximumDocumentEnvelopeBytes});
            """, cancellationToken);
        await using var context = CreateDbContext(connection, transaction);
        return await context.Set<SqliteVaultDocumentRow>().AsNoTracking().OrderBy(row => row.Id)
            .Select(row => new EncryptedDocument(new Guid(row.Id, bigEndian: true), row.Revision, row.Envelope))
            .ToListAsync(cancellationToken);
    }

    public async Task<EncryptedDocument?> ReadDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        if (!await DocumentsTableExistsAsync(connection, null, cancellationToken)) return null;
        var id = ToBlob(documentId);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM documents WHERE document_id = $id AND (
                typeof(document_id) <> 'blob' OR length(document_id) <> 16 OR typeof(envelope) <> 'blob'
                OR length(envelope) = 0 OR length(envelope) > {MaximumDocumentEnvelopeBytes}));
            """, cancellationToken, id);
        await using var context = CreateDbContext(connection, transaction);
        var row = await context.Set<SqliteVaultDocumentRow>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return row is null ? null : new EncryptedDocument(new Guid(row.Id, bigEndian: true), row.Revision, row.Envelope);
    }

    public async Task CreateDocumentAsync(EncryptedDocument document, CancellationToken cancellationToken = default)
    {
        ValidateDocument(document);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireDocumentsTableAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);
        context.Add(new SqliteVaultDocumentRow { Id = ToBlob(document.DocumentId), Revision = document.Revision, Envelope = document.Envelope });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> UpdateDocumentAsync(EncryptedDocument document, long expectedRevision, CancellationToken cancellationToken = default)
    {
        ValidateDocument(document);
        await using var connection = await OpenAsync(cancellationToken);
        await RequireDocumentsTableAsync(connection, cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(document.DocumentId);
        return await context.Set<SqliteVaultDocumentRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, document.Revision)
                .SetProperty(row => row.Envelope, document.Envelope), cancellationToken) == 1;
    }

    public async Task<bool> DeleteDocumentAsync(Guid documentId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        if (!await DocumentsTableExistsAsync(connection, null, cancellationToken)) return false;
        await using var context = CreateDbContext(connection);
        var id = ToBlob(documentId);
        return await context.Set<SqliteVaultDocumentRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteDeleteAsync(cancellationToken) == 1;
    }

    /// <summary>
    /// A migração para o esquema dos documentos: uma transação, e nada fora dela.
    /// </summary>
    /// <remarks>
    /// Tabela, registo da migração e cabeçalho com a VEK reembrulhada vivem na mesma transação: uma queda
    /// deixa o cofre no esquema 1 com o embrulho antigo. Confere antes de escrever (mesmo cofre, esquema
    /// anterior, cabeçalho novo do esquema dos documentos); sobre um cofre já migrado devolve <c>false</c>.
    /// </remarks>
    public async Task<bool> MigrateToDocumentsSchemaAsync(VaultHeader migratedHeader, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(migratedHeader);
        if (migratedHeader.SchemaVersion != VaultHeaderContextCodec.DocumentsSchemaVersion)
            throw new VaultFormatException("O cabeçalho migrado não é o do esquema dos documentos.");
        ValidateHeaderForWrite(migratedHeader);

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();

        using var current = connection.CreateCommand();
        current.Transaction = transaction;
        current.CommandText = "SELECT schema_version, vault_id FROM vault_header WHERE singleton = 1;";
        await using (var reader = await current.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) throw new VaultFormatException("The vault header is missing.");
            var storedSchema = checked((uint)ReadInt64(reader, 0));
            var storedVaultId = ReadGuid(reader, 1);
            if (storedVaultId != migratedHeader.VaultId)
                throw new VaultFormatException("O cabeçalho migrado não é deste cofre.");
            if (storedSchema == VaultHeaderContextCodec.DocumentsSchemaVersion) return false;
            if (storedSchema != VaultHeaderContextCodec.NewVaultSchemaVersion)
                throw new VaultFormatException("Este cofre não está num esquema que esta migração saiba subir.");
        }

        await EnsureSchemaTableAsync<SqliteVaultDocumentRow>(connection, transaction, CancellationToken.None);
        await EnsureSchemaTableAsync<SqliteVaultMigrationRow>(connection, transaction, CancellationToken.None);
        using var migrate = connection.CreateCommand();
        migrate.Transaction = transaction;
        migrate.CommandText = """
            INSERT OR IGNORE INTO migrations (schema_version, applied_utc) VALUES ($schema, $applied);
            UPDATE vault_header SET schema_version = $schema, wrapped_vault_key = $wrappedKey WHERE singleton = 1;
            """;
        migrate.Parameters.AddWithValue("$schema", migratedHeader.SchemaVersion);
        migrate.Parameters.AddWithValue("$applied", DateTimeOffset.UtcNow.ToString("O"));
        migrate.Parameters.AddWithValue("$wrappedKey", migratedHeader.WrappedVaultKey);

        // Sem o token, de propósito: dentro da transação cancelar a meio não poupa trabalho; o único
        // ponto de cancelamento é imediatamente antes do commit.
        await migrate.ExecuteNonQueryAsync(CancellationToken.None);

        // A criação EF não valida a forma de uma tabela `documents` pré-existente: valida-se a forma,
        // senão o cofre declararia esquema 2 com uma tabela inadequada.
        await RequireExpectedDocumentsShapeAsync(connection, transaction);

        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task RequireExpectedDocumentsShapeAsync(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM pragma_table_info('documents') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
        var columns = new List<string>();
        while (await reader.ReadAsync(CancellationToken.None)) columns.Add(reader.GetString(0));
        if (!columns.SequenceEqual(["document_id", "revision", "envelope"], StringComparer.Ordinal))
            throw new VaultFormatException("Este cofre já tem uma tabela `documents` que não é a esperada.");
    }

    private static async Task<bool> DocumentsTableExistsAsync(SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'documents';";
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task RequireDocumentsTableAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        if (!await DocumentsTableExistsAsync(connection, null, cancellationToken))
            throw new VaultFormatException("Este cofre ainda não tem o cofre de documentos ativado.");
    }

    private static void ValidateDocument(EncryptedDocument document)
    {
        if (document.DocumentId == Guid.Empty || document.Revision < 1 || document.Envelope is null
            || document.Envelope.Length is 0 || document.Envelope.Length > MaximumDocumentEnvelopeBytes)
            throw new VaultFormatException("The encrypted document is invalid.");
    }
}
