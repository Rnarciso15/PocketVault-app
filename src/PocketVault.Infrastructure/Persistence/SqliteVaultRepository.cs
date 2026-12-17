// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository : IVaultRepository
{
    private readonly string _connectionString;

    public string DatabasePath { get; }

    public SqliteVaultRepository() : this(AppDataVaultPaths.DatabasePath) { }

    public SqliteVaultRepository(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString();
        DatabasePath = fullPath;
    }

    // Created on demand rather than by a versioned migration (as vault_security in ADR-0010): purely additive.

    public async Task<IReadOnlyList<EncryptedNote>> ReadNotesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNotesSchemaAsync(connection, null, cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM notes WHERE typeof(note_id) <> 'blob' OR length(note_id) <> 16
                OR typeof(envelope) <> 'blob' OR length(envelope) = 0 OR length(envelope) > {MaximumNoteEnvelopeBytes});
            """, cancellationToken);
        await using var context = CreateDbContext(connection, transaction);
        return await context.Set<SqliteVaultNoteRow>().AsNoTracking().OrderBy(row => row.Id)
            .Select(row => new EncryptedNote(new Guid(row.Id, bigEndian: true), row.Revision, row.Envelope))
            .ToListAsync(cancellationToken);
    }

    // Unlike notes, not created on demand: it arrives with schema 2 via the explicit migration below, since
    // the database alone is no longer the whole vault and older builds must be refused.

    private const int MaximumDocumentEnvelopeBytes = 64 * 1024 + 128;

    /// <summary>
    /// Aquece o EF Core (modelo, serviços internos, JIT) num processo novo. Usa só uma base em memória com
    /// linhas sintéticas: não abre o cofre, não toca no disco nem em segredos.
    /// </summary>
    public static async Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using (var transaction = connection.BeginTransaction())
        {
            await EnsureSchemaTableInTransactionAsync<SqliteVaultHeaderRow>(connection, transaction, cancellationToken);
            await EnsureSchemaTableInTransactionAsync<SqliteVaultEntryRow>(connection, transaction, cancellationToken);
            await EnsureSchemaTableInTransactionAsync<SqliteVaultNoteRow>(connection, transaction, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await using var context = CreateDbContext(connection);
        context.Add(new SqliteVaultEntryRow { Id = new byte[16], Revision = 1, Envelope = [1] });
        await context.SaveChangesAsync(cancellationToken);
        _ = await context.Set<SqliteVaultHeaderRow>().AsNoTracking().Where(row => row.Singleton == 1).Take(2).ToListAsync(cancellationToken);
        _ = await context.Set<SqliteVaultEntryRow>().AsNoTracking().OrderBy(row => EF.Property<long>(row, "rowid"))
            .Select(row => new EncryptedEntry(new Guid(row.Id, true), row.Revision, row.Envelope)).ToListAsync(cancellationToken);
        _ = await context.Set<SqliteVaultNoteRow>().AsNoTracking().OrderBy(row => row.Id)
            .Select(row => new EncryptedNote(new Guid(row.Id, true), row.Revision, row.Envelope)).ToListAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(new SqliteConnectionStringBuilder(_connectionString).DataSource)
            ?? throw new InvalidOperationException("The vault database path is invalid.");
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static SqliteVaultDbContext CreateDbContext(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        var options = new DbContextOptionsBuilder<SqliteVaultDbContext>().UseSqlite(connection).Options;
        var context = new SqliteVaultDbContext(options);
        if (transaction is not null) context.Database.UseTransaction(transaction);
        return context;
    }

    private static SqliteVaultSchemaDbContext<TEntity> CreateSchemaDbContext<TEntity>(SqliteConnection connection,
        SqliteTransaction? transaction = null) where TEntity : class
    {
        var options = new DbContextOptionsBuilder<SqliteVaultSchemaDbContext<TEntity>>().UseSqlite(connection).Options;
        var context = new SqliteVaultSchemaDbContext<TEntity>(options);
        if (transaction is not null) context.Database.UseTransaction(transaction);
        return context;
    }

    private static async Task EnsureSchemaTableAsync<TEntity>(SqliteConnection connection, SqliteTransaction? transaction,
        CancellationToken cancellationToken) where TEntity : class
    {
        if (transaction is not null)
        {
            await EnsureSchemaTableInTransactionAsync<TEntity>(connection, transaction, cancellationToken);
            return;
        }

        // Leitura sem transação: uma leitura nunca pede o lock de escrita se a tabela já existe.
        if (await TableExistsAsync(connection, null, SqliteVaultSchemaModel.TableName<TEntity>(), cancellationToken)) return;

        await using var ownTransaction = connection.BeginTransaction();
        try
        {
            await EnsureSchemaTableInTransactionAsync<TEntity>(connection, ownTransaction, cancellationToken);
            await ownTransaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await ownTransaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task EnsureSchemaTableInTransactionAsync<TEntity>(SqliteConnection connection,
        SqliteTransaction transaction, CancellationToken cancellationToken) where TEntity : class
    {
        // Repete a verificação já com o lock de escrita: outra ligação pode ter criado a tabela entretanto.
        if (await TableExistsAsync(connection, transaction, SqliteVaultSchemaModel.TableName<TEntity>(), cancellationToken)) return;

        await using var context = CreateSchemaDbContext<TEntity>(connection, transaction);
        await SqliteVaultSchemaCreator.CreateTablesAsync(context, connection, transaction, cancellationToken);
    }

    private static async Task ThrowIfBlobBoundsInvalidAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string validationSql, CancellationToken cancellationToken, byte[]? id = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = validationSql;
        if (id is not null) command.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0)
            throw new VaultFormatException("The vault contains an oversized value.");
    }

    private static async Task ExecuteSchemaAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        await EnsureSchemaTableAsync<SqliteVaultHeaderRow>(connection, transaction, cancellationToken);
        await EnsureSchemaTableAsync<SqliteVaultEntryRow>(connection, transaction, cancellationToken);
        await EnsureSchemaTableAsync<SqliteVaultSecurityRow>(connection, transaction, cancellationToken);
        await EnsureSchemaTableAsync<SqliteVaultMigrationRow>(connection, transaction, cancellationToken);
    }

    private static byte[] ToBlob(Guid value) => value.ToByteArray(bigEndian: true);
    private static long ReadInt64(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? throw new VaultFormatException("The vault contains a required null value.") : reader.GetInt64(ordinal);
    private static byte ReadByte(SqliteDataReader reader, int ordinal) => checked((byte)ReadInt64(reader, ordinal));
    private static Guid ReadGuid(SqliteDataReader reader, int ordinal) => new(ReadBlob(reader, ordinal, 16), bigEndian: true);
    private static byte[] ReadBlob(SqliteDataReader reader, int ordinal, int maximumLength)
    {
        if (reader.IsDBNull(ordinal)) throw new VaultFormatException("The vault contains a required null value.");
        var length = reader.GetBytes(ordinal, 0, null, 0, 0);
        if (length < 0 || length > maximumLength) throw new VaultFormatException("The vault contains an oversized value.");
        var value = new byte[checked((int)length)];
        _ = reader.GetBytes(ordinal, 0, value, 0, value.Length);
        return value;
    }
}
