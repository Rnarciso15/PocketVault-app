// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed partial class SqlServerAuthStore : IAuthStore, IAccountIdentityStore, IAccountPasskeyStore, IAccountRecoveryCodeStore, IAccountEmailStore, IUserStore<AccountIdentity>, IUserPasskeyStore<AccountIdentity>
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts;
    private readonly SqlServerEmailOutbox? _emailOutbox;
    private readonly int _maxUnverifiedAccounts = AccountLimitsOptions.DefaultMaxUnverifiedAccounts;
    private static readonly Func<AuthDbContext, byte[], CancellationToken, Task<AuthSession?>> ResolveSession =
        EF.CompileAsyncQuery((AuthDbContext db, byte[] digest, CancellationToken cancellationToken) =>
            db.WebSessions.Where(s => s.TokenHash == digest && s.RevokedUtc == null && s.ExpiresUtc > DateTimeOffset.UtcNow
                    && db.Accounts.Any(a => a.AccountId == s.AccountId && a.Status == AccountStatus.Active))
                .Select(s => new AuthSession(s.AccountId, s.ExpiresUtc, s.CreatedUtc)).SingleOrDefault());

    public SqlServerAuthStore(string connectionString)
    {
        _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 16);
    }

    public SqlServerAuthStore(string connectionString, SqlServerEmailOutbox emailOutbox) : this(connectionString) =>
        _emailOutbox = emailOutbox ?? throw new ArgumentNullException(nameof(emailOutbox));

    /// <summary>Teto próprio das contas por verificar (ADR-0091 adenda 2026-11-18); sem opções vale o valor por omissão (100).</summary>
    public SqlServerAuthStore(string connectionString, SqlServerEmailOutbox? emailOutbox, AccountLimitsOptions? limits) : this(connectionString)
    {
        _emailOutbox = emailOutbox;
        _maxUnverifiedAccounts = (limits ?? new AccountLimitsOptions()).Validate().MaxUnverifiedAccounts;
    }

    public void Dispose() { }

    public Task<IdentityResult> CreateAsync(AccountIdentity user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Failed());
    public Task<IdentityResult> UpdateAsync(AccountIdentity user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Failed());
    public Task<IdentityResult> DeleteAsync(AccountIdentity user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Failed());
    public Task<string> GetUserIdAsync(AccountIdentity user, CancellationToken cancellationToken) => Task.FromResult(user.AccountId.ToString("D"));
    public Task<string?> GetUserNameAsync(AccountIdentity user, CancellationToken cancellationToken) => Task.FromResult(user.EmailNormalized);
    public Task SetUserNameAsync(AccountIdentity user, string? userName, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<string?> GetNormalizedUserNameAsync(AccountIdentity user, CancellationToken cancellationToken) => Task.FromResult(user.EmailNormalized);
    public Task SetNormalizedUserNameAsync(AccountIdentity user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<AccountIdentity?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
        Guid.TryParseExact(userId, "D", out var id) ? FindByAccountIdAsync(id, cancellationToken) : Task.FromResult<AccountIdentity?>(null);

    public Task<AccountIdentity?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
        FindByEmailAsync(normalizedUserName, cancellationToken);

    public async Task AddOrUpdatePasskeyAsync(AccountIdentity user, UserPasskeyInfo passkey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(passkey);
        if (user.AccountId == Guid.Empty || passkey.CredentialId is not { Length: > 0 and <= 1024 } ||
            passkey.PublicKey is not { Length: > 0 and <= 65_536 }) throw new ArgumentException("Invalid passkey data.");
        var json = JsonSerializer.Serialize(passkey);
        var handle = System.Text.Encoding.UTF8.GetBytes(user.AccountId.ToString("D"));
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var updated = await db.IdentityPasskeys.Where(x => x.CredentialId == passkey.CredentialId && x.AccountId == user.AccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.PublicKey, passkey.PublicKey).SetProperty(x => x.UserHandle, handle)
                .SetProperty(x => x.SignCount, (long)passkey.SignCount).SetProperty(x => x.CredentialType, "public-key")
                .SetProperty(x => x.IdentityJson, json), cancellationToken).ConfigureAwait(false);
        if (updated == 0)
        {
            var now = await AccountServerNowAsync(db, user.AccountId, cancellationToken).ConfigureAwait(false);
            db.IdentityPasskeys.Add(new IdentityPasskeyRow { CredentialId = passkey.CredentialId, AccountId = user.AccountId,
                PublicKey = passkey.PublicKey, UserHandle = handle, SignCount = passkey.SignCount,
                IdentityJson = json, CreatedUtc = now });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IList<UserPasskeyInfo>> GetPasskeysAsync(AccountIdentity user, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var rows = await db.IdentityPasskeys.Where(x => x.AccountId == user.AccountId && x.IdentityJson != null)
            .Select(x => x.IdentityJson!).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(json => JsonSerializer.Deserialize<UserPasskeyInfo>(json)).OfType<UserPasskeyInfo>().ToList();
    }

    public async Task<AccountIdentity?> FindByPasskeyIdAsync(byte[] credentialId, CancellationToken cancellationToken)
    {
        if (credentialId is not { Length: > 0 and <= 1024 }) return null;
        await using var db = Context();
        return await (from p in db.IdentityPasskeys
            join a in db.Accounts on p.AccountId equals a.AccountId
            where p.CredentialId == credentialId && p.IdentityJson != null && a.Status == AccountStatus.Active
            select new AccountIdentity(a.AccountId, a.EmailNormalized, a.PasswordHash,
                db.TotpCredentials.Any(t => t.AccountId == a.AccountId))).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserPasskeyInfo?> FindPasskeyAsync(AccountIdentity user, byte[] credentialId, CancellationToken cancellationToken)
    {
        if (credentialId is not { Length: > 0 and <= 1024 }) return null;
        await using var db = Context();
        var json = await db.IdentityPasskeys.Where(x => x.CredentialId == credentialId && x.AccountId == user.AccountId && x.IdentityJson != null)
            .Select(x => x.IdentityJson).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return json is null ? null : JsonSerializer.Deserialize<UserPasskeyInfo>(json);
    }

    public async Task RemovePasskeyAsync(AccountIdentity user, byte[] credentialId, CancellationToken cancellationToken)
    {
        if (credentialId is not { Length: > 0 and <= 1024 }) return;
        await using var db = Context();
        await db.IdentityPasskeys.Where(x => x.CredentialId == credentialId && x.AccountId == user.AccountId)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (initialVaultId == Guid.Empty) return false;
        await using var db = Context();
        return await db.Bootstrap.AnyAsync(x => x.Singleton && x.ConsumedUtc == null
            && !db.Vaults.Any(v => v.VaultId == initialVaultId)
            && !db.Memberships.Any(m => m.VaultId == initialVaultId && m.Role == VaultRole.Owner), cancellationToken).ConfigureAwait(false);
    }

    public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) =>
        CreatePendingRegistrationAsync(initialVaultId, emailNormalized, passwordHash, now, expiresUtc, null, cancellationToken);

    public async Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, string? displayName, CancellationToken cancellationToken)
    {
        if (displayName is not null && !AccountDisplayName.IsValid(displayName)) return null;
        if (initialVaultId == Guid.Empty || AccountEmail.Normalize(emailNormalized) != emailNormalized ||
            string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > 2048 || expiresUtc <= now) return null;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await ReserveBootstrapAsync(db, cancellationToken).ConfigureAwait(false)
                || await db.Vaults.AnyAsync(x => x.VaultId == initialVaultId, cancellationToken).ConfigureAwait(false)
                || await db.Memberships.AnyAsync(x => x.VaultId == initialVaultId && x.Role == VaultRole.Owner, cancellationToken).ConfigureAwait(false)
                || await db.Accounts.AnyAsync(x => x.EmailNormalized == emailNormalized, cancellationToken).ConfigureAwait(false)) return null;
            var expired = db.Registrations.Where(x => x.ExpiresUtc <= now && x.ConsumedUtc == null);
            await db.Enrollments.Where(x => db.Registrations.Any(p => p.RegistrationId == x.RegistrationId && p.ExpiresUtc <= now && p.ConsumedUtc == null))
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await expired.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            var registrationId = NewRandomGuid(); var accountId = NewRandomGuid();
            db.Registrations.Add(new PendingRegistrationRow { RegistrationId = registrationId, AccountId = accountId,
                EmailNormalized = emailNormalized, PasswordHash = passwordHash, CreatedUtc = now, ExpiresUtc = expiresUtc, DisplayName = displayName });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new PendingAccountRegistration(registrationId, accountId, expiresUtc);
        }
        catch (Exception error) when (IsDuplicate(error)) { return null; }
    }

    public Task<PendingAccountRegistration?> CreateInvitedPendingRegistrationAsync(byte[] inviteCodeHash, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) =>
        CreateInvitedPendingRegistrationAsync(inviteCodeHash, emailNormalized, passwordHash, now, expiresUtc, null, cancellationToken);

    public async Task<PendingAccountRegistration?> CreateInvitedPendingRegistrationAsync(byte[] inviteCodeHash, string emailNormalized,
        string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, string? displayName, CancellationToken cancellationToken)
    {
        if (displayName is not null && !AccountDisplayName.IsValid(displayName)) return null;
        if (inviteCodeHash is not { Length: 32 } || AccountEmail.Normalize(emailNormalized) != emailNormalized ||
            string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > 2048 || expiresUtc <= now) return null;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = await SqlServerBetaAccessStore.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            if (settings.EmergencyStop
                || await db.Accounts.CountedAgainstCeiling().CountAsync(cancellationToken).ConfigureAwait(false) >= settings.MaxActiveAccounts
                || await UnverifiedCeilingReachedAsync(db, cancellationToken).ConfigureAwait(false)) return null;
            var inviteId = await db.Invites.Where(x => x.CodeHash == inviteCodeHash && x.UsedUtc == null && x.RevokedUtc == null && x.ExpiresUtc > now)
                .Select(x => (Guid?)x.InviteId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (inviteId is null || await db.Accounts.AnyAsync(x => x.EmailNormalized == emailNormalized, cancellationToken).ConfigureAwait(false)) return null;
            await db.Enrollments.Where(x => db.Registrations.Any(p => p.RegistrationId == x.RegistrationId && p.ExpiresUtc <= now && p.ConsumedUtc == null))
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Registrations.Where(x => x.ExpiresUtc <= now && x.ConsumedUtc == null).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            var registrationId = NewRandomGuid(); var accountId = NewRandomGuid();
            db.Registrations.Add(new PendingRegistrationRow { RegistrationId = registrationId, AccountId = accountId, InviteId = inviteId,
                EmailNormalized = emailNormalized, PasswordHash = passwordHash, CreatedUtc = now, ExpiresUtc = expiresUtc });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new PendingAccountRegistration(registrationId, accountId, expiresUtc);
        }
        catch (Exception error) when (IsDuplicate(error) || IsDeadlock(error)) { return null; }
    }

    /// <summary>
    /// Conclui um registo convidado: o convite é consumido por UPDATE condicional (uma linha) como primeira instrução da transação
    /// que cria conta, cofre, pertença e TOTP. Qualquer falha desfaz tudo e o convite continua utilizável.
    /// </summary>
    private async Task<Guid?> CompleteInvitedRegistrationAsync(Guid inviteId, Guid registrationId, Guid enrollmentId, long acceptedStep,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = Context();
        var pending = await db.Registrations.Where(x => x.RegistrationId == registrationId && x.InviteId == inviteId && x.ConsumedUtc == null && x.ExpiresUtc > now)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (pending is null) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        byte[]? protectedSecret = null;
        try
        {
            var accountId = pending.AccountId;
            if (await db.Invites.Where(x => x.InviteId == inviteId && x.UsedUtc == null && x.RevokedUtc == null && x.ExpiresUtc > now)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedUtc, (DateTimeOffset?)now)
                        .SetProperty(x => x.UsedByAccountId, (Guid?)accountId), cancellationToken).ConfigureAwait(false) != 1) return null;
            var settings = await SqlServerBetaAccessStore.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            if (settings.EmergencyStop
                || await db.Accounts.CountedAgainstCeiling().CountAsync(cancellationToken).ConfigureAwait(false) >= settings.MaxActiveAccounts
                || await UnverifiedCeilingReachedAsync(db, cancellationToken).ConfigureAwait(false)) return null;
            var available = db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null && x.ExpiresUtc > now);
            if (await available.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            if (await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId && x.RegistrationId == registrationId
                    && x.AccountId == null && x.ConsumedUtc == null && x.ExpiresUtc > now)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            protectedSecret = await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId).Select(x => x.SecretProtected)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            var vaultId = NewRandomGuid();
            db.Accounts.Add(new AccountRow { AccountId = accountId, CreatedUtc = now, DisplayName = pending.DisplayName ?? pending.EmailNormalized[..Math.Min(128, pending.EmailNormalized.Length)],
                Status = AccountStatus.Active, EmailNormalized = pending.EmailNormalized, PasswordHash = pending.PasswordHash });
            db.Vaults.Add(new VaultRootRow { VaultId = vaultId });
            db.Memberships.Add(new VaultMembershipRow { AccountId = accountId, VaultId = vaultId, Role = VaultRole.Owner });
            db.TotpCredentials.Add(new TotpCredentialRow { AccountId = accountId, SecretProtected = protectedSecret, ConfirmedUtc = now, LastStep = acceptedStep });
            db.BetaAudit.Add(new BetaAccessAuditRow { AuditId = Guid.NewGuid(), AtUtc = now, Action = "invite-consumed", InviteId = inviteId, CorrelationId = Guid.NewGuid() });
            if (await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false) != 5) return null;
            db.ChangeTracker.Clear();
            if (await db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return accountId;
        }
        catch (Exception error) when (IsDuplicate(error) || IsDeadlock(error)) { return null; }
        finally { if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret); }
    }

    public async Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (registrationId == Guid.Empty) return null;
        await using var db = Context();
        return await db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null && x.ExpiresUtc > now)
            .Select(x => new PendingAccountRegistration(x.RegistrationId, x.AccountId, x.ExpiresUtc))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep,
        Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (registrationId == Guid.Empty || enrollmentId == Guid.Empty || acceptedStep < 0) return null;
        await using var db = Context();
        var academic = await db.Registrations.AnyAsync(x => x.RegistrationId == registrationId && x.AcademicPlan != null, cancellationToken).ConfigureAwait(false);
        if (academic) return await CompleteAcademicRegistrationAsync(registrationId, enrollmentId, acceptedStep, now, cancellationToken).ConfigureAwait(false);
        var invited = await db.Registrations.Where(x => x.RegistrationId == registrationId).Select(x => x.InviteId)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (invited is { } invite)
            return await CompleteInvitedRegistrationAsync(invite, registrationId, enrollmentId, acceptedStep, now, cancellationToken).ConfigureAwait(false);
        if (initialVaultId == Guid.Empty) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        byte[]? protectedSecret = null;
        try
        {
            if (!await ReserveBootstrapAsync(db, cancellationToken).ConfigureAwait(false)) return null;
            var available = db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null && x.ExpiresUtc > now);
            if (await available.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            var pending = await available.SingleAsync(cancellationToken).ConfigureAwait(false);
            if (await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId && x.RegistrationId == registrationId
                    && x.AccountId == null && x.ConsumedUtc == null && x.ExpiresUtc > now)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            protectedSecret = await db.Enrollments.Where(x => x.EnrollmentId == enrollmentId).Select(x => x.SecretProtected)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            var accountId = pending.AccountId;
            db.Accounts.Add(new AccountRow { AccountId = accountId, CreatedUtc = now, DisplayName = pending.DisplayName ?? pending.EmailNormalized[..Math.Min(128, pending.EmailNormalized.Length)],
                Status = AccountStatus.Active, EmailNormalized = pending.EmailNormalized, PasswordHash = pending.PasswordHash });
            db.Vaults.Add(new VaultRootRow { VaultId = initialVaultId });
            db.Memberships.Add(new VaultMembershipRow { AccountId = accountId, VaultId = initialVaultId, Role = VaultRole.Owner });
            db.TotpCredentials.Add(new TotpCredentialRow { AccountId = accountId, SecretProtected = protectedSecret,
                ConfirmedUtc = now, LastStep = acceptedStep });
            if (await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false) != 4) return null;
            db.ChangeTracker.Clear();
            if (await db.Registrations.Where(x => x.RegistrationId == registrationId && x.ConsumedUtc == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1
                || await db.Bootstrap.Where(x => x.Singleton && x.ConsumedUtc == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return accountId;
        }
        catch (Exception error) when (IsDuplicate(error)) { return null; }
        finally { if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret); }
    }

    public async Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(emailNormalized) || AccountEmail.Normalize(emailNormalized) != emailNormalized) return null;
        await using var db = Context();
        return await db.Accounts.Where(a => a.EmailNormalized == emailNormalized && a.Status == AccountStatus.Active)
            .Select(a => new AccountIdentity(a.AccountId, a.EmailNormalized, a.PasswordHash,
                db.TotpCredentials.Any(t => t.AccountId == a.AccountId), a.EmailVerified)).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AccountIdentity?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        await using var db = Context();
        return await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active)
            .Select(a => new AccountIdentity(a.AccountId, a.EmailNormalized, a.PasswordHash,
                db.TotpCredentials.Any(t => t.AccountId == a.AccountId), a.EmailVerified)).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Prova duradoura do email atual da conta (comparação binária por bytes; ver <see cref="AuthDbContext.AccountsWithCurrentEmailProof"/>).</summary>
    public async Task<bool> HasCurrentEmailProofAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return false;
        await using var db = Context();
        return await db.AccountsWithCurrentEmailProof().AnyAsync(a => a.AccountId == accountId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> UpgradeLegacyAccountAsync(Guid accountId, Guid initialVaultId, string emailNormalized,
        string passwordHash, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || initialVaultId == Guid.Empty || AccountEmail.Normalize(emailNormalized) != emailNormalized ||
            string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > 2048) return false;
        await using var db = Context();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            if (await db.Accounts.Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.EmailNormalized == null && a.PasswordHash == null
                    && db.Memberships.Any(m => m.AccountId == a.AccountId && m.VaultId == initialVaultId && m.Role == VaultRole.Owner)
                    && db.TotpCredentials.Any(t => t.AccountId == a.AccountId) && !db.Accounts.Any(other => other.EmailNormalized == emailNormalized))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.EmailNormalized, emailNormalized).SetProperty(x => x.PasswordHash, passwordHash), cancellationToken).ConfigureAwait(false) != 1)
                return false;
            // A atribuição de email e password a uma conta legada invalida todo o acesso anterior (sem prova de email ainda).
            var now = await AccountServerNowAsync(db, accountId, cancellationToken).ConfigureAwait(false);
            await AccountAccessRevocation.RevokeAsync(db, accountId, now, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (IsDuplicate(error)) { return false; }
    }

    public async Task<Guid?> CreateLoginChallengeAsync(Guid accountId, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || expiresUtc <= now || expiresUtc - now > TimeSpan.FromMinutes(10)) return null;
        await using var db = Context();
        await db.LoginChallenges.Where(x => x.ExpiresUtc <= now || x.ConsumedUtc != null).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (!await db.Accounts.AnyAsync(a => a.AccountId == accountId && a.Status == AccountStatus.Active && a.PasswordHash != null
            && db.TotpCredentials.Any(t => t.AccountId == a.AccountId), cancellationToken).ConfigureAwait(false)) return null;
        var id = NewRandomGuid();
        db.LoginChallenges.Add(new AccountLoginChallengeRow { ChallengeId = id, AccountId = accountId, CreatedUtc = now, ExpiresUtc = expiresUtc });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    public async Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (challengeId == Guid.Empty) return null;
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (await db.LoginChallenges.Where(x => x.ChallengeId == challengeId && x.ConsumedUtc == null && x.ExpiresUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), cancellationToken).ConfigureAwait(false) != 1) return null;
        var account = await db.LoginChallenges.Where(x => x.ChallengeId == challengeId).Select(x => x.AccountId).SingleAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return account;
    }

    public async Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (challengeId == Guid.Empty) return null;
        await using var db = Context();
        return await db.LoginChallenges.Where(x => x.ChallengeId == challengeId && x.ConsumedUtc == null && x.ExpiresUtc > now)
            .Select(x => (Guid?)x.AccountId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return false;
        await using var db = Context();
        return await db.Accounts.AnyAsync(x => x.AccountId == accountId && x.Status == AccountStatus.Active, cancellationToken).ConfigureAwait(false);
    }

    private static Guid NewRandomGuid() => RandomIdentifier.NewGuid();

    public async Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        byte[] raw = RandomNumberGenerator.GetBytes(32);
        byte[] digest = SHA256.HashData(raw);
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            if (await db.Accounts.Where(x => x.AccountId == accountId && x.Status == AccountStatus.Active)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.AuthRevokedUtc, x => x.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;
            var now = await AccountServerNowAsync(db, accountId, cancellationToken).ConfigureAwait(false);
            var expires = now.AddHours(8);
            var row = new WebSessionRow { TokenHash = digest, AccountId = accountId, CreatedUtc = now, ExpiresUtc = expires };
            db.WebSessions.Add(row);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            db.Entry(row).State = EntityState.Detached;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_'), new AuthSession(accountId, expires, now));
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken)
    {
        if (!TryDigest(token, out var digest)) return null;
        try
        {
            await using var db = Context();
            return await ResolveSession(db, digest, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task RevokeSessionAsync(string token, CancellationToken cancellationToken)
    {
        if (!TryDigest(token, out var digest)) return;
        try
        {
            await using var db = Context();
            await db.WebSessions.Where(x => x.TokenHash == digest && x.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || !TryDigest(currentToken, out var digest)) return 0;
        try
        {
            await using var db = Context();
            return await db.WebSessions.Where(x => x.AccountId == accountId && x.TokenHash != digest && x.RevokedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task ReplaceRecoveryCodeHashesAsync(Guid accountId, IReadOnlyList<byte[]> hashes, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || hashes.Count != AccountRecoveryCodeService.CodeCount || hashes.Any(hash => hash.Length != 32))
            throw new ArgumentException("Recovery codes are invalid.", nameof(hashes));
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        await db.RecoveryCodes.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var now = await AccountServerNowAsync(db, accountId, cancellationToken).ConfigureAwait(false);
        db.RecoveryCodes.AddRange(hashes.Select(hash => new AccountRecoveryCodeRow { AccountId = accountId, CodeHash = hash, CreatedUtc = now }));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ConsumeRecoveryCodeAsync(Guid accountId, string code, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || code is not { Length: 43 }) return false;
        var bytes = System.Text.Encoding.ASCII.GetBytes(code);
        var digest = SHA256.HashData(bytes);
        CryptographicOperations.ZeroMemory(bytes);
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            var consumed = await db.RecoveryCodes.Where(x => x.AccountId == accountId && x.CodeHash == digest && x.ConsumedUtc == null
                    && db.Accounts.Any(a => a.AccountId == accountId && a.Status == AccountStatus.Active))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false) == 1;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return consumed;
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<bool> RestoreRecentlyConsumedRecoveryCodeAsync(Guid accountId, string code, DateTimeOffset consumedNotBefore,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || code is not { Length: 43 }) return false;
        var bytes = System.Text.Encoding.ASCII.GetBytes(code);
        var digest = SHA256.HashData(bytes);
        CryptographicOperations.ZeroMemory(bytes);
        try
        {
            await using var db = Context();
            return await db.RecoveryCodes.Where(x => x.AccountId == accountId && x.CodeHash == digest && x.ConsumedUtc != null
                    && x.ConsumedUtc >= consumedNotBefore
                    && db.Accounts.Any(a => a.AccountId == accountId && a.Status == AccountStatus.Active))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)null), cancellationToken).ConfigureAwait(false) == 1;
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return await db.Memberships.AnyAsync(m => m.AccountId == accountId && m.VaultId == vaultId && m.Role == VaultRole.Owner
            && db.Accounts.Any(a => a.AccountId == m.AccountId && a.Status == AccountStatus.Active), cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid?> FindOwnedVaultIdAsync(Guid accountId, Guid preferredVaultId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        await using var db = Context();
        var owned = await db.Memberships.Where(m => m.AccountId == accountId && m.Role == VaultRole.Owner
                && db.Accounts.Any(a => a.AccountId == m.AccountId && a.Status == AccountStatus.Active))
            .Select(m => m.VaultId).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (owned.Count == 0) return null;
        return owned.Contains(preferredVaultId) ? preferredVaultId : owned.Order().First();
    }

    public async Task<bool> HasAnyOwnerAccessAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return false;
        await using var db = Context();
        return await db.Memberships.AnyAsync(m => m.AccountId == accountId && m.Role == VaultRole.Owner
            && db.Accounts.Any(a => a.AccountId == m.AccountId && a.Status == AccountStatus.Active), cancellationToken).ConfigureAwait(false);
    }

    private AuthDbContext Context() => _contexts.CreateDbContext();
    private static async Task<bool> ReserveBootstrapAsync(AuthDbContext db, CancellationToken ct) =>
        await db.Bootstrap.Where(x => x.Singleton && x.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), ct).ConfigureAwait(false) == 1;
    private static Task<DateTimeOffset> AccountServerNowAsync(AuthDbContext db, Guid account, CancellationToken ct) =>
        db.Accounts.Where(x => x.AccountId == account).Select(_ => DateTimeOffset.UtcNow).SingleAsync(ct);
    // Desembrulha também a InvalidOperationException da estratégia de execução do EF: sem isso uma vítima de deadlock numa confirmação
    // de registo concorrente escapava como erro 500 em vez de recusa segura (a transação já foi desfeita pelo servidor).
    private static bool IsDeadlock(Exception error) => SqlServerStoreFailures.IsDeadlock(error);
    private static bool IsDuplicate(Exception error) => error is SqlException { Number: 2601 or 2627 }
        or DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } };
    private static bool TryDigest(string token, out byte[] digest)
    {
        digest = [];
        if (string.IsNullOrWhiteSpace(token) || token.Length > 256) return false;
        byte[] raw;
        try { raw = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + new string('=', (4 - token.Length % 4) % 4)); }
        catch (FormatException) { return false; }
        try { digest = SHA256.HashData(raw); return true; }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }
}
