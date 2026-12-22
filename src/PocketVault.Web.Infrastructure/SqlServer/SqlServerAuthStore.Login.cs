// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

// Passkeys ligadas a sessão, login em dois passos (password -> fator) e sessões legadas.
// Cada operação bloqueia primeiro a linha da conta com um UPDATE sem alteração sob SERIALIZABLE (no lugar de
// UPDLOCK/HOLDLOCK, ADR-0066) e só depois toca nas linhas dependentes, na mesma ordem das alterações de credenciais que
// revogam o acesso (reposição de password, alteração de email), para que as duas famílias se excluam.
public sealed partial class SqlServerAuthStore
{
    public async Task<bool> AddPasskeyForSessionAsync(AccountIdentity user, UserPasskeyInfo passkey, string sessionToken,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(passkey);
        if (user.AccountId == Guid.Empty || passkey.CredentialId is not { Length: > 0 and <= 1024 }
            || passkey.PublicKey is not { Length: > 0 and <= 65_536 }) return false;
        var sessionHash = SqlServerSessionTokenHash.TryHash(sessionToken);
        if (sessionHash is null) return false;
        var json = JsonSerializer.Serialize(passkey);
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            try
            {
                if (await db.Accounts.Where(a => a.AccountId == user.AccountId && a.Status == AccountStatus.Active)
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return false;
                // A sessão que autoriza o registo tem de continuar viva (e não revogada) até ao commit.
                if (await db.WebSessions.Where(x => x.AccountId == user.AccountId && x.TokenHash == sessionHash && x.RevokedUtc == null
                        && x.ExpiresUtc > DateTimeOffset.UtcNow)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return false;
                var now = await AccountServerNowAsync(db, user.AccountId, cancellationToken).ConfigureAwait(false);
                db.IdentityPasskeys.Add(new IdentityPasskeyRow
                {
                    CredentialId = passkey.CredentialId, AccountId = user.AccountId, PublicKey = passkey.PublicKey,
                    UserHandle = System.Text.Encoding.UTF8.GetBytes(user.AccountId.ToString("D")), SignCount = passkey.SignCount,
                    CredentialType = "public-key", CreatedUtc = now, IdentityJson = json
                });
                await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception error) when (IsDuplicate(error)) { return false; }
        }
        finally { CryptographicOperations.ZeroMemory(sessionHash); }
    }

    public async Task<(string Token, AuthSession Session)?> UpdatePasskeyAndCreateSessionAsync(AccountIdentity user,
        UserPasskeyInfo passkey, Guid challengeId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(passkey);
        if (user.AccountId == Guid.Empty || challengeId == Guid.Empty || passkey.CredentialId is not { Length: > 0 and <= 1024 }
            || passkey.PublicKey is not { Length: > 0 and <= 65_536 }) return null;
        var json = JsonSerializer.Serialize(passkey);
        var handle = System.Text.Encoding.UTF8.GetBytes(user.AccountId.ToString("D"));
        var raw = RandomNumberGenerator.GetBytes(32);
        var digest = SHA256.HashData(raw);
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            if (await db.Accounts.Where(a => a.AccountId == user.AccountId && a.Status == AccountStatus.Active)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            var account = await db.Accounts.Where(a => a.AccountId == user.AccountId)
                .Select(a => new { a.AuthRevokedUtc, Now = DateTimeOffset.UtcNow }).SingleAsync(cancellationToken).ConfigureAwait(false);
            var lastRevocation = account.AuthRevokedUtc;

            // O desafio tem de ter sido consumido por uma cerimónia de autenticação concluída depois da última revogação
            // de autenticação da conta; é apagado aqui, pelo que uma cerimónia só cria uma sessão.
            var challenge = db.PasskeyChallenges.Where(x => x.ChallengeId == challengeId && x.Purpose == PasskeyCeremonyPurpose.Authentication
                && x.AccountId == null && x.ConsumedUtc != null && x.ExpiresUtc > account.Now
                && (lastRevocation == null || x.CreatedUtc > lastRevocation));
            if (await challenge.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), cancellationToken).ConfigureAwait(false) != 1)
                return null;
            if (await db.IdentityPasskeys.Where(x => x.CredentialId == passkey.CredentialId && x.AccountId == user.AccountId && x.IdentityJson != null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.PublicKey, passkey.PublicKey).SetProperty(x => x.UserHandle, handle)
                    .SetProperty(x => x.SignCount, (long)passkey.SignCount).SetProperty(x => x.CredentialType, "public-key")
                    .SetProperty(x => x.IdentityJson, json), cancellationToken).ConfigureAwait(false) != 1) return null;
            if (await db.PasskeyChallenges.Where(x => x.ChallengeId == challengeId && x.ConsumedUtc != null)
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1) return null;
            var expires = account.Now.AddHours(8);
            db.WebSessions.Add(new WebSessionRow { TokenHash = digest, AccountId = user.AccountId, CreatedUtc = account.Now, ExpiresUtc = expires });
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_'), new AuthSession(user.AccountId, expires, account.Now));
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<(string Token, AuthSession Session)?> CreateLegacySessionAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        var raw = RandomNumberGenerator.GetBytes(32);
        var digest = SHA256.HashData(raw);
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            // Só contas legadas (sem password): quem já migrou para email/password não pode voltar por este caminho.
            if (await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.PasswordHash == null)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            var now = await AccountServerNowAsync(db, accountId, cancellationToken).ConfigureAwait(false);
            var expires = now.AddHours(8);
            db.WebSessions.Add(new WebSessionRow { TokenHash = digest, AccountId = accountId, CreatedUtc = now, ExpiresUtc = expires });
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_'), new AuthSession(accountId, expires, now));
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<Guid?> CreatePasswordLoginChallengeAsync(Guid accountId, string expectedPasswordHash,
        DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || string.IsNullOrWhiteSpace(expectedPasswordHash) || expectedPasswordHash.Length > 2048
            || expiresUtc <= now || expiresUtc - now > TimeSpan.FromMinutes(10)) return null;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        // O desafio só nasce se a password verificada ainda for a da conta (uma reposição concorrente invalida-o).
        if (await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.PasswordHash == expectedPasswordHash)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1
            || !await db.TotpCredentials.AnyAsync(t => t.AccountId == accountId, cancellationToken).ConfigureAwait(false)) return null;
        await db.LoginChallenges.Where(x => x.AccountId == accountId && (x.ExpiresUtc <= now || x.ConsumedUtc != null))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var id = NewRandomGuid();
        db.LoginChallenges.Add(new AccountLoginChallengeRow { ChallengeId = id, AccountId = accountId, CreatedUtc = now, ExpiresUtc = expiresUtc });
        await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    public Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now,
        CancellationToken cancellationToken) => CompleteLoginChallengeCoreAsync(challengeId, null, now, cancellationToken);

    public async Task<(string Token, AuthSession Session)?> CompleteRecoveryLoginChallengeAsync(Guid challengeId,
        byte[] recoveryCodeHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (recoveryCodeHash is not { Length: 32 }) return null;
        return await CompleteLoginChallengeCoreAsync(challengeId, recoveryCodeHash, now, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(string Token, AuthSession Session)?> CompleteLoginChallengeCoreAsync(Guid challengeId,
        byte[]? recoveryCodeHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (challengeId == Guid.Empty) return null;
        await using var db = Context();
        var owner = await db.LoginChallenges.Where(x => x.ChallengeId == challengeId && x.ConsumedUtc == null && x.ExpiresUtc > now)
            .Select(x => (Guid?)x.AccountId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (owner is not { } accountId) return null;
        var raw = RandomNumberGenerator.GetBytes(32);
        var digest = SHA256.HashData(raw);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            // A conta é bloqueada antes do desafio, como nas alterações de credenciais que o invalidam.
            if (await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.PasswordHash != null
                    && db.TotpCredentials.Any(t => t.AccountId == accountId))
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            if (await db.LoginChallenges.Where(x => x.ChallengeId == challengeId && x.AccountId == accountId && x.ConsumedUtc == null && x.ExpiresUtc > now)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            // O código de recuperação e o desafio são consumidos juntos: sem um, a transação desfaz o outro.
            if (recoveryCodeHash is not null && await db.RecoveryCodes.Where(x => x.AccountId == accountId && x.CodeHash == recoveryCodeHash && x.ConsumedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            var expires = now.Add(AuthSessionPolicy.SessionLifetime);
            db.WebSessions.Add(new WebSessionRow { TokenHash = digest, AccountId = accountId, CreatedUtc = now, ExpiresUtc = expires });
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_'), new AuthSession(accountId, expires, now));
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(digest); }
    }
}
