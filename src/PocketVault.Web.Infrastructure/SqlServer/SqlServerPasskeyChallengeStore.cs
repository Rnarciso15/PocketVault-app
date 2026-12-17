// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed class SqlServerPasskeyChallengeStore(SqlServerConnectionProvider provider) : IPasskeyChallengeStore
{
    private readonly string _connectionString = provider?.ConnectionString ?? throw new ArgumentNullException(nameof(provider));

    public async Task<bool> CreateAsync(PasskeyChallenge challenge, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        if (challenge.ChallengeId == Guid.Empty || !Enum.IsDefined(challenge.Purpose) || challenge.StateJson.Length is < 1 or > 64_000 ||
            challenge.ExpiresUtc <= now ||
            (challenge.Purpose == PasskeyCeremonyPurpose.Registration) != challenge.AccountId.HasValue) return false;
        byte[] challengeNonce = RandomNumberGenerator.GetBytes(32);
        try
        {
            await using var db = CreateContext();
            // Os desafios consumidos ficam até expirarem: o login por passkey reconhece-os como prova de uma cerimónia
            // concluída depois da última revogação de autenticação da conta (accounts.auth_revoked_utc).
            await db.PasskeyChallenges.Where(x => x.ExpiresUtc <= now)
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            // created_utc vem do relógio do servidor, o mesmo que grava auth_revoked_utc.
            var created = await db.Bootstrap.Select(_ => DateTimeOffset.UtcNow).SingleAsync(cancellationToken).ConfigureAwait(false);
            db.PasskeyChallenges.Add(new PasskeyChallengeRow
            {
                CreatedUtc = created,
                ChallengeId = challenge.ChallengeId,
                Challenge = challengeNonce,
                Purpose = challenge.Purpose,
                OptionsJson = JsonSerializer.Serialize(new StoredState(challenge.StateJson)),
                AccountId = challenge.AccountId,
                ExpiresUtc = challenge.ExpiresUtc
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 }) { return false; }
        catch (Exception exception) when (SqlServerStoreFailures.IsUnavailable(exception)) { throw new PasskeyChallengeUnavailableException(); }
        finally { CryptographicOperations.ZeroMemory(challengeNonce); }
    }

    public async Task<PasskeyChallenge?> ConsumeAsync(Guid challengeId, PasskeyCeremonyPurpose purpose, Guid? accountId,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (challengeId == Guid.Empty || !Enum.IsDefined(purpose) || (purpose == PasskeyCeremonyPurpose.Registration) != accountId.HasValue) return null;
        try
        {
            await using var db = CreateContext();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
            var changed = await db.PasskeyChallenges.Where(x => x.ChallengeId == challengeId && x.Purpose == purpose
                    && x.ConsumedUtc == null && x.ExpiresUtc > now && x.AccountId == accountId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false);
            if (changed != 1) return null;

            // O UPDATE conserva o lock até ao commit; nenhum segundo consumidor pode obter este estado.
            var row = await db.PasskeyChallenges.Where(x => x.ChallengeId == challengeId)
                .Select(x => new { x.OptionsJson, x.AccountId, x.ExpiresUtc }).SingleAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(row.OptionsJson);
            var stateJson = document.RootElement.GetProperty(nameof(StoredState.State)).GetString();
            if (string.IsNullOrWhiteSpace(stateJson)) return null;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new PasskeyChallenge(challengeId, row.AccountId, purpose, stateJson, row.ExpiresUtc);
        }
        catch (Exception exception) when (SqlServerStoreFailures.IsUnavailable(exception)) { throw new PasskeyChallengeUnavailableException(); }
    }

    private AuthDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString)) throw new PasskeyChallengeUnavailableException();
        return new(new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
    }

    private sealed record StoredState(string State);
}
