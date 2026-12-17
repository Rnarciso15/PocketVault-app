// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.Infrastructure.Feedback;

/// <summary>
/// Convite único ao feedback (ADR-0098). O marco «7 dias depois de verificar o email» é a prova durável do email
/// (<c>account_email_proofs.confirmed_utc</c>), logo não há trabalho agendado perdido nem gravação extra na verificação. A linha
/// do convite e a mensagem no outbox entram na <b>mesma transação</b>: ou os dois existem ou nenhum, e a chave primária (a conta)
/// torna o convite único mesmo com várias instâncias.
/// </summary>
public sealed class SqlServerFeedbackInvitationStore(string connectionString, SqlServerEmailOutbox outbox) : IFeedbackInvitationStore
{
    private readonly DbContextOptions<AuthDbContext> _options = new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options;

    public async Task<int> InviteDueAsync(DateTimeOffset now, FeedbackInvitationOptions settings, string publicOrigin, CancellationToken ct)
    {
        var due = now.AddDays(-settings.DelayDays);
        var oldest = new[] { settings.EligibleSince ?? now, now.AddDays(-settings.MaxAgeDays) }.Max();
        await using var read = new AuthDbContext(_options);
        var candidates = await (from account in read.AccountsWithCurrentEmailProof()
                                join proof in read.EmailProofs on account.AccountId equals proof.AccountId
                                where account.Status == AccountStatus.Active && account.DeletedUtc == null && account.EmailVerified
                                    && proof.ConfirmedUtc <= due && proof.ConfirmedUtc >= oldest
                                    && !read.FeedbackInvitations.Any(i => i.AccountId == account.AccountId)
                                orderby proof.ConfirmedUtc
                                select new { account.AccountId, Email = account.EmailNormalized })
            .Take(settings.BatchSize).ToListAsync(ct).ConfigureAwait(false);

        var queued = 0;
        foreach (var candidate in candidates)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            await using var db = new AuthDbContext(_options);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
            var email = candidate.Email;
            var deliverable = FeedbackAddress.IsSafeMailbox(email);
            db.FeedbackInvitations.Add(new FeedbackInvitationRow
            {
                AccountId = candidate.AccountId, TokenHash = SHA256.HashData(Convert.FromHexString(token)),
                // Um email que não passa a validação nunca é convidado, mas fica registado para não voltar a ser escolhido.
                State = deliverable ? "queued" : "declined", CreatedUtc = now, DeclinedUtc = deliverable ? null : now
            });
            try
            {
                if (deliverable)
                    await outbox.InsertAsync(db, candidate.AccountId, FeedbackEmailTemplates.Invitation(email!, publicOrigin, token), now, now.AddHours(24), ct)
                        .ConfigureAwait(false);
                await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                if (deliverable) queued++;
            }
            catch (Exception error) when (error is DbUpdateException or Microsoft.Data.SqlClient.SqlException)
            {
                // Outra instância convidou esta conta primeiro (chave primária): nada a fazer.
            }
            catch (InvalidOperationException)
            {
                // Fila cheia ou indisponível: nada foi gravado; a conta continua elegível no próximo ciclo.
                break;
            }
        }
        return queued;
    }

    public async Task<bool> DeclineAsync(string token, CancellationToken ct)
    {
        if (token is not { Length: 64 } || token.Any(c => !char.IsAsciiHexDigit(c))) return false;
        var hash = SHA256.HashData(Convert.FromHexString(token));
        await using var db = new AuthDbContext(_options);
        var now = DateTimeOffset.UtcNow;
        return await db.FeedbackInvitations.Where(i => i.TokenHash == hash && i.State == "queued")
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.State, "declined").SetProperty(i => i.DeclinedUtc, (DateTimeOffset?)now), ct)
            .ConfigureAwait(false) == 1;
    }

    public async Task<int> PurgeAsync(DateTimeOffset before, CancellationToken ct)
    {
        await using var db = new AuthDbContext(_options);
        var stale = await db.FeedbackInvitations.Where(i => i.CreatedUtc < before).OrderBy(i => i.CreatedUtc)
            .Select(i => i.AccountId).Take(500).ToListAsync(ct).ConfigureAwait(false);
        return stale.Count == 0 ? 0 : await db.FeedbackInvitations.Where(i => stale.Contains(i.AccountId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }
}
