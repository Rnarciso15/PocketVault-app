// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed class SqlServerExtensionAuthStore(string connectionString) : IExtensionAuthStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, poolSize: 16);
    private static readonly Func<AuthDbContext, byte[], CancellationToken, Task<ExtensionTokenSession?>> ResolveCredential =
        EF.CompileAsyncQuery((AuthDbContext db, byte[] hash, CancellationToken cancellationToken) =>
            (from token in db.ExtensionTokens
             join grant in db.ExtensionGrants on token.GrantId equals grant.GrantId
             join account in db.Accounts on grant.AccountId equals account.AccountId
             where token.TokenHash == hash && token.RevokedUtc == null && token.ExpiresUtc > DateTimeOffset.UtcNow
                && grant.RevokedUtc == null && account.Status == AccountStatus.Active && token.Incarnation == grant.Incarnation
                && account.EmailNormalized != null && db.EmailProofs.Any(p => p.AccountId == account.AccountId
                    && EF.Functions.Collate(p.EmailNormalized, "Latin1_General_100_BIN2") == EF.Functions.Collate(account.EmailNormalized, "Latin1_General_100_BIN2")
                    && EF.Functions.DataLength(p.EmailNormalized) == EF.Functions.DataLength(account.EmailNormalized))
             select new ExtensionTokenSession(account.AccountId, grant.GrantId, grant.ClientId, grant.Scope, token.ExpiresUtc))
            .SingleOrDefault());

    public async Task<Guid> StartTransactionAsync(ExtensionAuthorizationRequest request, TimeSpan lifetime, CancellationToken ct)
    {
        await using var db = Context();
        // Contexto do pool: a ligação aberta à mão tem de ser fechada, ou o contexto devolvido ao pool mantém a sessão SQL aberta.
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
        await db.ExtensionTransactions.Where(x => x.ExpiresUtc < DateTimeOffset.UtcNow.AddDays(-1)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExtensionCodes.Where(x => x.ExpiresUtc < DateTimeOffset.UtcNow.AddDays(-1)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ExtensionTokens.Where(x => x.ExpiresUtc < DateTimeOffset.UtcNow.AddDays(-30) || x.RevokedUtc < DateTimeOffset.UtcNow.AddDays(-30))
            .ExecuteDeleteAsync(ct).ConfigureAwait(false);
        var now = await ServerNowAsync(db, ct).ConfigureAwait(false);
        var id = Guid.NewGuid();
        db.ExtensionTransactions.Add(new ExtensionAuthTransactionRow
        {
            TransactionId = id, ClientId = request.ClientId, RedirectUri = request.RedirectUri, State = request.State,
            Challenge = request.Challenge, Scope = request.Scope, ExpiresUtc = now.AddSeconds(Seconds(lifetime))
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return id;
        }
        finally { await db.Database.CloseConnectionAsync().ConfigureAwait(false); }
    }

    public async Task<ExtensionAuthTransaction?> GetTransactionAsync(Guid id, CancellationToken ct)
    {
        await using var db = Context();
        return await db.ExtensionTransactions.Where(t => t.TransactionId == id && t.ConsumedUtc == null && t.ExpiresUtc > DateTimeOffset.UtcNow)
            .Select(t => new ExtensionAuthTransaction(t.TransactionId, t.ExpiresUtc, t.AccountId,
                !db.ExtensionGrants.Any(g => g.AccountId == t.AccountId && g.ClientId == t.ClientId && g.Scope == t.Scope && g.RevokedUtc == null),
                t.RedirectUri, t.State, t.Scope, t.ClientId)).SingleOrDefaultAsync(ct).ConfigureAwait(false);
    }

    public async Task<bool> AuthenticateTransactionAsync(Guid id, Guid accountId, CancellationToken ct)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (!await LockAccountWithCurrentProofAsync(db, accountId, ct).ConfigureAwait(false)) return false;
        if (await db.ExtensionTransactions.Where(x => x.TransactionId == id && x.AccountId == null && x.ConsumedUtc == null
                && x.ExpiresUtc > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.AccountId, (Guid?)accountId), ct).ConfigureAwait(false) != 1) return false;
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }

    private async Task<(bool Success, bool ConsentRequired, ExtensionCode? Code)> CompleteConsentCoreAsync(Guid id, bool consent,
        string scope, TimeSpan codeLifetime, CancellationToken ct)
    {
        await using var db = Context();
        // A conta da transação é lida antes da transação serializável para a bloquear primeiro, como nas
        // alterações de credenciais que a revogam; a linha da transação é depois reconfirmada contra essa conta.
        if (await FindOpenTransactionAccountAsync(db, id, ct).ConfigureAwait(false) is not { } account) return (false, false, null);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (!await LockAccountWithCurrentProofAsync(db, account, ct).ConfigureAwait(false)) return (false, false, null);
        if (!await LockTransactionAsync(db, id, ct, account).ConfigureAwait(false)) return (false, false, null);
        var row = await db.ExtensionTransactions.Where(x => x.TransactionId == id)
            .Select(x => new { x.AccountId, x.ClientId, x.RedirectUri, x.Challenge, x.Scope }).SingleAsync(ct).ConfigureAwait(false);
        if (!string.Equals(scope, row.Scope, StringComparison.Ordinal)) return (false, false, null);
        if (!await ConsumeTransactionAsync(db, id, ct).ConfigureAwait(false)) return (false, false, null);
        if (!consent)
        {
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return (true, false, null);
        }
        var grant = await UpsertGrantAsync(db, account, row.ClientId, row.Scope, ct).ConfigureAwait(false);
        if (grant == Guid.Empty) return (false, false, null);
        var code = await InsertCodeAsync(db, grant, row.ClientId, row.RedirectUri, row.Challenge, row.Scope, codeLifetime, ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return (true, false, code);
    }

    private async Task<ExtensionCode?> IssueCodeCoreAsync(Guid id, TimeSpan codeLifetime, CancellationToken ct)
    {
        await using var db = Context();
        if (await FindOpenTransactionAccountAsync(db, id, ct).ConfigureAwait(false) is not { } account) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (!await LockAccountWithCurrentProofAsync(db, account, ct).ConfigureAwait(false)) return null;
        if (!await LockTransactionAsync(db, id, ct, account).ConfigureAwait(false)) return null;
        var row = await db.ExtensionTransactions.Where(x => x.TransactionId == id)
            .Select(x => new { x.AccountId, x.ClientId, x.RedirectUri, x.Challenge, x.Scope }).SingleAsync(ct).ConfigureAwait(false);
        if (!await db.ExtensionGrants.AnyAsync(g => g.AccountId == account
            && g.ClientId == row.ClientId && g.Scope == row.Scope && g.RevokedUtc == null, ct).ConfigureAwait(false)) return null;
        if (!await ConsumeTransactionAsync(db, id, ct).ConfigureAwait(false)) return null;
        var grant = await UpsertGrantAsync(db, account, row.ClientId, row.Scope, ct).ConfigureAwait(false);
        if (grant == Guid.Empty) return null;
        var code = await InsertCodeAsync(db, grant, row.ClientId, row.RedirectUri, row.Challenge, row.Scope, codeLifetime, ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return code;
    }

    // O SqlClient pode devolver SqlException («Operation cancelled by user») em vez de cancelamento quando o pedido
    // espera por um lock; o contrato destes métodos é OperationCanceledException para o chamador cancelado.
    public Task<ExtensionAccessToken?> ExchangeCodeAsync(string code, string clientId, string redirectUri,
        string verifierHash, TimeSpan lifetime, CancellationToken ct) =>
        SqlServerStoreFailures.PreservingCancellationAsync(() => ExchangeCodeCoreAsync(code, clientId, redirectUri, verifierHash, lifetime, ct), ct);

    // Ordens de locks opostas entre fluxos (código -> grant na troca, grant -> código/tokens na revogação) podem fechar um ciclo:
    // o servidor escolhe uma vítima (1205) e desfaz a transação inteira, pelo que repetir cada operação é seguro.
    public Task<(bool Success, bool ConsentRequired, ExtensionCode? Code)> CompleteConsentAsync(Guid id, bool consent,
        string scope, TimeSpan codeLifetime, CancellationToken ct) =>
        SqlServerStoreFailures.PreservingCancellationAsync(() => SqlServerStoreFailures.RetryOnDeadlockAsync(() => CompleteConsentCoreAsync(id, consent, scope, codeLifetime, ct), ct), ct);

    public Task<ExtensionCode?> IssueCodeAsync(Guid id, TimeSpan codeLifetime, CancellationToken ct) =>
        SqlServerStoreFailures.PreservingCancellationAsync(() => SqlServerStoreFailures.RetryOnDeadlockAsync(() => IssueCodeCoreAsync(id, codeLifetime, ct), ct), ct);

    private async Task<ExtensionAccessToken?> ExchangeCodeCoreAsync(string code, string clientId, string redirectUri,
        string verifierHash, TimeSpan lifetime, CancellationToken ct)
    {
        if (!TryDigest(code, out var codeHash)) return null;
        try
        {
            return await SqlServerStoreFailures.RetryOnDeadlockAsync(
                () => ExchangeCodeOnceAsync(codeHash, clientId, redirectUri, verifierHash, lifetime, ct), ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(codeHash); }
    }

    private async Task<ExtensionAccessToken?> ExchangeCodeOnceAsync(byte[] codeHash, string clientId, string redirectUri,
        string verifierHash, TimeSpan lifetime, CancellationToken ct)
    {
            await using var db = Context();
            // Conta do código (concessão não revogada), lida antes da transação para a bloquear primeiro.
            var owner = await SqlServerStoreFailures.PreservingCancellationAsync(() => db.ExtensionCodes
                .Where(x => x.CodeHash == codeHash && x.ClientId == clientId && x.RedirectUri == redirectUri
                    && x.ExpiresUtc > DateTimeOffset.UtcNow && x.ConsumedUtc == null)
                .Join(db.ExtensionGrants.Where(g => g.RevokedUtc == null), x => x.GrantId, g => g.GrantId, (x, g) => (Guid?)g.AccountId)
                .FirstOrDefaultAsync(ct), ct).ConfigureAwait(false);
            if (owner is not { } accountId) return null;
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
            if (!await LockAccountWithCurrentProofAsync(db, accountId, ct).ConfigureAwait(false)) return null;
            var matching = db.ExtensionCodes.Where(x => x.CodeHash == codeHash && x.ClientId == clientId && x.RedirectUri == redirectUri
                && x.ExpiresUtc > DateTimeOffset.UtcNow && x.ConsumedUtc == null
                && db.ExtensionGrants.Any(g => g.GrantId == x.GrantId && g.AccountId == accountId && g.RevokedUtc == null));
            if (await matching.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), ct).ConfigureAwait(false) != 1)
                return null;
            var row = await db.ExtensionCodes.Where(x => x.CodeHash == codeHash)
                .Select(x => new { x.GrantId, x.Challenge, x.Incarnation }).SingleAsync(ct).ConfigureAwait(false);
            var expected = Encoding.ASCII.GetBytes(row.Challenge);
            var provided = Encoding.ASCII.GetBytes(verifierHash);
            try { if (expected.Length != provided.Length || !CryptographicOperations.FixedTimeEquals(expected, provided)) return null; }
            finally { CryptographicOperations.ZeroMemory(expected); CryptographicOperations.ZeroMemory(provided); }
            if (await db.ExtensionCodes.Where(x => x.CodeHash == codeHash && x.GrantId == row.GrantId && x.ConsumedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false) != 1)
                return null;
            var grant = await db.ExtensionGrants.Where(x => x.GrantId == row.GrantId && x.RevokedUtc == null && x.Incarnation == row.Incarnation)
                .Select(x => new { x.Incarnation, Now = DateTimeOffset.UtcNow }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (grant is null) return null;
            var raw = RandomNumberGenerator.GetBytes(32);
            var hash = SHA256.HashData(raw);
            try
            {
                var expiry = grant.Now.AddSeconds(Seconds(lifetime));
                var token = new ExtensionAccessTokenRow
                {
                    TokenHash = hash, GrantId = row.GrantId, CreatedUtc = grant.Now, ExpiresUtc = expiry, Incarnation = grant.Incarnation
                };
                db.ExtensionTokens.Add(token);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                db.Entry(token).State = EntityState.Detached;
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return new ExtensionAccessToken(Encode(raw), expiry);
            }
            finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(hash); }
    }

    public async Task<ExtensionTokenSession?> ResolveTokenAsync(string token, CancellationToken ct)
    {
        if (!TryDigest(token, out var hash)) return null;
        try
        {
            await using var db = Context();
            return await ResolveCredential(db, hash, ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    public async Task RevokeTokenAsync(string token, CancellationToken ct)
    {
        if (!TryDigest(token, out var hash)) return;
        try
        {
            await using var db = Context();
            await db.ExtensionTokens.Where(x => x.TokenHash == hash && x.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    public async Task<IReadOnlyList<Guid>> ListVaultsAsync(Guid accountId, CancellationToken ct)
    {
        await using var db = Context();
        return (await db.Memberships.Where(m => m.AccountId == accountId && m.Role == VaultRole.Owner
            && db.Accounts.Any(a => a.AccountId == accountId && a.Status == AccountStatus.Active))
            .OrderBy(m => m.VaultId).Select(m => m.VaultId).ToListAsync(ct).ConfigureAwait(false)).AsReadOnly();
    }

    public async Task<IReadOnlyList<ExtensionGrant>> ListGrantsAsync(Guid accountId, CancellationToken ct)
    {
        await using var db = Context();
        return (await db.ExtensionGrants.Where(x => x.AccountId == accountId && x.RevokedUtc == null).OrderBy(x => x.CreatedUtc)
            .Select(x => new ExtensionGrant(x.GrantId, x.ClientId, x.Scope, x.CreatedUtc)).ToListAsync(ct).ConfigureAwait(false)).AsReadOnly();
    }

    public Task<bool> RevokeGrantAsync(Guid grantId, Guid accountId, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => RevokeGrantOnceAsync(grantId, accountId, ct), ct);

    private async Task<bool> RevokeGrantOnceAsync(Guid grantId, Guid accountId, CancellationToken ct)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        // A revogação serializa com a emissão de códigos/tokens da mesma conta: bloqueia a linha da conta primeiro.
        if (await db.Accounts.Where(x => x.AccountId == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.AuthRevokedUtc, x => x.AuthRevokedUtc), ct).ConfigureAwait(false) != 1) return false;
        var changed = await db.ExtensionGrants.Where(x => x.GrantId == grantId && x.AccountId == accountId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false) == 1;
        if (changed)
        {
            await db.ExtensionTokens.Where(x => x.GrantId == grantId && x.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
            await db.ExtensionCodes.Where(x => x.GrantId == grantId && x.ConsumedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        }
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return changed;
    }

    public async Task<bool> ConsumeManagementTransactionAsync(Guid id, Guid accountId, Guid grantId, CancellationToken ct)
    {
        var state = grantId.ToString("D");
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (await db.Accounts.Where(x => x.AccountId == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.AuthRevokedUtc, x => x.AuthRevokedUtc), ct).ConfigureAwait(false) != 1) return false;
        var consumed = await db.ExtensionTransactions.Where(x => x.TransactionId == id && x.ClientId == "__management__"
            && x.AccountId == accountId && x.State == state && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false) == 1;
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return consumed;
    }

    public Task<Guid> StartManagementTransactionAsync(Guid accountId, Guid grantId, TimeSpan lifetime, CancellationToken ct) =>
        SqlServerStoreFailures.RetryOnDeadlockAsync(() => StartManagementTransactionOnceAsync(accountId, grantId, lifetime, ct), ct);

    private async Task<Guid> StartManagementTransactionOnceAsync(Guid accountId, Guid grantId, TimeSpan lifetime, CancellationToken ct)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
        if (!await LockAccountWithCurrentProofAsync(db, accountId, ct).ConfigureAwait(false)) return Guid.Empty;
        if (await db.ExtensionGrants.Where(x => x.GrantId == grantId && x.AccountId == accountId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc), ct).ConfigureAwait(false) != 1) return Guid.Empty;
        var now = await ServerNowAsync(db, ct).ConfigureAwait(false);
        var id = Guid.NewGuid();
        db.ExtensionTransactions.Add(new ExtensionAuthTransactionRow
        {
            TransactionId = id, ClientId = "__management__", RedirectUri = "/connect/authorized-apps", State = grantId.ToString("D"),
            Challenge = "management", Scope = "vault.read", AccountId = accountId, ExpiresUtc = now.AddSeconds(Seconds(lifetime))
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return id;
    }

    private static async Task<Guid> UpsertGrantAsync(AuthDbContext db, Guid account, string client, string scope, CancellationToken ct)
    {
        // A conta já existe: uma reserva por PK evita ciclos entre scans de grants concorrentes da mesma conta.
        if (await db.Accounts.Where(x => x.AccountId == account)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.AuthRevokedUtc, x => x.AuthRevokedUtc), ct).ConfigureAwait(false) != 1)
            return Guid.Empty;
        var matching = db.ExtensionGrants.Where(x => x.AccountId == account && x.ClientId == client && x.Scope == scope && x.RevokedUtc == null);
        var count = await matching.ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc), ct).ConfigureAwait(false);
        if (count == 1) return await matching.Select(x => x.GrantId).SingleAsync(ct).ConfigureAwait(false);
        if (count != 0) throw new InvalidOperationException("The extension grant is unavailable.");
        if (!await db.Accounts.AnyAsync(x => x.AccountId == account && x.Status == AccountStatus.Active, ct).ConfigureAwait(false)) return Guid.Empty;
        var id = Guid.NewGuid();
        db.ExtensionGrants.Add(new ExtensionGrantRow
        {
            GrantId = id, AccountId = account, ClientId = client, Scope = scope, CreatedUtc = await ServerNowAsync(db, ct).ConfigureAwait(false),
            Incarnation = Guid.NewGuid()
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return id;
    }

    private static async Task<ExtensionCode> InsertCodeAsync(AuthDbContext db, Guid grantId, string client, string redirect,
        string challenge, string scope, TimeSpan lifetime, CancellationToken ct)
    {
        var grant = await db.ExtensionGrants.Where(x => x.GrantId == grantId && x.RevokedUtc == null)
            .Select(x => new { x.Incarnation, Now = DateTimeOffset.UtcNow }).SingleOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The extension grant is unavailable.");
        var raw = RandomNumberGenerator.GetBytes(32);
        var hash = SHA256.HashData(raw);
        try
        {
            var expiry = grant.Now.AddSeconds(Seconds(lifetime));
            var code = new ExtensionAuthorizationCodeRow
            {
                CodeHash = hash, GrantId = grantId, ClientId = client, RedirectUri = redirect, Challenge = challenge, Scope = scope,
                ExpiresUtc = expiry, Incarnation = grant.Incarnation
            };
            db.ExtensionCodes.Add(code);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            db.Entry(code).State = EntityState.Detached;
            return new ExtensionCode(Encode(raw), expiry);
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(hash); }
    }

    private AuthDbContext Context() => _contexts.CreateDbContext();
    private static Task<DateTimeOffset> ServerNowAsync(AuthDbContext db, CancellationToken ct) =>
        db.Bootstrap.Where(x => x.Singleton).Select(_ => DateTimeOffset.UtcNow).SingleAsync(ct);
    private static async Task<bool> LockTransactionAsync(AuthDbContext db, Guid id, CancellationToken ct, Guid? account = null) =>
        await db.ExtensionTransactions.Where(x => x.TransactionId == id && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow
                && (account == null || x.AccountId == account))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, x => x.ConsumedUtc), ct).ConfigureAwait(false) == 1;

    private static Task<Guid?> FindOpenTransactionAccountAsync(AuthDbContext db, Guid id, CancellationToken ct) =>
        SqlServerStoreFailures.PreservingCancellationAsync(() => db.ExtensionTransactions.Where(x => x.TransactionId == id && x.AccountId != null
                && x.ConsumedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow)
            .Select(x => x.AccountId).FirstOrDefaultAsync(ct), ct);

    /// <summary>
    /// Bloqueia a linha da conta ativa com prova de email atual (UPDATE sem alteração sob SERIALIZABLE, no lugar de
    /// UPDLOCK/HOLDLOCK): a emissão de códigos e tokens exclui a revogação da conta, e uma conta sem prova nunca autoriza.
    /// </summary>
    private static async Task<bool> LockAccountWithCurrentProofAsync(AuthDbContext db, Guid accountId, CancellationToken ct) =>
        await db.AccountsWithCurrentEmailProof().Where(a => a.AccountId == accountId && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.AuthRevokedUtc, a => a.AuthRevokedUtc), ct).ConfigureAwait(false) == 1;
    private static async Task<bool> ConsumeTransactionAsync(AuthDbContext db, Guid id, CancellationToken ct) =>
        await db.ExtensionTransactions.Where(x => x.TransactionId == id && x.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false) == 1;
    private static int Seconds(TimeSpan lifetime) => checked((int)lifetime.TotalSeconds);

    private static bool TryDigest(string value, out byte[] digest)
    {
        digest = [];
        if (string.IsNullOrEmpty(value) || value.Length != 43 || value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))) return false;
        try
        {
            var raw = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
            try { if (raw.Length != 32 || Encode(raw) != value) return false; digest = SHA256.HashData(raw); return true; }
            finally { CryptographicOperations.ZeroMemory(raw); }
        }
        catch (FormatException) { return false; }
    }

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
