// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.Infrastructure.Administration;

public sealed class SqlServerAdminIdentityStore : IAdminIdentityStore
{
    private static readonly TimeSpan IdleLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromHours(8);
    private readonly string _connectionString;
    private readonly IAdminTotpSecretProtector _protector;
    private readonly TimeProvider _clock;
    private readonly PasswordHasher<object> hasher = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = 310_000
    }));
    private readonly object hashOwner = new();
    private readonly string dummyHash;

    public SqlServerAdminIdentityStore(SqlServerConnectionProvider provider, IAdminTotpSecretProtector protector, TimeProvider clock)
    {
        _connectionString = provider?.ConnectionString ?? throw new ArgumentNullException(nameof(provider));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        dummyHash = hasher.HashPassword(hashOwner, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    public async Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct)
    {
        var normalized = NormalizeLogin(login);
        if (normalized is null || string.IsNullOrEmpty(password) || password.Length > 128) return null;
        try
        {
            await using var db = Context();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            // O UPDATE sem alteração bloqueia a linha do administrador até ao commit: tentativas em série.
            var present = await db.Principals.Where(x => x.LoginNormalized == normalized)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, x => x.FailedAttempts), ct).ConfigureAwait(false);
            var principal = present == 0 ? null : await db.Principals.Where(x => x.LoginNormalized == normalized)
                .Select(x => new Credentials(x.AdministratorId, x.PasswordHash, x.TotpSecretProtected, x.LastTotpStep, x.FailedAttempts, x.LockedUntilUtc))
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (principal is null)
            {
                hasher.VerifyHashedPassword(hashOwner, dummyHash, password);
                await AuditAsync(db, null, "login_failed", _clock.GetUtcNow(), ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return null;
            }

            var id = principal.AdministratorId;
            var now = _clock.GetUtcNow();
            if (principal.LockedUntilUtc is { } locked && locked > now)
            {
                hasher.VerifyHashedPassword(hashOwner, dummyHash, password);
                await AuditAsync(db, id, "login_locked", now, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return null;
            }
            var verified = hasher.VerifyHashedPassword(hashOwner, principal.PasswordHash, password) != PasswordVerificationResult.Failed;
            var step = verified ? VerifyStep(principal.TotpSecretProtected, code, now) : null;
            if (step is null || step <= principal.LastTotpStep)
            {
                await RecordFailureAsync(db, id, principal.LockedUntilUtc is { } expired && expired <= now ? 0 : principal.FailedAttempts, now, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return null;
            }

            var bytes = RandomNumberGenerator.GetBytes(32);
            var token = Base64Url(bytes);
            var tokenHash = SHA256.HashData(bytes);
            CryptographicOperations.ZeroMemory(bytes);
            // Sob o lock não falha; se falhar (contador já avançado), sem commit: o código não vale.
            if (await AcceptStepAsync(db, id, step.Value, now, ct).ConfigureAwait(false) != 1) return null;
            db.Sessions.Add(new AdminSessionRow
            {
                TokenHash = tokenHash, AdministratorId = id, CreatedUtc = now, LastSeenUtc = now,
                ExpiresUtc = now + AbsoluteLifetime, MfaUtc = now
            });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await AuditAsync(db, id, "login_success", now, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return token;
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
    }

    public async Task<AdminSession?> ResolveAsync(string token, CancellationToken ct)
    {
        if (!TryHashToken(token, out var hash)) return null;
        try
        {
            await using var db = Context();
            var now = _clock.GetUtcNow();
            var idleCutoff = now - IdleLifetime;
            var touched = await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null && s.ExpiresUtc > now
                    && s.LastSeenUtc > idleCutoff && s.CreatedUtc <= now && s.LastSeenUtc <= now && s.MfaUtc <= now
                    && db.Principals.Any(p => p.AdministratorId == s.AdministratorId))
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastSeenUtc, now), ct).ConfigureAwait(false);
            if (touched == 0) return null;

            // A leitura repete as condições de validade: uma sessão que expirou ou foi revogada entre o toque e a leitura
            // nunca é devolvida.
            var session = await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null && s.ExpiresUtc > now)
                .Select(s => new { s.AdministratorId, s.CreatedUtc, s.LastSeenUtc, s.ExpiresUtc, s.MfaUtc })
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (session is null) return null;
            var permissions = await db.Principals.Where(p => p.AdministratorId == session.AdministratorId)
                .Select(p => (int?)p.Permissions).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            return new AdminSession(session.AdministratorId, permissions is { } value ? (AdminPermission)value : AdminPermission.AdminRead,
                session.CreatedUtc, session.LastSeenUtc, session.ExpiresUtc, session.MfaUtc);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
    }

    public async Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct)
    {
        if (!TryHashToken(token, out var hash) || string.IsNullOrEmpty(password) || password.Length > 128) return false;
        try
        {
            await using var db = Context();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var now = _clock.GetUtcNow();
            var idleCutoff = now - IdleLifetime;
            var id = await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null && s.ExpiresUtc > now
                    && s.LastSeenUtc > idleCutoff && s.CreatedUtc <= now && s.LastSeenUtc <= now && s.MfaUtc <= now)
                .Select(s => (Guid?)s.AdministratorId).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (id is not { } administratorId) return false;

            // Mesma exclusão do login: duas confirmações com o mesmo código não passam em simultâneo.
            await db.Principals.Where(x => x.AdministratorId == administratorId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, x => x.FailedAttempts), ct).ConfigureAwait(false);
            var principal = await db.Principals.Where(x => x.AdministratorId == administratorId)
                .Select(x => new Credentials(x.AdministratorId, x.PasswordHash, x.TotpSecretProtected, x.LastTotpStep, x.FailedAttempts, x.LockedUntilUtc))
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (principal is null) return false;
            if (!await db.Sessions.AnyAsync(s => s.TokenHash == hash && s.AdministratorId == administratorId && s.RevokedUtc == null
                    && s.ExpiresUtc > now && s.LastSeenUtc > idleCutoff && s.CreatedUtc <= now && s.LastSeenUtc <= now && s.MfaUtc <= now, ct).ConfigureAwait(false))
                return false;
            if (principal.LockedUntilUtc is { } locked && locked > now) return false;

            var verified = hasher.VerifyHashedPassword(hashOwner, principal.PasswordHash, password) != PasswordVerificationResult.Failed;
            var step = verified ? VerifyStep(principal.TotpSecretProtected, code, now) : null;
            if (step is null || step <= principal.LastTotpStep)
            {
                await RecordFailureAsync(db, administratorId, principal.LockedUntilUtc is { } expired && expired <= now ? 0 : principal.FailedAttempts, now, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return false;
            }
            if (await AcceptStepAsync(db, administratorId, step.Value, now, ct).ConfigureAwait(false) != 1) return false;
            await db.Sessions.Where(s => s.TokenHash == hash)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.MfaUtc, now).SetProperty(s => s.LastSeenUtc, now), ct).ConfigureAwait(false);
            await AuditAsync(db, administratorId, "step_up_success", now, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        if (!TryHashToken(token, out var hash)) return;
        try
        {
            await using var db = Context();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var now = _clock.GetUtcNow();
            var principalId = await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null)
                .Select(s => (Guid?)s.AdministratorId).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            var revoked = await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
            // Só quem efetivamente revoga regista a auditoria; revogações concorrentes não duplicam.
            if (revoked == 1 && principalId is { } id) await AuditAsync(db, id, "session_revoked", now, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
    }

    public async Task RevokeAllAsync(Guid administratorId, string operatorId, string reason, CancellationToken ct)
    {
        ValidateOperator(operatorId, reason);
        try
        {
            await using var db = Context();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var now = _clock.GetUtcNow();
            var present = await db.Principals.Where(x => x.AdministratorId == administratorId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, x => x.FailedAttempts), ct).ConfigureAwait(false);
            if (present == 0) return;
            await db.Sessions.Where(s => s.AdministratorId == administratorId && s.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
            await AuditAsync(db, administratorId, "all_sessions_revoked", now, ct, operatorId, reason).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
    }

    public async Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct)
    {
        var eventName = eventType.ToPersistedName();
        if (correlationId == Guid.Empty) throw new ArgumentException("A correlation identifier is required.", nameof(correlationId));
        try
        {
            await using var db = Context();
            db.Audit.Add(new AdminAuditRow
            {
                AuditId = Guid.NewGuid(), AdministratorId = administratorId, EventType = eventName,
                AtUtc = _clock.GetUtcNow(), CorrelationId = correlationId
            });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
    }

    public async Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct)
    {
        if (administratorId == Guid.Empty || accountId == Guid.Empty || correlationId == Guid.Empty)
            throw new ArgumentException("Administrator, account and correlation identifiers are required.");
        try
        {
            await using var db = Context();
            db.Audit.Add(new AdminAuditRow
            {
                AuditId = Guid.NewGuid(), AdministratorId = administratorId, EventType = "customer_read:" + accountId.ToString("N"),
                AtUtc = _clock.GetUtcNow(), CorrelationId = correlationId
            });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error) || error is DbUpdateException)
        {
            throw new AdminIdentityUnavailableException();
        }
    }

    private sealed record Credentials(Guid AdministratorId, string PasswordHash, byte[]? TotpSecretProtected,
        long LastTotpStep, int FailedAttempts, DateTimeOffset? LockedUntilUtc);

    /// <summary>Ponto de extensão para os testes (interceptores EF que simulam uma corrida); nunca definido em produção.</summary>
    internal Action<DbContextOptionsBuilder<AdminDbContext>>? ConfigureContext { get; set; }

    private AdminDbContext Context()
    {
        var options = new DbContextOptionsBuilder<AdminDbContext>()
            .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        ConfigureContext?.Invoke(options);
        return new AdminDbContext(options.Options);
    }

    private static string? NormalizeLogin(string? login)
    {
        if (string.IsNullOrWhiteSpace(login)) return null;
        login = login.Trim().ToLowerInvariant();
        if (login.Length is < 3 or > 64) return null;
        return login;
    }

    private static string Base64Url(byte[] data)
    {
        var s = Convert.ToBase64String(data);
        return s.Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private static bool TryHashToken(string token, out byte[]? hash)
    {
        hash = null;
        if (token is not { Length: 43 } || token.Any(character =>
                !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            return false;
        try
        {
            var decoded = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=");
            try
            {
                if (decoded.Length == 32) { hash = SHA256.HashData(decoded); return true; }
                return false;
            }
            finally { CryptographicOperations.ZeroMemory(decoded); }
        }
        catch { return false; }
    }

    private long? VerifyStep(byte[]? protectedSecret, string code, DateTimeOffset now)
    {
        byte[]? clear;
        if (protectedSecret is null) return null;
        try { clear = _protector.Unprotect(protectedSecret); }
        catch (CryptographicException) { return null; }
        if (clear is null || clear.Length < 20) return null;
        try { return TotpVerification.FindMatchingStep(clear, code, now.ToUnixTimeSeconds()); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    // Aceita o passo TOTP: o predicado LastTotpStep < step garante que só avança (0 linhas se já aceite);
    // repõe falhas/bloqueio e regista a atualização.
    internal static Task<int> AcceptStepAsync(AdminDbContext db, Guid id, long step, DateTimeOffset now, CancellationToken ct) =>
        db.Principals.Where(x => x.AdministratorId == id && x.LastTotpStep < step).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.LastTotpStep, step).SetProperty(x => x.FailedAttempts, 0)
            .SetProperty(x => x.LockedUntilUtc, (DateTimeOffset?)null).SetProperty(x => x.UpdatedUtc, now), ct);

    private static async Task AuditAsync(AdminDbContext db, Guid? administratorId, string action, DateTimeOffset atUtc,
        CancellationToken ct, string? operatorId = null, string? reason = null)
    {
        static byte[]? Hash(string? value)
        {
            if (value is null) return null;
            var bytes = Encoding.UTF8.GetBytes(value);
            try { return SHA256.HashData(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        var operatorHash = Hash(operatorId);
        var reasonHash = Hash(reason);
        try
        {
            db.Audit.Add(new AdminAuditRow
            {
                AuditId = Guid.NewGuid(), AdministratorId = administratorId, EventType = action, AtUtc = atUtc,
                CorrelationId = Guid.NewGuid(), OperatorHash = operatorHash, ReasonHash = reasonHash
            });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (operatorHash is not null) CryptographicOperations.ZeroMemory(operatorHash);
            if (reasonHash is not null) CryptographicOperations.ZeroMemory(reasonHash);
        }
    }

    private static async Task RecordFailureAsync(AdminDbContext db, Guid id, int failures, DateTimeOffset now, CancellationToken ct)
    {
        failures++;
        DateTimeOffset? lockedUntil = failures >= 5 ? now + TimeSpan.FromMinutes(15) : null;
        var update = db.Principals.Where(x => x.AdministratorId == id);
        if (lockedUntil is not null)
            await update.ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, failures)
                .SetProperty(x => x.LockedUntilUtc, lockedUntil).SetProperty(x => x.UpdatedUtc, now), ct).ConfigureAwait(false);
        else
            await update.ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedAttempts, failures)
                .SetProperty(x => x.UpdatedUtc, now), ct).ConfigureAwait(false);
        await AuditAsync(db, id, "login_failed", now, ct).ConfigureAwait(false);
    }

    private static void ValidateOperator(string operatorId, string reason)
    {
        if (string.IsNullOrWhiteSpace(operatorId) || operatorId.Length > 128) throw new ArgumentException("Invalid operator id.", nameof(operatorId));
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1024) throw new ArgumentException("Invalid reason.", nameof(reason));
    }
}
