// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using PocketVault.Core.Sharing;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Sharing;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Persistência da partilha direta (ADR-0100). Bytes opacos; toda a leitura/escrita é por conta autenticada e sem distinguir
/// «não existe» de «não é teu». Os bytes das partilhas contam para a quota do remetente e para o contador global, sob o
/// mesmo lock por conta dos registos e documentos (<see cref="SqlServerCloudQuotaAccounting"/>): o lock do remetente é
/// sempre o primeiro a ser obtido e o contador global é a última operação da transação.
/// </summary>
public sealed class SqlServerSharingStore(string connectionString) : ISharingStore
{
    private static readonly byte[] RevokedPayload = new byte[ShareStorage.RevokedPayloadBytes];

    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 8);

    /// <summary>Transação serializável com o contexto de quota (mesma ligação e transação) para o lock e o contador globais.</summary>
    private Task<T> InQuotaTransactionAsync<T>(Func<AuthDbContext, VaultDbContext, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction, Task<T>> body, CancellationToken cancellationToken) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(async () =>
        {
            await using var db = _contexts.CreateDbContext();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            await using var vault = new VaultDbContext(new DbContextOptionsBuilder<VaultDbContext>().UseSqlServer(db.Database.GetDbConnection())
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
            await vault.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken).ConfigureAwait(false);
            return await body(db, vault, transaction).ConfigureAwait(false);
        }, cancellationToken);

    public Task<RegisterIdentityOutcome> RegisterIdentityAsync(SharingIdentity identity, CancellationToken cancellationToken) =>
        InQuotaTransactionAsync(async (db, vault, transaction) =>
        {
            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, identity.AccountId, cancellationToken, throwWhenBusy: true).ConfigureAwait(false))
                return RegisterIdentityOutcome.Unavailable;
            if (await LockActiveAccountAsync(db, identity.AccountId, cancellationToken).ConfigureAwait(false) != 1) return RegisterIdentityOutcome.Unavailable;
            var existing = await db.SharingIdentities.Where(x => x.AccountId == identity.AccountId).Select(x => (int?)x.KeyVersion).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            long released = 0;
            if (existing is null)
            {
                if (identity.KeyVersion != 1) return RegisterIdentityOutcome.Conflict;
                db.SharingIdentities.Add(Map(identity));
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                if (identity.KeyVersion != existing + 1) return RegisterIdentityOutcome.Conflict;
                await db.SharingIdentities.Where(x => x.AccountId == identity.AccountId).ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.SigningPublic, identity.SigningPublicKey).SetProperty(x => x.EncapsulationPublic, identity.EncapsulationPublicKey)
                    .SetProperty(x => x.KeyVersion, identity.KeyVersion).SetProperty(x => x.SelfSignature, identity.SelfSignature)
                    .SetProperty(x => x.CreatedUtc, identity.CreatedUtc).SetProperty(x => x.WrappedPrivate, identity.WrappedPrivate), cancellationToken).ConfigureAwait(false);
                // Rodar a identidade revoga as partilhas enviadas com a chave antiga: o destinatário deixa de as poder verificar.
                released = await RevokeActiveAsync(db, identity.AccountId, null, identity.CreatedUtc, cancellationToken).ConfigureAwait(false);
            }
            if (released > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -released, null, cancellationToken).ConfigureAwait(false))
                throw new CloudQuotaLockUnavailableException();
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return RegisterIdentityOutcome.Registered;
        }, cancellationToken);

    public async Task<SharingIdentity?> FindOwnIdentityAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        await using var db = _contexts.CreateDbContext();
        var row = await db.SharingIdentities.Where(x => x.AccountId == accountId
                && db.AccountsWithCurrentEmailProof().Any(a => a.AccountId == x.AccountId && a.Status == AccountStatus.Active && a.DeletedUtc == null))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? null : new SharingIdentity(row.AccountId, row.SigningPublic, row.EncapsulationPublic, row.KeyVersion, row.SelfSignature, row.CreatedUtc, row.WrappedPrivate);
    }

    public async Task<SharingIdentity?> FindIdentityAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        await using var db = _contexts.CreateDbContext();
        var row = await db.SharingIdentities.Where(x => x.AccountId == accountId
                && db.AccountsWithCurrentEmailProof().Any(a => a.AccountId == x.AccountId && a.Status == AccountStatus.Active && a.DeletedUtc == null))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? null : new SharingIdentity(row.AccountId, row.SigningPublic, row.EncapsulationPublic, row.KeyVersion, row.SelfSignature, row.CreatedUtc);
    }

    public Task<CreateShareOutcome> CreateShareAsync(StoredShare share, SharingLimits limits, CancellationToken cancellationToken) =>
        InQuotaTransactionAsync(async (db, vault, transaction) =>
        {
            // Primeiro o lock de quota do remetente (a mesma ordem dos registos e documentos); depois as contas, por ordem de id.
            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, share.OwnerAccountId, cancellationToken, throwWhenBusy: true).ConfigureAwait(false))
                return CreateShareOutcome.RecipientUnavailable;
            foreach (var id in new[] { share.OwnerAccountId, share.RecipientAccountId }.OrderBy(x => x))
                if (await LockActiveAccountAsync(db, id, cancellationToken).ConfigureAwait(false) != 1) return CreateShareOutcome.RecipientUnavailable;
            var recipientKey = await db.SharingIdentities.Where(x => x.AccountId == share.RecipientAccountId).Select(x => (int?)x.KeyVersion).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            var ownerKey = await db.SharingIdentities.Where(x => x.AccountId == share.OwnerAccountId).Select(x => (int?)x.KeyVersion).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (recipientKey != share.RecipientKeyVersion || ownerKey != share.OwnerKeyVersion) return CreateShareOutcome.RecipientUnavailable;
            // Bloqueio do destinatário: resposta idêntica à de um destinatário indisponível, para não revelar o bloqueio ao remetente.
            if (await db.ShareBlocks.AnyAsync(x => x.BlockerAccountId == share.RecipientAccountId && x.BlockedAccountId == share.OwnerAccountId, cancellationToken).ConfigureAwait(false)) return CreateShareOutcome.RecipientUnavailable;
            if (await db.AccountShares.AnyAsync(x => x.ShareId == share.ShareId, cancellationToken).ConfigureAwait(false)) return CreateShareOutcome.Conflict;

            var active = (byte)StoredShareState.Active;
            if (await db.AccountShares.CountAsync(x => x.OwnerAccountId == share.OwnerAccountId && x.State == active && (x.ExpiresUtc == null || x.ExpiresUtc > share.CreatedUtc), cancellationToken).ConfigureAwait(false) >= limits.MaxActiveSent)
                return CreateShareOutcome.SentLimitReached;
            if (await db.AccountShares.CountAsync(x => x.RecipientAccountId == share.RecipientAccountId && x.State == active && (x.ExpiresUtc == null || x.ExpiresUtc > share.CreatedUtc), cancellationToken).ConfigureAwait(false) >= limits.MaxActiveReceived)
                return CreateShareOutcome.ReceivedLimitReached;

            // Revisão 2026-12-04 (M1): um remetente não pode encher a caixa de outra conta com convites por aceitar.
            if (await db.AccountShares.CountAsync(x => x.OwnerAccountId == share.OwnerAccountId && x.RecipientAccountId == share.RecipientAccountId && x.State == active && x.AcceptedUtc == null
                    && (x.ExpiresUtc == null || x.ExpiresUtc > share.CreatedUtc), cancellationToken).ConfigureAwait(false) >= limits.MaxPendingPerPair)
                return CreateShareOutcome.ReceivedLimitReached;

            // Linhas expiradas do remetente deixam de ocupar quota: purgam-se aqui, sob o lock, e o contador é libertado.
            var purged = await DeleteExpiredAsync(db, share.OwnerAccountId, share.CreatedUtc, cancellationToken).ConfigureAwait(false);
            var globalLimit = await SqlServerCloudQuotaAccounting.ReadGlobalStorageLimitAsync(vault, cancellationToken).ConfigureAwait(false);
            var used = await SqlServerCloudQuotaAccounting.GetAccountLogicalUsageAsync(vault, share.OwnerAccountId, cancellationToken).ConfigureAwait(false);
            var added = ShareStorage.RowBytes(share.Payload.LongLength);
            if (used > limits.AccountQuotaBytes || added > limits.AccountQuotaBytes - used)
            {
                if (purged > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -purged, null, cancellationToken).ConfigureAwait(false))
                    throw new CloudQuotaLockUnavailableException();
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CreateShareOutcome.StorageQuotaExceeded;
            }

            db.AccountShares.Add(Map(share));
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            var net = added - purged;
            if (!await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, net, net > 0 ? globalLimit : null, cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return CreateShareOutcome.StorageQuotaExceeded;
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return CreateShareOutcome.Created;
        }, cancellationToken);

    public async Task<IReadOnlyList<StoredShare>> ListSentAsync(Guid ownerAccountId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        // Expiradas continuam visíveis ao remetente (revisão M2): ocupam quota até serem revogadas ou purgadas e ele tem de as poder reduzir.
        var rows = await db.AccountShares.Where(x => x.OwnerAccountId == ownerAccountId)
            .OrderByDescending(x => x.CreatedUtc).Take(500).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<StoredShare>> ListReceivedAsync(Guid recipientAccountId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        var active = (byte)StoredShareState.Active;
        var rows = await db.AccountShares.Where(x => x.RecipientAccountId == recipientAccountId && x.State == active && x.Format == ShareEnvelopeCodec.CurrentFormat && (x.ExpiresUtc == null || x.ExpiresUtc > now))
            .OrderByDescending(x => x.CreatedUtc).Take(500).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(Map).ToList();
    }

    public async Task<bool> RevokeAsync(Guid ownerAccountId, Guid shareId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await InQuotaTransactionAsync(async (db, vault, transaction) =>
        {
            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, ownerAccountId, cancellationToken, throwWhenBusy: true).ConfigureAwait(false)) return false;
            var released = await RevokeActiveAsync(db, ownerAccountId, shareId, now, cancellationToken).ConfigureAwait(false);
            if (released < 0) return false;
            if (released > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -released, null, cancellationToken).ConfigureAwait(false))
                throw new CloudQuotaLockUnavailableException();
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

    public async Task<bool> DeclineAsync(Guid recipientAccountId, Guid shareId, CancellationToken cancellationToken) =>
        await InQuotaTransactionAsync(async (db, vault, transaction) =>
        {
            var owner = await db.AccountShares.Where(x => x.ShareId == shareId && x.RecipientAccountId == recipientAccountId)
                .Select(x => (Guid?)x.OwnerAccountId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (owner is not { } ownerId) return false;
            // O lock de quota é o do remetente, cuja contabilidade é libertada; o destinatário só apaga a sua cópia.
            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, ownerId, cancellationToken, throwWhenBusy: true).ConfigureAwait(false)) return false;
            var bytes = await db.Database.SqlQueryRaw<long>($"SELECT COALESCE(SUM({ShareStorage.RowBytesSql}),0) AS [Value] FROM dbo.account_shares WHERE share_id={{0}} AND recipient_account_id={{1}}", shareId, recipientAccountId)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            if (await db.AccountShares.Where(x => x.ShareId == shareId && x.RecipientAccountId == recipientAccountId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1) return false;
            if (bytes > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -bytes, null, cancellationToken).ConfigureAwait(false))
                throw new CloudQuotaLockUnavailableException();
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

    public async Task<bool> AcceptAsync(Guid recipientAccountId, Guid shareId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        var active = (byte)StoredShareState.Active;
        var rows = db.AccountShares.Where(x => x.ShareId == shareId && x.RecipientAccountId == recipientAccountId && x.State == active && x.Format == ShareEnvelopeCodec.CurrentFormat && (x.ExpiresUtc == null || x.ExpiresUtc > now));
        // Idempotente: a primeira aceitação fixa a data; repetir não a altera mas continua a responder com sucesso.
        await rows.Where(x => x.AcceptedUtc == null).ExecuteUpdateAsync(set => set.SetProperty(x => x.AcceptedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false);
        return await rows.AnyAsync(x => x.AcceptedUtc != null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Revoga as partilhas ativas do remetente (todas, ou só <paramref name="shareId"/>) e reduz o payload ao resíduo mínimo: a
    /// cópia cifrada deixa de existir no servidor. Devolve os bytes libertados, ou -1 se <paramref name="shareId"/> não existir,
    /// não for do remetente ou já não estiver ativa.
    /// </summary>
    private static async Task<long> RevokeActiveAsync(AuthDbContext db, Guid ownerAccountId, Guid? shareId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var active = (byte)StoredShareState.Active;
        var rows = db.AccountShares.Where(x => x.OwnerAccountId == ownerAccountId && x.State == active && (shareId == null || x.ShareId == shareId));
        var before = await rows.Select(x => (long?)EF.Functions.DataLength(x.Payload)).SumAsync(cancellationToken).ConfigureAwait(false) ?? 0;
        var count = await rows.CountAsync(cancellationToken).ConfigureAwait(false);
        if (count == 0) return shareId is null ? 0 : -1;
        var updated = await rows.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, (byte)StoredShareState.Revoked)
            .SetProperty(x => x.RevokedUtc, now).SetProperty(x => x.Payload, RevokedPayload), cancellationToken).ConfigureAwait(false);
        if (updated != count) throw new InvalidOperationException("Concurrent share change under the account lock.");
        return before - (long)count * ShareStorage.RevokedPayloadBytes;
    }

    public async Task<bool> BlockSenderAsync(Guid blockerAccountId, Guid senderAccountId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await InQuotaTransactionAsync(async (db, vault, transaction) =>
        {
            // O lock de quota é o do remetente, cuja contabilidade é libertada ao apagar as partilhas dele dirigidas a quem bloqueia.
            if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, senderAccountId, cancellationToken, throwWhenBusy: true).ConfigureAwait(false)) return false;
            foreach (var id in new[] { blockerAccountId, senderAccountId }.OrderBy(x => x))
                if (await LockActiveAccountAsync(db, id, cancellationToken).ConfigureAwait(false) != 1) return false;
            if (!await db.ShareBlocks.AnyAsync(x => x.BlockerAccountId == blockerAccountId && x.BlockedAccountId == senderAccountId, cancellationToken).ConfigureAwait(false))
            {
                db.ShareBlocks.Add(new ShareBlockRow { BlockerAccountId = blockerAccountId, BlockedAccountId = senderAccountId, CreatedUtc = now });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            var bytes = await db.Database.SqlQueryRaw<long>($"SELECT COALESCE(SUM({ShareStorage.RowBytesSql}),0) AS [Value] FROM dbo.account_shares WHERE owner_account_id={{0}} AND recipient_account_id={{1}}", senderAccountId, blockerAccountId)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            if (bytes > 0)
            {
                await db.AccountShares.Where(x => x.OwnerAccountId == senderAccountId && x.RecipientAccountId == blockerAccountId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                if (!await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -bytes, null, cancellationToken).ConfigureAwait(false))
                    throw new CloudQuotaLockUnavailableException();
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

    public async Task<bool> UnblockSenderAsync(Guid blockerAccountId, Guid senderAccountId, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        return await db.ShareBlocks.Where(x => x.BlockerAccountId == blockerAccountId && x.BlockedAccountId == senderAccountId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task<IReadOnlyList<Guid>> ListBlockedSendersAsync(Guid blockerAccountId, CancellationToken cancellationToken)
    {
        await using var db = _contexts.CreateDbContext();
        return await db.ShareBlocks.Where(x => x.BlockerAccountId == blockerAccountId).OrderBy(x => x.CreatedUtc).Select(x => x.BlockedAccountId).Take(500).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> PurgeExpiredAsync(DateTimeOffset now, int maxOwners, CancellationToken cancellationToken)
    {
        List<Guid> owners;
        await using (var query = _contexts.CreateDbContext())
            owners = await query.AccountShares.Where(x => x.ExpiresUtc != null && x.ExpiresUtc <= now).Select(x => x.OwnerAccountId).Distinct()
                .Take(Math.Clamp(maxOwners, 1, 500)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var total = 0;
        foreach (var owner in owners)
        {
            total += await InQuotaTransactionAsync(async (db, vault, transaction) =>
            {
                // Mesma ordem das restantes operações: lock de quota do remetente, depois linhas, por último o contador global.
                if (!await SqlServerCloudQuotaAccounting.AcquireAccountLockAsync(vault, owner, cancellationToken, throwWhenBusy: true).ConfigureAwait(false)) return 0;
                var rows = await db.AccountShares.CountAsync(x => x.OwnerAccountId == owner && x.ExpiresUtc != null && x.ExpiresUtc <= now, cancellationToken).ConfigureAwait(false);
                var released = await DeleteExpiredAsync(db, owner, now, cancellationToken).ConfigureAwait(false);
                if (released > 0 && !await SqlServerCloudQuotaAccounting.TryApplyGlobalStorageDeltaAsync(vault, -released, null, cancellationToken).ConfigureAwait(false))
                    throw new CloudQuotaLockUnavailableException();
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return rows;
            }, cancellationToken).ConfigureAwait(false);
        }
        return total;
    }

    private static async Task<long> DeleteExpiredAsync(AuthDbContext db, Guid ownerAccountId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var bytes = await db.Database.SqlQueryRaw<long>($"SELECT COALESCE(SUM({ShareStorage.RowBytesSql}),0) AS [Value] FROM dbo.account_shares WHERE owner_account_id={{0}} AND expires_utc IS NOT NULL AND expires_utc<={{1}}", ownerAccountId, now)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        if (bytes == 0) return 0;
        await db.AccountShares.Where(x => x.OwnerAccountId == ownerAccountId && x.ExpiresUtc != null && x.ExpiresUtc <= now).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    private static Task<int> LockActiveAccountAsync(AuthDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        db.AccountsWithCurrentEmailProof().Where(account => account.AccountId == accountId && account.Status == AccountStatus.Active && account.DeletedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(account => account.AuthRevokedUtc, account => account.AuthRevokedUtc), cancellationToken);

    private static SharingIdentityRow Map(SharingIdentity i) => new()
    {
        AccountId = i.AccountId, SigningPublic = i.SigningPublicKey, EncapsulationPublic = i.EncapsulationPublicKey, KeyVersion = i.KeyVersion,
        SelfSignature = i.SelfSignature, CreatedUtc = i.CreatedUtc, WrappedPrivate = i.WrappedPrivate
    };

    private static AccountShareRow Map(StoredShare s) => new()
    {
        ShareId = s.ShareId, OwnerAccountId = s.OwnerAccountId, RecipientAccountId = s.RecipientAccountId, ItemType = s.ItemType, ItemVersion = s.ItemVersion,
        Format = s.Format, OwnerKeyVersion = s.OwnerKeyVersion, RecipientKeyVersion = s.RecipientKeyVersion, Enc = s.Enc, WrappedItemKey = s.WrappedItemKey,
        Nonce = s.Nonce, Payload = s.Payload, Signature = s.Signature, CreatedUtc = s.CreatedUtc, ExpiresUtc = s.ExpiresUtc, State = (byte)s.State, RevokedUtc = s.RevokedUtc, AcceptedUtc = s.AcceptedUtc
    };

    private static StoredShare Map(AccountShareRow r) => new(r.ShareId, r.OwnerAccountId, r.RecipientAccountId, r.ItemType, r.ItemVersion, r.Format,
        r.OwnerKeyVersion, r.RecipientKeyVersion, r.Enc, r.WrappedItemKey, r.Nonce, r.Payload, r.Signature, r.CreatedUtc, r.ExpiresUtc, (StoredShareState)r.State, r.RevokedUtc, r.AcceptedUtc);
}
