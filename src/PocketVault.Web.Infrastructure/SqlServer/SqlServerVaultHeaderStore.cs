// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Guarda o cabeçalho cifrado byte a byte e nunca substitui uma versão já importada.</summary>
public sealed class SqlServerVaultHeaderStore(string connectionString) : IVaultHeaderStore
{
    private readonly string _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

    public async Task<EncryptedVaultHeader?> GetAsync(Guid vaultId, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        await using var db = Context();
        return await ReadAsync(db, vaultId, cancellationToken).ConfigureAwait(false);
    }

    public Task<VaultHeaderImportOutcome> ImportAsync(EncryptedVaultHeader header, CancellationToken cancellationToken) =>
        StoreAsync(header, rejectExistingData: false, cancellationToken);

    public Task<VaultHeaderImportOutcome> InitializeAsync(EncryptedVaultHeader header, CancellationToken cancellationToken) =>
        StoreAsync(header, rejectExistingData: true, cancellationToken);

    private async Task<VaultHeaderImportOutcome> StoreAsync(EncryptedVaultHeader header, bool rejectExistingData, CancellationToken cancellationToken)
    {
        Validate(header);
        var vaultId = header.VaultId;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);

        // O UPDATE sem alteração conserva o lock de linha/intervalo até ao commit, incluindo cabeçalhos ausentes:
        // inicializações do mesmo cofre ficam em série e nenhuma lê o estado antes da anterior terminar.
        var present = await db.Headers.Where(x => x.VaultId == vaultId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.FormatVersion, x => x.FormatVersion), cancellationToken)
            .ConfigureAwait(false);

        if (rejectExistingData && await HasVaultDataAsync(db, vaultId, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return VaultHeaderImportOutcome.Conflict;
        }

        if (present != 0)
        {
            var existing = await ReadAsync(db, vaultId, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return existing is not null && Same(existing, header) ? VaultHeaderImportOutcome.AlreadyPresent : VaultHeaderImportOutcome.Conflict;
        }

        if (!await db.Vaults.AnyAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false))
        {
            db.Vaults.Add(new VaultRootRow { VaultId = vaultId });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        // Relógio do servidor, traduzido pelo provider; o cliente não escolhe a data de criação.
        var created = await db.Vaults.Where(x => x.VaultId == vaultId)
            .Select(_ => DateTimeOffset.UtcNow).SingleAsync(cancellationToken).ConfigureAwait(false);
        db.Headers.Add(new VaultHeaderRow
        {
            VaultId = vaultId, FormatVersion = header.FormatVersion, SchemaVersion = header.SchemaVersion,
            KdfAlgorithm = header.KdfAlgorithm, KdfMemoryKiB = header.KdfMemoryKiB, KdfIterations = header.KdfIterations,
            KdfParallelism = header.KdfParallelism, Salt = header.Salt, VaultKeyId = header.VaultKeyId,
            WrappedVaultKey = header.WrappedVaultKey, CreatedUtc = created
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return VaultHeaderImportOutcome.Created;
    }

    // Qualquer registo, documento, estado, alteração ou snapshot do cofre impede anexar um cabeçalho novo.
    private static async Task<bool> HasVaultDataAsync(VaultDbContext db, Guid vaultId, CancellationToken cancellationToken) =>
        await db.Records.AnyAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
        || await db.Contents.AnyAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
        || await db.States.AnyAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
        || await db.Changes.AnyAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
        || await db.Snapshots.AnyAsync(x => x.VaultId == vaultId, cancellationToken).ConfigureAwait(false)
        || await db.SnapshotRecords.AnyAsync(r => db.Snapshots.Any(s => s.SnapshotId == r.SnapshotId && s.VaultId == vaultId),
            cancellationToken).ConfigureAwait(false);

    private VaultDbContext Context() => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    private static async Task<EncryptedVaultHeader?> ReadAsync(VaultDbContext db, Guid vaultId, CancellationToken cancellationToken)
    {
        var row = await db.Headers.Where(x => x.VaultId == vaultId).Select(x => new
        {
            x.FormatVersion, x.SchemaVersion, x.KdfAlgorithm, x.KdfMemoryKiB, x.KdfIterations, x.KdfParallelism,
            x.Salt, x.VaultKeyId, x.WrappedVaultKey
        }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (row is null) return null;
        return new EncryptedVaultHeader(checked((byte)row.FormatVersion), checked((uint)row.SchemaVersion), vaultId,
            checked((byte)row.KdfAlgorithm), row.KdfMemoryKiB, row.KdfIterations, row.KdfParallelism,
            row.Salt, row.VaultKeyId, row.WrappedVaultKey);
    }

    private static bool Same(EncryptedVaultHeader a, EncryptedVaultHeader b) =>
        a.FormatVersion == b.FormatVersion && a.SchemaVersion == b.SchemaVersion && a.VaultId == b.VaultId &&
        a.KdfAlgorithm == b.KdfAlgorithm && a.KdfMemoryKiB == b.KdfMemoryKiB && a.KdfIterations == b.KdfIterations &&
        a.KdfParallelism == b.KdfParallelism && a.VaultKeyId == b.VaultKeyId &&
        a.Salt.AsSpan().SequenceEqual(b.Salt) && a.WrappedVaultKey.AsSpan().SequenceEqual(b.WrappedVaultKey);

    private static void Validate(EncryptedVaultHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.VaultId == Guid.Empty || header.VaultKeyId == Guid.Empty || header.Salt is not { Length: 16 }
            || header.WrappedVaultKey is not { Length: > 0 and <= 1024 } || header.KdfMemoryKiB < 1
            || header.KdfIterations < 1 || header.KdfParallelism < 1)
            throw new ArgumentException("The vault header is malformed.", nameof(header));
    }
}
