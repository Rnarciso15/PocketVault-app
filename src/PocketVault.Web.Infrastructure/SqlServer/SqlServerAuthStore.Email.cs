// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Infrastructure.SqlServer;

// Tokens de email (verificar, repor password, alterar email) e alterações de password da conta.
// Todas as operações correm numa transação SERIALIZABLE que bloqueia primeiro a linha da conta (UPDATE sem alteração, no
// lugar de UPDLOCK/HOLDLOCK) e só depois lê/escreve tokens, provas e outbox, na mesma ordem em todos os caminhos. O
// pedido (CreateToken) e a aplicação (ApplyEmailToken) excluem-se assim por conta, e a revogação de acesso é atómica.
public sealed partial class SqlServerAuthStore
{
    public async Task<bool> CreateTokenAsync(Guid accountId, string purpose, string? targetEmail, byte[] tokenHash,
        DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken,
        TransactionalEmail message, TransactionalEmail? notice = null, string? expectedEmail = null,
        string? expectedPasswordHash = null, byte[]? recoveryCodeHash = null)
    {
        if (expectedEmail is null || tokenHash.Length != 32 || purpose is not ("verify" or "reset" or "change-email")
            || (purpose == "change-email" && (targetEmail is null || AccountEmail.Normalize(targetEmail) != targetEmail || targetEmail == expectedEmail))
            || (purpose != "change-email" && targetEmail is not null)
            || (recoveryCodeHash is not null && (recoveryCodeHash.Length != 32 || purpose != "change-email"))
            || expiresUtc <= now || expiresUtc - now > TimeSpan.FromMinutes(30)
            || purpose == "reset" && (string.IsNullOrWhiteSpace(expectedPasswordHash) || expectedPasswordHash.Length > 2048)
            // Sem password esperada nunca há correspondência (NULL não é igual a nada): recusa antes de tocar na base.
            || purpose == "change-email" && expectedPasswordHash is null) return false;
        var outbox = _emailOutbox ?? throw new InvalidOperationException("Email persistence is not configured.");
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);

        // Conta ativa com o email esperado (e, para reset/alteração, a password esperada), bloqueada primeiro.
        var account = db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.EmailNormalized == expectedEmail);
        if (purpose is "change-email" or "reset") account = account.Where(a => a.PasswordHash == expectedPasswordHash);
        if (await account.ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1)
            return false;
        // A reposição exige prova duradoura do email atual (não basta a flag), limite de 3 pedidos por hora e arrefecimento.
        if (purpose == "reset")
        {
            if (!await db.AccountsWithCurrentEmailProof().AnyAsync(a => a.AccountId == accountId, cancellationToken).ConfigureAwait(false)) return false;
            var hourAgo = now.AddHours(-1);
            if (await db.EmailTokens.CountAsync(t => t.AccountId == accountId && t.Purpose == "reset" && t.CreatedUtc >= hourAgo,
                    cancellationToken).ConfigureAwait(false) >= 3) return false;
        }
        var minuteAgo = now.AddMinutes(-1);
        if (await db.EmailTokens.AnyAsync(t => t.AccountId == accountId && t.Purpose == purpose && t.CreatedUtc > minuteAgo,
                cancellationToken).ConfigureAwait(false)) return false;

        if (recoveryCodeHash is not null
            && !await db.RecoveryCodes.AnyAsync(x => x.AccountId == accountId && x.CodeHash == recoveryCodeHash && x.ConsumedUtc == null,
                cancellationToken).ConfigureAwait(false)) return false;
        // Email de destino já usado por outra conta: sucesso neutro depois de validar os fatores; nada é alterado nem enviado
        // (a transação não é confirmada, logo o código de recuperação não é consumido).
        if (purpose == "change-email"
            && await db.Accounts.AnyAsync(a => a.EmailNormalized == targetEmail && a.AccountId != accountId, cancellationToken).ConfigureAwait(false))
            return true;
        if (recoveryCodeHash is not null
            && await db.RecoveryCodes.Where(x => x.AccountId == accountId && x.CodeHash == recoveryCodeHash && x.ConsumedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return false;

        await db.EmailTokens.Where(t => t.AccountId == accountId && t.Purpose == purpose && t.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false);
        var emailAtIssue = await db.Accounts.Where(a => a.AccountId == accountId).Select(a => a.EmailNormalized!)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        db.EmailTokens.Add(new AccountEmailTokenRow
        {
            TokenHash = tokenHash, AccountId = accountId, Purpose = purpose, EmailAtIssue = emailAtIssue,
            TargetEmail = targetEmail, CreatedUtc = now, ExpiresUtc = expiresUtc
        });
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        await outbox.InsertAsync(db, accountId, message, now, expiresUtc, cancellationToken).ConfigureAwait(false);
        // Aviso ao endereço antigo: best-effort (a ligação principal já está na fila e é o que conta).
        if (notice is not null)
            await outbox.TryInsertNoticeAsync(db, accountId, notice, now, now.AddHours(24), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<AccountEmailToken?> FindEmailTokenAsync(byte[] tokenHash, string purpose, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (tokenHash.Length != 32 || purpose is not ("verify" or "reset" or "change-email")) return null;
        await using var db = Context();
        var token = await db.EmailTokens.Where(t => t.TokenHash == tokenHash && t.Purpose == purpose && t.ConsumedUtc == null && t.ExpiresUtc > now)
            .Select(t => new AccountEmailToken(t.AccountId, purpose, t.TargetEmail, t.EmailAtIssue))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (token is null) return null;

        // Duas leituras separadas, sem transação: uma única junção seguraria locks partilhados sobre o token e a conta na
        // ordem oposta à transação de aplicação (conta primeiro) e produziria o deadlock já documentado.
        return await db.Accounts.AnyAsync(a => a.AccountId == token.AccountId && a.Status == AccountStatus.Active
            && a.EmailNormalized == token.Email, cancellationToken).ConfigureAwait(false) ? token : null;
    }

    // A contagem do teto (ver «verify» abaixo) lê várias linhas de accounts sob SERIALIZABLE; duas verificações de contas
    // diferentes em simultâneo podem produzir um deadlock em que uma é vítima. Repete-se: a transação desfeita não deixa nada.
    public Task<bool> ApplyEmailTokenAsync(byte[] tokenHash, string purpose, string? expectedHash, string? newHash,
        DateTimeOffset now, CancellationToken cancellationToken, TransactionalEmail? notice = null) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(
            () => ApplyEmailTokenOnceAsync(tokenHash, purpose, expectedHash, newHash, now, cancellationToken, notice), cancellationToken);

    /// <summary>
    /// O teto de contas conta só contas com o email verificado (ADR-0091 adenda (iii)): passar uma conta de «por verificar» a
    /// «verificada» ocupa uma vaga e é recusado quando as outras contas verificadas já a esgotam. O estado de emergência não bloqueia.
    /// </summary>
    /// <summary>
    /// Teto próprio das contas por verificar (ADR-0091 adenda 2026-11-18): conta em SQL, na mesma transação SERIALIZABLE e logo a
    /// seguir ao teto das verificadas (mesma ordem de locks), pelo que dois registos em simultâneo não o ultrapassam. A recusa é
    /// a mesma de qualquer outro teto (<c>null</c>), antes de qualquer consulta ao email.
    /// </summary>
    private async Task<bool> UnverifiedCeilingReachedAsync(AuthDbContext db, CancellationToken cancellationToken) =>
        await db.Accounts.AwaitingVerification().CountAsync(cancellationToken).ConfigureAwait(false) >= _maxUnverifiedAccounts;

    private static async Task<bool> CeilingAllowsVerificationAsync(AuthDbContext db, Guid accountId, CancellationToken cancellationToken)
    {
        var settings = await SqlServerBetaAccessStore.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
        return await db.Accounts.CountedAgainstCeiling().CountAsync(x => x.AccountId != accountId, cancellationToken).ConfigureAwait(false)
            < settings.MaxActiveAccounts;
    }

    private async Task<bool> ApplyEmailTokenOnceAsync(byte[] tokenHash, string purpose, string? expectedHash, string? newHash,
        DateTimeOffset now, CancellationToken cancellationToken, TransactionalEmail? notice)
    {
        var token = await FindEmailTokenAsync(tokenHash, purpose, now, cancellationToken).ConfigureAwait(false);
        if (token is null || (purpose == "reset" && (expectedHash is null || string.IsNullOrEmpty(newHash)))) return false;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var verificationEventId = Guid.NewGuid();

        // 1) Conta (bloqueada): ativa, com o email do emissor; na reposição, a password que o token viu e prova atual do email.
        IQueryable<AccountRow> accounts = purpose == "reset" ? db.AccountsWithCurrentEmailProof() : db.Accounts;
        accounts = accounts.Where(a => a.AccountId == token.AccountId && a.Status == AccountStatus.Active && a.EmailNormalized == token.Email);
        if (purpose == "reset") accounts = accounts.Where(a => a.PasswordHash == expectedHash);
        if (await accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1)
            return false;
        // 2) Token (bloqueado): continua por usar, válido e emitido para este email.
        if (await db.EmailTokens.Where(t => t.TokenHash == tokenHash && t.AccountId == token.AccountId && t.Purpose == purpose
                && t.EmailAtIssue == token.Email && t.ConsumedUtc == null && t.ExpiresUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.ConsumedUtc, t => t.ConsumedUtc), cancellationToken).ConfigureAwait(false) != 1)
            return false;
        // 3) O email de destino não pode ter sido tomado por outra conta entretanto.
        if (purpose == "change-email" && await db.Accounts.AnyAsync(a => a.EmailNormalized == token.TargetEmail && a.AccountId != token.AccountId,
                cancellationToken).ConfigureAwait(false)) return false;

        switch (purpose)
        {
            case "verify":
                var hadCurrentProof = await db.AccountsWithCurrentEmailProof().AnyAsync(a => a.AccountId == token.AccountId, cancellationToken).ConfigureAwait(false);
                var wasEmailVerified = await db.Accounts.Where(a => a.AccountId == token.AccountId).Select(a => a.EmailVerified)
                    .SingleAsync(cancellationToken).ConfigureAwait(false);
                if (!wasEmailVerified && !await CeilingAllowsVerificationAsync(db, token.AccountId, cancellationToken).ConfigureAwait(false))
                    return false;
                if (await db.Accounts.Where(a => a.AccountId == token.AccountId)
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailVerified, true), cancellationToken).ConfigureAwait(false) != 1)
                    throw new InvalidOperationException("Account email verification target disappeared.");
                await UpsertProofAsync(db, token.AccountId, token.Email, verificationEventId, "verify", now, cancellationToken).ConfigureAwait(false);
                await db.EmailTokens.Where(t => t.AccountId == token.AccountId && t.Purpose == "verify" && t.ConsumedUtc == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(t => t.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false);
                // Conta que já constava como verificada sem prova duradoura (herdada): a primeira prova revoga o acesso anterior.
                if (wasEmailVerified && !hadCurrentProof)
                    await AccountAccessRevocation.RevokeAsync(db, token.AccountId, now, cancellationToken).ConfigureAwait(false);
                break;
            case "reset":
                await db.Accounts.Where(a => a.AccountId == token.AccountId)
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.PasswordHash, newHash), cancellationToken).ConfigureAwait(false);
                await AccountAccessRevocation.RevokeAsync(db, token.AccountId, now, cancellationToken).ConfigureAwait(false);
                break;
            default:
                if (!await db.Accounts.AnyAsync(a => a.AccountId == token.AccountId && a.EmailVerified, cancellationToken).ConfigureAwait(false)
                    && !await CeilingAllowsVerificationAsync(db, token.AccountId, cancellationToken).ConfigureAwait(false))
                    return false;
                if (await db.Accounts.Where(a => a.AccountId == token.AccountId)
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailNormalized, token.TargetEmail).SetProperty(a => a.EmailVerified, true),
                        cancellationToken).ConfigureAwait(false) != 1)
                    throw new InvalidOperationException("Account email change target disappeared.");
                await UpsertProofAsync(db, token.AccountId, token.TargetEmail!, verificationEventId, "change-email", now, cancellationToken).ConfigureAwait(false);
                await AccountAccessRevocation.RevokeAsync(db, token.AccountId, now, cancellationToken).ConfigureAwait(false);
                break;
        }
        // Aviso best-effort: com a fila cheia, a revogação/alteração não pode falhar (seria um bloqueio de conta por DoS).
        if (notice is not null)
            await (_emailOutbox ?? throw new InvalidOperationException("Email persistence is not configured."))
                .TryInsertNoticeAsync(db, token.AccountId, notice, now, now.AddHours(24), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> ChangePasswordAsync(Guid accountId, string? expectedHash, string newHash, DateTimeOffset now,
        CancellationToken cancellationToken, TransactionalEmail? notice = null)
    {
        if (accountId == Guid.Empty || expectedHash is null || string.IsNullOrWhiteSpace(newHash) || newHash.Length > 2048) return false;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.PasswordHash == expectedHash)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.PasswordHash, newHash), cancellationToken).ConfigureAwait(false) != 1) return false;
        await AccountAccessRevocation.RevokeAsync(db, accountId, now, cancellationToken).ConfigureAwait(false);
        if (notice is not null)
            await (_emailOutbox ?? throw new InvalidOperationException("Email persistence is not configured."))
                .TryInsertNoticeAsync(db, accountId, notice, now, now.AddHours(24), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // A conta está bloqueada pela transação do chamador: o UPDATE e o INSERT seguintes não competem com outro escritor.
    private static async Task UpsertProofAsync(AuthDbContext db, Guid accountId, string email, Guid eventId, string method,
        DateTimeOffset now, CancellationToken ct)
    {
        if (await db.EmailProofs.Where(p => p.AccountId == accountId).ExecuteUpdateAsync(set => set
                .SetProperty(p => p.EmailNormalized, email).SetProperty(p => p.VerificationEventId, eventId)
                .SetProperty(p => p.Method, method).SetProperty(p => p.ConfirmedUtc, now), ct).ConfigureAwait(false) != 0) return;
        db.EmailProofs.Add(new AccountEmailProofRow
        {
            AccountId = accountId, EmailNormalized = email, VerificationEventId = eventId, Method = method, ConfirmedUtc = now
        });
        await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }
}
