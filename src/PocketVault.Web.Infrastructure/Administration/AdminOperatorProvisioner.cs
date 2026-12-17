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

/// <summary>Provisionamento administrativo SQL Server explícito, apenas por ferramenta local interativa.</summary>
public sealed class AdminOperatorProvisioner
{
    private readonly string connectionString;
    private readonly IAdminTotpSecretProtector protector;
    private readonly TimeProvider clock;
    private readonly PasswordHasher<object> hasher = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = 310_000
    }));
    private readonly object hashOwner = new();

    public AdminOperatorProvisioner(SqlServerConnectionProvider provider, IAdminTotpSecretProtector protector, TimeProvider clock)
    {
        connectionString = provider?.ConnectionString ?? throw new ArgumentNullException(nameof(provider));
        this.protector = protector ?? throw new ArgumentNullException(nameof(protector));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<Guid> CreateAsync(string login, string password, ReadOnlyMemory<byte> totpSecret,
        string confirmationCode, AdminPermission permissions, string operatorId, string reason, CancellationToken ct)
    {
        var normalized = NormalizeLogin(login) ?? throw new ArgumentException("Invalid administrator login.", nameof(login));
        ValidateFactors(password, totpSecret, confirmationCode, permissions, operatorId, reason);
        var now = clock.GetUtcNow();
        var step = TotpVerification.FindMatchingStep(totpSecret.Span, confirmationCode, now.ToUnixTimeSeconds())
            ?? throw new ArgumentException("Invalid TOTP confirmation.", nameof(confirmationCode));
        var protectedSecret = protector.Protect(totpSecret.Span);
        var administratorId = Guid.NewGuid();
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
            db.Principals.Add(new AdminPrincipalRow
            {
                AdministratorId = administratorId, LoginNormalized = normalized, PasswordHash = hasher.HashPassword(hashOwner, password),
                TotpSecretProtected = protectedSecret, Permissions = (int)permissions, LastTotpStep = step, FailedAttempts = 0,
                CreatedUtc = now, UpdatedUtc = now
            });
            AddAudit(db, administratorId, "provisioned", now, operatorId, reason);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return administratorId;
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
        finally { CryptographicOperations.ZeroMemory(protectedSecret); }
    }

    public async Task<bool> ResetFactorsAsync(Guid administratorId, string password, ReadOnlyMemory<byte> newTotpSecret,
        string confirmationCode, string operatorId, string reason, CancellationToken ct)
    {
        ValidateFactors(password, newTotpSecret, confirmationCode, AdminPermission.AdminRead, operatorId, reason);
        var now = clock.GetUtcNow();
        var step = TotpVerification.FindMatchingStep(newTotpSecret.Span, confirmationCode, now.ToUnixTimeSeconds())
            ?? throw new ArgumentException("Invalid TOTP confirmation.", nameof(confirmationCode));
        var protectedSecret = protector.Protect(newTotpSecret.Span);
        try
        {
            var passwordHash = hasher.HashPassword(hashOwner, password);
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
            var updated = await db.Principals.Where(x => x.AdministratorId == administratorId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.PasswordHash, passwordHash)
                    .SetProperty(x => x.TotpSecretProtected, protectedSecret).SetProperty(x => x.LastTotpStep, step)
                    .SetProperty(x => x.FailedAttempts, 0).SetProperty(x => x.LockedUntilUtc, (DateTimeOffset?)null)
                    .SetProperty(x => x.UpdatedUtc, now), ct).ConfigureAwait(false);
            if (updated == 0)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }
            await db.Sessions.Where(x => x.AdministratorId == administratorId && x.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
            AddAudit(db, administratorId, "factors_reset_sessions_revoked", now, operatorId, reason);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new AdminIdentityUnavailableException(); }
        finally { CryptographicOperations.ZeroMemory(protectedSecret); }
    }

    private AdminDbContext Context() => new(new DbContextOptionsBuilder<AdminDbContext>()
        .UseSqlServer(connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    private static string? NormalizeLogin(string? login)
    {
        if (string.IsNullOrWhiteSpace(login)) return null;
        var normalized = login.Trim().ToLowerInvariant();
        return normalized.Length is >= 3 and <= 64 ? normalized : null;
    }

    private static void ValidateFactors(string password, ReadOnlyMemory<byte> secret, string code,
        AdminPermission permissions, string operatorId, string reason)
    {
        if (password is null || password.Length is < 16 or > 128) throw new ArgumentException("Administrator password must contain 16 to 128 characters.", nameof(password));
        if (secret.Length is < 20 or > 128) throw new ArgumentException("TOTP secret must contain 20 to 128 bytes.", nameof(secret));
        if (TotpVerification.Normalize(code) is null) throw new ArgumentException("Invalid TOTP confirmation.", nameof(code));
        if (permissions == 0 || ((int)permissions & ~63) != 0) throw new ArgumentException("Explicit administrator permissions are required.", nameof(permissions));
        if (string.IsNullOrWhiteSpace(operatorId) || operatorId.Length > 256 || string.IsNullOrWhiteSpace(reason) || reason.Length > 512)
            throw new ArgumentException("Bounded operator identity and reason are required.");
    }

    // Só os hashes do operador e do motivo são persistidos, nunca o texto.
    private static void AddAudit(AdminDbContext db, Guid administratorId, string eventType, DateTimeOffset now, string operatorId, string reason)
    {
        static byte[] Hash(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            try { return SHA256.HashData(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        db.Audit.Add(new AdminAuditRow
        {
            AuditId = Guid.NewGuid(), AdministratorId = administratorId, EventType = eventType, AtUtc = now,
            CorrelationId = Guid.NewGuid(), OperatorHash = Hash(operatorId), ReasonHash = Hash(reason)
        });
    }
}
