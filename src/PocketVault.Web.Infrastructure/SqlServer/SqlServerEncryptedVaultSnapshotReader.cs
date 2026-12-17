// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Lê uma projeção cifrada consistente sem decifrar registos nem incluir documentos.</summary>
public sealed class SqlServerEncryptedVaultSnapshotReader(string connectionString,
    long maximumEnvelopeBytes = SqlServerEncryptedVaultSnapshotReader.DefaultMaximumEnvelopeBytes) : IEncryptedVaultSnapshotReader
{
    /// <summary>
    /// Teto de bytes de envelopes vivos (entradas e notas) numa só resposta da réplica. A resposta constrói-se inteira em
    /// memória (registos, base64 e JSON): a medição de carga (2026-11-18, ADR-0066/relatório de carga) mostrou cerca de
    /// 10 a 20 vezes o tamanho em memória privada. Acima do teto responde-se 413 e o cliente usa o snapshot paginado.
    /// </summary>
    public const long DefaultMaximumEnvelopeBytes = 8L * 1024 * 1024;

    private readonly string _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    private readonly long _maximumEnvelopeBytes = maximumEnvelopeBytes > 0 ? maximumEnvelopeBytes : throw new ArgumentOutOfRangeException(nameof(maximumEnvelopeBytes));

    public async Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        if (vaultId == Guid.Empty) throw new EncryptedVaultReplicaUnavailableException();
        await using var db = new VaultDbContext(new DbContextOptionsBuilder<VaultDbContext>()
            .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            var row = await db.Headers.SingleOrDefaultAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
                ?? throw new EncryptedVaultReplicaUnavailableException();
            var header = new EncryptedVaultHeader(checked((byte)row.FormatVersion), checked((uint)row.SchemaVersion), vaultId,
                checked((byte)row.KdfAlgorithm), row.KdfMemoryKiB, row.KdfIterations, row.KdfParallelism,
                row.Salt, row.VaultKeyId, row.WrappedVaultKey);

            // Só tamanhos: nada de envelopes em memória antes de decidir. Mesma transação, por isso consistente com a leitura.
            var liveBytes = await db.Records.Where(x => x.VaultId == vaultId && !x.IsDeleted && x.Envelope != null
                    && (x.RecordType == EncryptedVaultRecordType.VaultEntry || x.RecordType == EncryptedVaultRecordType.VaultNote))
                .Select(x => (long?)EF.Functions.DataLength(x.Envelope)).SumAsync(cancellationToken).ConfigureAwait(false) ?? 0L;
            if (liveBytes > _maximumEnvelopeBytes) throw new EncryptedVaultReplicaTooLargeException(header);

            var entries = await ReadAllAsync(EncryptedVaultRecordType.VaultEntry, db, vaultId, cancellationToken).ConfigureAwait(false);
            var notes = await ReadAllAsync(EncryptedVaultRecordType.VaultNote, db, vaultId, cancellationToken).ConfigureAwait(false);
            var lastModified = entries.Select(record => record.UpdatedUtc).Concat(notes.Select(record => record.UpdatedUtc))
                .Append(default(DateTimeOffset)).Max();
            var snapshot = new EncryptedVaultReplicaSnapshot(2, header,
                entries.Select(record => new EncryptedVaultEntry(record.RecordId, record.Envelope ?? throw new EncryptedVaultReplicaUnavailableException())).ToArray(),
                notes.Select(record => new EncryptedVaultNote(record.RecordId, record.Envelope ?? throw new EncryptedVaultReplicaUnavailableException())).ToArray())
            {
                LastModifiedUtc = lastModified == default ? null : lastModified
            };
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return snapshot;
        }
        catch (Exception error) when (SqlServerStoreFailures.IsUnavailable(error)) { throw new EncryptedVaultReplicaUnavailableException(); }
    }

    private static async Task<IReadOnlyList<EncryptedVaultRecord>> ReadAllAsync(EncryptedVaultRecordType type, VaultDbContext db,
        Guid vaultId, CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var items = new List<EncryptedVaultRecord>();
        Guid? cursor = null;
        while (true)
        {
            var query = db.Records.Where(x => x.VaultId == vaultId && x.RecordType == type && !x.IsDeleted);
            // Cursor e ordenação são traduzidos no SQL Server, cuja ordem de GUID difere da ordem .NET.
            if (cursor is { } after) query = query.Where(x => x.RecordId.CompareTo(after) > 0);
            var page = await query.OrderBy(x => x.RecordId).Take(pageSize)
                .Select(x => new EncryptedVaultRecord(x.VaultId, x.RecordType, x.RecordId, x.Revision,
                    x.Envelope, x.IsDeleted, x.UpdatedUtc)).ToListAsync(cancellationToken).ConfigureAwait(false);
            items.AddRange(page);
            if (page.Count < pageSize) return items;
            var next = page[^1].RecordId;
            if (next == cursor) throw new EncryptedVaultReplicaUnavailableException();
            cursor = next;
        }
    }
}
