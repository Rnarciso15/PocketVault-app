// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Guarda apenas o segredo TOTP já protegido e serializa decisões no registo da credencial.</summary>
public sealed class SqlServerTotpStore(string connectionString, Guid initialVaultId) : ITotpStore
{
    private readonly string _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

    public async Task<bool> CanBeginAsync(EnrollmentAuthority authority, CancellationToken cancellationToken)
    {
        if (initialVaultId == Guid.Empty) return false;
        await using var db = Context();
        if (authority is EnrollmentAuthority.Session session)
        {
            var sessionHash = SqlServerSessionTokenHash.TryHash(session.SessionToken);
            if (sessionHash is null) return false;
            try { return await IsActiveSessionAsync(db, session.AccountId, sessionHash, lockRow: false, cancellationToken).ConfigureAwait(false); }
            finally { CryptographicOperations.ZeroMemory(sessionHash); }
        }
        var owner = await FindOwnerAsync(db, cancellationToken).ConfigureAwait(false);
        return owner is null ? await IsBootstrapOpenAsync(db, cancellationToken).ConfigureAwait(false)
            : !await db.TotpCredentials.AnyAsync(x => x.AccountId == owner.Value, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid> CreateEnrollmentAsync(Guid? accountId, byte[] protectedSecret, CancellationToken cancellationToken)
    {
        ValidateSecret(protectedSecret);
        await using var db = Context();
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await db.Enrollments.Where(x => x.ExpiresUtc < DateTimeOffset.UtcNow.AddDays(-1))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var now = await ServerNowAsync(db, cancellationToken).ConfigureAwait(false);
        var id = NewRandomGuid();
        db.Enrollments.Add(new TotpEnrollmentRow { EnrollmentId = id, AccountId = accountId,
            SecretProtected = protectedSecret, ExpiresUtc = now.Add(TotpPolicy.EnrollmentLifetime) });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    public async Task<Guid> CreateRegistrationEnrollmentAsync(Guid registrationId, byte[] protectedSecret, CancellationToken cancellationToken)
    {
        if (registrationId == Guid.Empty) throw new ArgumentException("A registration ID is required.", nameof(registrationId));
        ValidateSecret(protectedSecret);
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var available = await db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), cancellationToken).ConfigureAwait(false);
        if (available != 1) throw new InvalidOperationException("The pending account registration is unavailable.");
        var now = await ServerNowAsync(db, cancellationToken).ConfigureAwait(false);
        var id = NewRandomGuid();
        db.Enrollments.Add(new TotpEnrollmentRow { EnrollmentId = id, RegistrationId = registrationId,
            SecretProtected = protectedSecret, ExpiresUtc = now.Add(TotpPolicy.EnrollmentLifetime) });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    public async Task<byte[]?> FindRegistrationEnrollmentSecretAsync(Guid registrationId, Guid enrollmentId, CancellationToken cancellationToken)
    {
        if (registrationId == Guid.Empty || enrollmentId == Guid.Empty) return null;
        await using var db = Context();
        return await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId && x.RegistrationId == registrationId
            && x.AccountId == null && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow
            && db.Registrations.Any(p => p.RegistrationId == registrationId && p.ConsumedUtc == null && p.ExpiresUtc > DateTimeOffset.UtcNow))
            .Select(x => x.SecretProtected).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]?> FindEnrollmentSecretAsync(Guid enrollmentId, EnrollmentAuthority authority, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var account = authority is EnrollmentAuthority.Session session ? session.AccountId : (Guid?)null;
        // Com sessão, o segredo só é entregue enquanto a própria sessão que autoriza a inscrição continuar válida.
        byte[]? sessionHash = null;
        if (authority is EnrollmentAuthority.Session authorizing)
        {
            sessionHash = SqlServerSessionTokenHash.TryHash(authorizing.SessionToken);
            if (sessionHash is null) return null;
        }
        try
        {
            var secret = await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId && x.ConsumedUtc == null
                && x.ExpiresUtc > DateTimeOffset.UtcNow && x.AccountId == account)
                .Select(x => x.SecretProtected).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (secret is null || sessionHash is null) return secret;
            if (!await IsActiveSessionAsync(db, account!.Value, sessionHash, lockRow: false, cancellationToken).ConfigureAwait(false))
            {
                CryptographicOperations.ZeroMemory(secret);
                return null;
            }
            return secret;
        }
        finally { if (sessionHash is not null) CryptographicOperations.ZeroMemory(sessionHash); }
    }

    public async Task<(string Token, AuthSession Session)?> ConfirmEnrollmentAsync(Guid enrollmentId, EnrollmentAuthority authority,
        long acceptedStep, CancellationToken cancellationToken)
    {
        if (initialVaultId == Guid.Empty || acceptedStep < 0) return null;
        var authorizingSessionHash = authority is EnrollmentAuthority.Session sessionAuthority
            ? SqlServerSessionTokenHash.TryHash(sessionAuthority.SessionToken)
            : null;
        if (authority is EnrollmentAuthority.Session && authorizingSessionHash is null) return null;
        var rawSessionToken = RandomNumberGenerator.GetBytes(32);
        var sessionTokenHash = SHA256.HashData(rawSessionToken);
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        byte[]? protectedSecret = null;
        try
        {
            // Ordem de locks: bootstrap, inscrição e credencial.
            if (await db.Bootstrap.Where(x => x.Singleton).ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), cancellationToken).ConfigureAwait(false) != 1)
                return null;
            var enrolledFor = authority is EnrollmentAuthority.Session session ? session.AccountId : (Guid?)null;
            var enrollment = db.Enrollments.Where(x => x.EnrollmentId == enrollmentId && x.AccountId == enrolledFor
                && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow);
            if (await enrollment.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false) != 1)
                return null;
            protectedSecret = await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId)
                .Select(x => x.SecretProtected).SingleAsync(cancellationToken).ConfigureAwait(false);
            Guid accountId;
            if (enrolledFor is { } authenticated)
            {
                // Conta bloqueada primeiro (UPDATE sem alteração, no lugar de UPDLOCK/HOLDLOCK) e só depois a sessão que autoriza.
                if (await db.Accounts.Where(x => x.AccountId == authenticated && x.Status == AccountStatus.Active)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.AuthRevokedUtc, x => x.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
                if (!await IsActiveSessionAsync(db, authenticated, authorizingSessionHash!, lockRow: true, cancellationToken).ConfigureAwait(false)) return null;
                accountId = authenticated;
            }
            else
            {
                var owner = await FindOwnerAsync(db, cancellationToken).ConfigureAwait(false);
                if (owner is null)
                {
                    if (!await IsBootstrapOpenAsync(db, cancellationToken).ConfigureAwait(false)) return null;
                    accountId = NewRandomGuid();
                    db.Accounts.Add(new AccountRow { AccountId = accountId, DisplayName = "Owner", Status = AccountStatus.Active });
                    db.Vaults.Add(new VaultRootRow { VaultId = initialVaultId });
                    db.Memberships.Add(new VaultMembershipRow { AccountId = accountId, VaultId = initialVaultId, Role = VaultRole.Owner });
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await db.Bootstrap.Where(x => x.Singleton).ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    if (await db.TotpCredentials.AnyAsync(x => x.AccountId == owner.Value, cancellationToken).ConfigureAwait(false)) return null;
                    accountId = owner.Value;
                }
            }
            var now = await ServerNowAsync(db, cancellationToken).ConfigureAwait(false);
            var changed = await db.TotpCredentials.Where(x => x.AccountId == accountId).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.SecretProtected, protectedSecret).SetProperty(x => x.ConfirmedUtc, now)
                .SetProperty(x => x.LastStep, acceptedStep).SetProperty(x => x.FailedAttempts, 0)
                .SetProperty(x => x.LockedUntil, (DateTimeOffset?)null), cancellationToken).ConfigureAwait(false);
            if (changed == 0)
            {
                db.TotpCredentials.Add(new TotpCredentialRow { AccountId = accountId, SecretProtected = protectedSecret,
                    ConfirmedUtc = now, LastStep = acceptedStep });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                db.ChangeTracker.Clear();
            }
            // Substituir o segundo fator com sessão revoga todo o acesso anterior da conta (incluindo a sessão que autorizou).
            if (authority is EnrollmentAuthority.Session)
                await AccountAccessRevocation.RevokeAsync(db, accountId, now, cancellationToken).ConfigureAwait(false);
            var expires = now.AddHours(8);
            db.WebSessions.Add(new WebSessionRow { TokenHash = sessionTokenHash, AccountId = accountId, CreatedUtc = now, ExpiresUtc = expires });
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (Convert.ToBase64String(rawSessionToken).TrimEnd('=').Replace('+', '-').Replace('/', '_'), new AuthSession(accountId, expires, now));
        }
        finally
        {
            if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret);
            if (authorizingSessionHash is not null) CryptographicOperations.ZeroMemory(authorizingSessionHash);
            CryptographicOperations.ZeroMemory(rawSessionToken);
            CryptographicOperations.ZeroMemory(sessionTokenHash);
        }
    }

    public Task<TotpAttempt> AttemptLegacyLoginAsync(Func<byte[], long?> findStep, CancellationToken cancellationToken) =>
        AttemptLoginCoreAsync(null, AccountKind.Legacy, findStep, cancellationToken);
    public Task<TotpAttempt> AttemptAccountLoginAsync(Guid accountId, Func<byte[], long?> findStep, CancellationToken cancellationToken) =>
        accountId == Guid.Empty ? Task.FromResult(new TotpAttempt(TotpAttemptOutcome.NotEnrolled, null))
            : AttemptLoginCoreAsync(accountId, AccountKind.WithPassword, findStep, cancellationToken);
    public Task<TotpAttempt> AttemptSessionAccountLoginAsync(Guid accountId, Func<byte[], long?> findStep, CancellationToken cancellationToken) =>
        accountId == Guid.Empty ? Task.FromResult(new TotpAttempt(TotpAttemptOutcome.NotEnrolled, null))
            : AttemptLoginCoreAsync(accountId, AccountKind.Any, findStep, cancellationToken);

    /// <summary>Que contas uma tentativa pode alcançar (o tipo é decidido pelo chamador, nunca pelo pedido anónimo).</summary>
    private enum AccountKind { WithPassword, Legacy, Any }

    private async Task<TotpAttempt> AttemptLoginCoreAsync(Guid? targetAccountId, AccountKind kind, Func<byte[], long?> findStep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findStep);
        if (targetAccountId is null && initialVaultId == Guid.Empty) return new(TotpAttemptOutcome.NotEnrolled, null);
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var credential = db.TotpCredentials.Where(c => db.Accounts.Any(a => a.AccountId == c.AccountId && a.Status == AccountStatus.Active
            && (targetAccountId != null
                ? a.AccountId == targetAccountId && (kind == AccountKind.Any || (kind == AccountKind.Legacy ? a.PasswordHash == null : a.PasswordHash != null))
                : a.PasswordHash == null && db.Memberships.Any(m => m.AccountId == a.AccountId && m.VaultId == initialVaultId && m.Role == VaultRole.Owner))));
        // O UPDATE sem alteração obtém o lock de escrita antes de ler o contador, também entre versões ADO/EF.
        if (await credential.ExecuteUpdateAsync(set => set.SetProperty(x => x.LastStep, x => x.LastStep), cancellationToken).ConfigureAwait(false) == 0)
            return new(TotpAttemptOutcome.NotEnrolled, null);
        var row = await credential.Select(x => new { x.AccountId, x.SecretProtected, x.LastStep, x.FailedAttempts,
            Locked = x.LockedUntil != null && x.LockedUntil > DateTimeOffset.UtcNow }).FirstAsync(cancellationToken).ConfigureAwait(false);
        long? step;
        try
        {
            if (row.Locked) return new(TotpAttemptOutcome.Locked, null);
            step = findStep(row.SecretProtected);
        }
        finally { CryptographicOperations.ZeroMemory(row.SecretProtected); }
        var selected = db.TotpCredentials.Where(x => x.AccountId == row.AccountId);
        if (step is { } matched && matched > row.LastStep)
        {
            // Sob o lock isto nunca deve falhar; se falhar (contador já avançado), o passo não vale: sem commit, tratado como repetição.
            if (await AcceptStepAsync(db, row.AccountId, matched, cancellationToken).ConfigureAwait(false) != 1)
                return new(TotpAttemptOutcome.Replay, null);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new(TotpAttemptOutcome.Signed, row.AccountId);
        }
        var failures = row.FailedAttempts + 1;
        var lockNow = failures >= TotpPolicy.MaximumFailures;
        if (lockNow)
            await selected.ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, 0)
                .SetProperty(x => x.LockedUntil, (DateTimeOffset?)DateTimeOffset.UtcNow.AddMinutes(TotpPolicy.LockDuration.TotalMinutes)), cancellationToken).ConfigureAwait(false);
        else
            await selected.ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, failures), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(lockNow ? TotpAttemptOutcome.LockedNow : step is not null ? TotpAttemptOutcome.Replay : TotpAttemptOutcome.WrongCode, null);
    }

    /// <summary>
    /// Aceita o passo TOTP e devolve as linhas alteradas. O predicado <c>LastStep &lt; step</c> garante, mesmo sem o lock da
    /// transação, que o contador só avança: um passo igual ou anterior altera 0 linhas.
    /// </summary>
    internal static Task<int> AcceptStepAsync(AuthDbContext db, Guid accountId, long step, CancellationToken cancellationToken) =>
        db.TotpCredentials.Where(x => x.AccountId == accountId && x.LastStep < step).ExecuteUpdateAsync(set => set.SetProperty(x => x.LastStep, step)
            .SetProperty(x => x.FailedAttempts, 0).SetProperty(x => x.LockedUntil, (DateTimeOffset?)null), cancellationToken);

    /// <summary>Ponto de extensão para os testes (interceptores EF que simulam uma corrida); nunca definido em produção.</summary>
    internal Action<DbContextOptionsBuilder<AuthDbContext>>? ConfigureContext { get; set; }

    private AuthDbContext Context()
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        ConfigureContext?.Invoke(options);
        return new AuthDbContext(options.Options);
    }
    private static Task<DateTimeOffset> ServerNowAsync(AuthDbContext db, CancellationToken ct) =>
        db.Bootstrap.Where(x => x.Singleton).Select(_ => DateTimeOffset.UtcNow).SingleAsync(ct);
    private Task<Guid?> FindOwnerAsync(AuthDbContext db, CancellationToken ct) => db.Memberships
        .Where(m => m.VaultId == initialVaultId && m.Role == VaultRole.Owner && db.Accounts.Any(a => a.AccountId == m.AccountId && a.Status == AccountStatus.Active))
        .OrderBy(m => m.AccountId).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync(ct);
    // Sessão Web viva da conta ativa. Com lockRow, o UPDATE sem alteração segura a linha da sessão até ao commit
    // (no lugar de UPDLOCK/HOLDLOCK), de modo que a revogação concorrente da sessão espera por esta decisão.
    private static async Task<bool> IsActiveSessionAsync(AuthDbContext db, Guid account, byte[] sessionHash, bool lockRow, CancellationToken ct)
    {
        var live = db.WebSessions.Where(x => x.AccountId == account && x.TokenHash == sessionHash && x.RevokedUtc == null
            && x.ExpiresUtc > DateTimeOffset.UtcNow && db.Accounts.Any(a => a.AccountId == account && a.Status == AccountStatus.Active));
        return lockRow
            ? await live.ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc), ct).ConfigureAwait(false) == 1
            : await live.AnyAsync(ct).ConfigureAwait(false);
    }
    private async Task<bool> IsBootstrapOpenAsync(AuthDbContext db, CancellationToken ct) =>
        !await db.Bootstrap.AnyAsync(x => x.Singleton && x.ConsumedUtc != null, ct).ConfigureAwait(false)
        && !await db.Accounts.AnyAsync(ct).ConfigureAwait(false)
        && !await db.Vaults.AnyAsync(x => x.VaultId == initialVaultId, ct).ConfigureAwait(false);
    private static void ValidateSecret(byte[] protectedSecret)
    {
        ArgumentNullException.ThrowIfNull(protectedSecret);
        if (protectedSecret.Length is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(protectedSecret));
    }
    private static Guid NewRandomGuid() => RandomIdentifier.NewGuid();
}
