// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Credenciais opacas de instalação. A base guarda apenas SHA-256 do bearer.</summary>
public sealed class SqlServerDesktopClientStore(string connectionString, int maximumActiveClients = 5) : IDesktopClientStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 16);
    private static readonly Func<AuthDbContext, byte[], CancellationToken, Task<DesktopClientSession?>> ResolveCredential =
        EF.CompileAsyncQuery((AuthDbContext db, byte[] digest, CancellationToken cancellationToken) =>
            db.DesktopClients.Where(c => c.TokenHash == digest && c.RevokedUtc == null && c.ExpiresUtc > DateTimeOffset.UtcNow
                && db.Accounts.Any(a => a.AccountId == c.AccountId && a.Status == AccountStatus.Active && a.EmailNormalized != null
                    && db.EmailProofs.Any(p => p.AccountId == a.AccountId
                        && EF.Functions.Collate(p.EmailNormalized, "Latin1_General_100_BIN2") == EF.Functions.Collate(a.EmailNormalized, "Latin1_General_100_BIN2")
                        && EF.Functions.DataLength(p.EmailNormalized) == EF.Functions.DataLength(a.EmailNormalized)))
                && db.Memberships.Any(m => m.AccountId == c.AccountId && m.VaultId == c.VaultId && m.Role == VaultRole.Owner))
                .Select(c => new DesktopClientSession(c.ClientId, c.AccountId, c.VaultId, c.ExpiresUtc)).SingleOrDefault());

    public async Task<(string Token, DesktopClientSession Session)?> CreateAsync(Guid accountId, Guid vaultId,
        Guid clientId, string displayName, CancellationToken cancellationToken, Guid? accountDeviceId = null)
    {
        var raw = RandomNumberGenerator.GetBytes(32);
        var digest = SHA256.HashData(raw);
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            // Conta ativa com prova de email atual, bloqueada primeiro (UPDATE sem alteração no lugar de UPDLOCK/HOLDLOCK):
            // a emissão não corre com a revogação da conta, e uma conta sem prova nunca recebe credencial.
            if (await db.AccountsWithCurrentEmailProof().Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), cancellationToken).ConfigureAwait(false) != 1)
                return null;
            if (accountDeviceId is { } deviceId && !await db.AccountDevices.AnyAsync(d => d.AccountId == accountId && d.DeviceId == deviceId
                && d.RevokedUtc == null && d.ExpiresUtc > DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false))
                return null;
            // O UPDATE acima serializa as emissões da conta: a contagem seguinte já não corre com outra emissão.
            if (await db.DesktopClients.CountAsync(x => x.AccountId == accountId && x.RevokedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow,
                    cancellationToken).ConfigureAwait(false) >= maximumActiveClients)
                throw new DesktopClientLimitReachedException();
            // A reserva do ID mantém exclusão entre instâncias sem substituir uma credencial existente.
            if (await db.DesktopClients.Where(x => x.ClientId == clientId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc), cancellationToken).ConfigureAwait(false) != 0)
                return null;
            if (!await db.Memberships.AnyAsync(m => m.AccountId == accountId && m.VaultId == vaultId && m.Role == VaultRole.Owner,
                    cancellationToken).ConfigureAwait(false)
                || await db.DesktopClients.AnyAsync(x => x.TokenHash == digest, cancellationToken).ConfigureAwait(false))
                return null;
            var now = await db.Bootstrap.Where(x => x.Singleton).Select(_ => DateTimeOffset.UtcNow)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            var expiry = now.Add(DesktopClientPolicy.CredentialLifetime);
            db.DesktopClients.Add(new DesktopClientRow
            {
                ClientId = clientId, AccountId = accountId, VaultId = vaultId, AccountDeviceId = accountDeviceId, DisplayName = displayName,
                TokenHash = digest, CreatedUtc = now, ExpiresUtc = expiry
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (Encode(raw), new DesktopClientSession(clientId, accountId, vaultId, expiry));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
            CryptographicOperations.ZeroMemory(digest);
        }
    }

    public async Task<DesktopClientSession?> ResolveAsync(string token, CancellationToken cancellationToken)
    {
        if (!TryDigest(token, out var digest)) return null;
        try
        {
            await using var db = Context();
            return await ResolveCredential(db, digest, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    public async Task<IReadOnlyList<DesktopClientSummary>> ListAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return (await db.DesktopClients.Where(x => x.AccountId == accountId).OrderBy(x => x.CreatedUtc).ThenBy(x => x.ClientId)
            .Select(x => new DesktopClientSummary(x.ClientId, x.VaultId, x.DisplayName, x.CreatedUtc, x.ExpiresUtc, x.RevokedUtc))
            .ToListAsync(cancellationToken).ConfigureAwait(false)).AsReadOnly();
    }

    public async Task<bool> RevokeAsync(Guid accountId, Guid clientId, CancellationToken cancellationToken)
    {
        await using var db = Context();
        return await db.DesktopClients.Where(x => x.AccountId == accountId && x.ClientId == clientId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> RevokeForDeviceAsync(Guid accountId, Guid accountDeviceId, Guid clientId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || accountDeviceId == Guid.Empty || clientId == Guid.Empty) return false;
        await using var db = Context();
        return await db.DesktopClients.Where(x => x.AccountId == accountId && x.AccountDeviceId == accountDeviceId
                && x.ClientId == clientId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false) == 1;
    }

    private AuthDbContext Context() => _contexts.CreateDbContext();

    private static bool TryDigest(string token, out byte[] digest)
    {
        digest = [];
        if (token.Length != 43 || token.Any(character => !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            return false;
        try
        {
            var raw = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=");
            try
            {
                if (raw.Length != 32 || Encode(raw) != token) return false;
                digest = SHA256.HashData(raw);
                return true;
            }
            finally { CryptographicOperations.ZeroMemory(raw); }
        }
        catch (FormatException) { return false; }
    }

    private static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
