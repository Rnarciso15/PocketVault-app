// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Core.Accounts;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Credencial própria de conta/dispositivo do Desktop (código de autorização + PKCE, token com hash), sem VaultId e sem
/// autorização de sync. Cada operação bloqueia primeiro a linha da conta (UPDATE sem alteração sob SERIALIZABLE, no lugar
/// de UPDLOCK/HOLDLOCK), de modo que a emissão exclui a revogação de acesso da conta.
/// </summary>
public sealed class SqlServerDesktopAccountAuthStore(string connectionString) : IDesktopAccountAuthStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 16);

    public async Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request, byte[] codeHash,
        TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(webSessionToken)) return false;
        var webSessionHash = SqlServerSessionTokenHash.TryHash(webSessionToken);
        if (webSessionHash is null) return false;
        try
        {
            await using var db = _contexts.CreateDbContext();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            // Conta ativa com prova de email atual e sessão Web viva: ambas bloqueadas até ao commit.
            if (await db.AccountsWithCurrentEmailProof().Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active
                    && db.WebSessions.Any(s => s.AccountId == a.AccountId && s.TokenHash == webSessionHash && s.RevokedUtc == null && s.ExpiresUtc > DateTimeOffset.UtcNow))
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return false;
            if (await db.WebSessions.Where(s => s.AccountId == accountId && s.TokenHash == webSessionHash && s.RevokedUtc == null && s.ExpiresUtc > DateTimeOffset.UtcNow)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedUtc, s => s.RevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return false;
            var now = await db.Accounts.Where(a => a.AccountId == accountId).Select(_ => DateTimeOffset.UtcNow)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            db.AccountDeviceCodes.Add(new DesktopAccountAuthorizationCodeRow
            {
                CodeHash = codeHash, AccountId = accountId, ClientId = request.ClientId, RedirectUri = request.RedirectUri,
                State = request.State, Challenge = request.Challenge, DeviceId = request.DeviceId, DeviceName = request.DeviceName, Scope = request.Scope,
                CreatedUtc = now, ExpiresUtc = now.AddSeconds(checked((int)lifetime.TotalSeconds))
            });
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (error is DbUpdateException { InnerException: Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 } }
            or Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            return false;
        }
        finally { CryptographicOperations.ZeroMemory(webSessionHash); }
    }

    public async Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId, string redirectUri,
        string state, string challenge, Guid deviceId, byte[] tokenHash, TimeSpan lifetime, CancellationToken cancellationToken, string scope)
    {
        await using var db = _contexts.CreateDbContext();
        var owner = await db.AccountDeviceCodes.Where(x => x.CodeHash == codeHash).Select(x => (Guid?)x.AccountId)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (owner is not { } accountId) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        if (await db.AccountsWithCurrentEmailProof().Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return null;

        // O código tem de corresponder a todos os parâmetros do pedido original e continuar por usar; consumo atómico.
        var code = db.AccountDeviceCodes.Where(x => x.CodeHash == codeHash && x.AccountId == accountId && x.ClientId == clientId
            && x.RedirectUri == redirectUri && x.State == state && x.Challenge == challenge && x.DeviceId == deviceId && x.Scope == scope
            && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow);
        var authorization = await code.Select(x => new { x.DeviceName, x.Scope }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (authorization is null || !DesktopAccountProtocol.IsValidScope(authorization.Scope)) return null;
        if (await code.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow),
                cancellationToken).ConfigureAwait(false) != 1) return null;

        var created = await db.Accounts.Where(a => a.AccountId == accountId).Select(_ => DateTimeOffset.UtcNow)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var expires = created.AddSeconds(checked((int)lifetime.TotalSeconds));
        // Mesmo dispositivo: a credencial é substituída e reativada; a conta bloqueada impede escritores concorrentes.
        if (await db.AccountDevices.Where(d => d.AccountId == accountId && d.DeviceId == deviceId)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.DeviceName, authorization.DeviceName).SetProperty(d => d.Scope, authorization.Scope).SetProperty(d => d.TokenHash, tokenHash)
                    .SetProperty(d => d.CreatedUtc, created).SetProperty(d => d.ExpiresUtc, expires)
                    .SetProperty(d => d.RevokedUtc, (DateTimeOffset?)null), cancellationToken).ConfigureAwait(false) == 0)
        {
            db.AccountDevices.Add(new DesktopAccountDeviceRow
            {
                AccountId = accountId, DeviceId = deviceId, DeviceName = authorization.DeviceName, Scope = authorization.Scope, TokenHash = tokenHash,
                CreatedUtc = created, ExpiresUtc = expires
            });
            await SqlServerStoreFailures.SaveChangesAsync(db, cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new DesktopAccountDeviceSession(accountId, deviceId, authorization.DeviceName, created, expires, authorization.Scope);
    }

    public async Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken)
    {
        var hash = SqlServerSessionTokenHash.TryHash(token);
        if (hash is null) return null;
        try
        {
            await using var db = _contexts.CreateDbContext();
            return await db.AccountDevices.Where(d => d.TokenHash == hash && d.RevokedUtc == null && d.ExpiresUtc > DateTimeOffset.UtcNow
                    && db.Accounts.Any(a => a.AccountId == d.AccountId && a.Status == AccountStatus.Active && a.EmailNormalized != null
                        && db.EmailProofs.Any(p => p.AccountId == a.AccountId
                            && EF.Functions.Collate(p.EmailNormalized, "Latin1_General_100_BIN2") == EF.Functions.Collate(a.EmailNormalized, "Latin1_General_100_BIN2")
                            && EF.Functions.DataLength(p.EmailNormalized) == EF.Functions.DataLength(a.EmailNormalized))))
                .Select(d => new DesktopAccountDeviceSession(d.AccountId, d.DeviceId, d.DeviceName, d.CreatedUtc, d.ExpiresUtc, d.Scope))
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    public async Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || deviceId == Guid.Empty) return false;
        await using var db = _contexts.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        // Qualquer estado da conta: revogar um dispositivo é sempre permitido, mas serializa com a emissão.
        if (await db.Accounts.Where(a => a.AccountId == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1) return false;
        await db.AccountDevices.Where(d => d.AccountId == accountId && d.DeviceId == deviceId && d.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.RevokedUtc, d => (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        await db.DesktopClients.Where(c => c.AccountId == accountId && c.AccountDeviceId == deviceId && c.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.RevokedUtc, c => (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        await db.AccountDeviceCodes.Where(c => c.AccountId == accountId && c.DeviceId == deviceId && c.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ConsumedUtc, c => (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        var found = await db.AccountDevices.AnyAsync(d => d.AccountId == accountId && d.DeviceId == deviceId, cancellationToken).ConfigureAwait(false)
            || await db.AccountDeviceCodes.AnyAsync(c => c.AccountId == accountId && c.DeviceId == deviceId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return found;
    }
}
