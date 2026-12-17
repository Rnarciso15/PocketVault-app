// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Guarda apenas o hash do pedido e uma resposta pequena; nunca envelopes ou conteúdo do cofre.</summary>
public sealed class SqlServerIdempotencyStore(string connectionString) : IIdempotencyStore
{
    private readonly string _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

    public async Task<IdempotencyDecision> BeginAsync(Guid vaultId, Guid key, byte[] requestHash, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty || key == Guid.Empty || requestHash is not { Length: IdempotencyPolicy.RequestHashBytes })
            throw new ArgumentException("The idempotency request is malformed.");
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            var matching = db.Idempotency.Where(x => x.VaultId == vaultId && x.Key == key);
            // O UPDATE sem alteração conserva o lock de linha/intervalo até ao commit, incluindo chaves ausentes.
            var existing = await matching.ExecuteUpdateAsync(set => set.SetProperty(x => x.ResponseStatus, x => x.ResponseStatus),
                cancellationToken).ConfigureAwait(false);
            if (existing is < 0 or > 1) throw new IdempotencyUnavailableException();
            if (existing == 0)
            {
                var created = await db.Vaults.Where(x => x.VaultId == vaultId)
                    .Select(_ => (DateTimeOffset?)DateTimeOffset.UtcNow).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new IdempotencyUnavailableException();
                db.Idempotency.Add(new WriteIdempotencyRow
                {
                    VaultId = vaultId, Key = key, RequestHash = requestHash, CreatedUtc = created
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new(IdempotencyState.New);
            }

            var row = await matching.Select(x => new { x.RequestHash, x.ResponseStatus, x.ResponseBody })
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            bool same;
            try { same = CryptographicOperations.FixedTimeEquals(row.RequestHash, requestHash); }
            finally { CryptographicOperations.ZeroMemory(row.RequestHash); }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            if (!same) return new(IdempotencyState.Mismatch);
            return row.ResponseStatus == 0 ? new(IdempotencyState.InProgress)
                : new(IdempotencyState.Replay, row.ResponseStatus, row.ResponseBody);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsUnavailable(error)) { throw new IdempotencyUnavailableException(); }
    }

    public async Task CompleteAsync(Guid vaultId, Guid key, int status, byte[]? body, CancellationToken cancellationToken)
    {
        if (status is < 100 or > 599) throw new ArgumentOutOfRangeException(nameof(status));
        if (body is { Length: > IdempotencyPolicy.MaximumBodyBytes }) throw new ArgumentException("The stored response is too large.", nameof(body));
        try
        {
            await using var db = Context();
            await db.Idempotency.Where(x => x.VaultId == vaultId && x.Key == key && x.ResponseStatus == 0)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ResponseStatus, (short)status)
                    .SetProperty(x => x.ResponseBody, body), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsUnavailable(error)) { throw new IdempotencyUnavailableException(); }
    }

    public async Task AbandonAsync(Guid vaultId, Guid key, CancellationToken cancellationToken)
    {
        try
        {
            await using var db = Context();
            await db.Idempotency.Where(x => x.VaultId == vaultId && x.Key == key && x.ResponseStatus == 0)
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsUnavailable(error)) { throw new IdempotencyUnavailableException(); }
    }

    public async Task<int> PurgeAsync(TimeSpan olderThan, CancellationToken cancellationToken, int maximum = int.MaxValue)
    {
        if (olderThan < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(olderThan));
        if (maximum < 1) throw new ArgumentOutOfRangeException(nameof(maximum));
        var cutoff = DateTimeOffset.UtcNow - olderThan;
        try
        {
            await using var db = Context();
            var expired = db.Idempotency.Where(x => x.CreatedUtc < cutoff);
            if (maximum != int.MaxValue) expired = expired.OrderBy(x => x.CreatedUtc).Take(maximum);
            return await expired.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsUnavailable(error)) { throw new IdempotencyUnavailableException(); }
    }

    private VaultDbContext Context()
    {
        if (string.IsNullOrWhiteSpace(_connectionString)) throw new IdempotencyUnavailableException();
        return new(new DbContextOptionsBuilder<VaultDbContext>().UseSqlServer(_connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
    }
}
