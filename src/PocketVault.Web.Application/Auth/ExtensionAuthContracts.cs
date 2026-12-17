// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public sealed class ExtensionAuthOptions
{
    public const string ReadScope = "vault.read";
    public const string EntryWriteScope = "vault.read vault.entries.write";
    public bool EntryWritesEnabled { get; set; }
    public bool EntryWriteSecurityReviewApproved { get; set; }
    public bool AllowsEntryWrites => EntryWritesEnabled && EntryWriteSecurityReviewApproved;
    public bool AllowsScope(string scope) => scope == ReadScope || AllowsEntryWrites && scope == EntryWriteScope;
    public const string SectionName = "PocketVault:ExtensionAuth";
    public string ClientId { get; set; } = "";
    public string ExtensionId { get; set; } = "";
    public string[] RedirectUris { get; set; } = [];
    public string[] Scopes { get; set; } = [];
    public string[] CorsOrigins { get; set; } = [];
    public TimeSpan CodeLifetime { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(30);
    public TimeSpan TransactionLifetime { get; set; } = TimeSpan.FromMinutes(10);

    public bool IsValid()
    {
        static bool ExactOrigin(string value, string scheme) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Scheme == scheme && uri.UserInfo.Length == 0 && uri.PathAndQuery is "" or "/" && uri.Fragment.Length == 0;
        return ClientId.Length is > 0 and <= 128 && ExtensionId.Length == 32 &&
            ExtensionId.All(c => c is >= 'a' and <= 'p') && RedirectUris.Length is > 0 and <= 8 &&
            RedirectUris.All(x => ExactOrigin(x, "https") && x == $"https://{ExtensionId}.chromiumapp.org/") &&
            Scopes.Contains(ReadScope) && Scopes.Length is >= 1 and <= 2 && Scopes.Distinct().Count() == Scopes.Length
            && Scopes.All(scope => scope is ReadScope or EntryWriteScope) && CorsOrigins.Length is > 0 and <= 8 &&
            CorsOrigins.All(x => ExactOrigin(x, "chrome-extension") && x.TrimEnd('/') == $"chrome-extension://{ExtensionId}") &&
            CodeLifetime >= TimeSpan.FromSeconds(30) && CodeLifetime <= TimeSpan.FromMinutes(10) &&
            AccessTokenLifetime >= TimeSpan.FromMinutes(1) && AccessTokenLifetime <= TimeSpan.FromMinutes(30) &&
            TransactionLifetime >= TimeSpan.FromMinutes(1) && TransactionLifetime <= TimeSpan.FromMinutes(15);
    }
}

public sealed record ExtensionAuthorizationRequest(string ClientId, string RedirectUri, string State, string Challenge, string Scope);
public sealed record ExtensionAuthTransaction(Guid Id, DateTimeOffset ExpiresUtc, Guid? AccountId, bool ConsentRequired, string RedirectUri, string State, string Scope, string ClientId);
public sealed record ExtensionAuthResult(bool Accepted, Guid? AccountId, bool Locked);
public sealed record ExtensionGrant(Guid GrantId, string ClientId, string Scope, DateTimeOffset CreatedUtc);
public sealed record ExtensionCode(string Code, DateTimeOffset ExpiresUtc);
public sealed record ExtensionAccessToken(string Token, DateTimeOffset ExpiresUtc);
public sealed record ExtensionTokenSession(Guid AccountId, Guid GrantId, string ClientId, string Scope, DateTimeOffset ExpiresUtc);

public interface IExtensionAuthStore
{
    Task<Guid> StartTransactionAsync(ExtensionAuthorizationRequest request, TimeSpan lifetime, CancellationToken ct);
    Task<ExtensionAuthTransaction?> GetTransactionAsync(Guid id, CancellationToken ct);
    Task<bool> AuthenticateTransactionAsync(Guid id, Guid accountId, CancellationToken ct);
    Task<(bool Success, bool ConsentRequired, ExtensionCode? Code)> CompleteConsentAsync(Guid id, bool consent, string scope, TimeSpan codeLifetime, CancellationToken ct);
    Task<ExtensionCode?> IssueCodeAsync(Guid id, TimeSpan codeLifetime, CancellationToken ct);
    Task<ExtensionAccessToken?> ExchangeCodeAsync(string code, string clientId, string redirectUri, string verifierHash, TimeSpan lifetime, CancellationToken ct);
    Task<ExtensionTokenSession?> ResolveTokenAsync(string token, CancellationToken ct);
    Task RevokeTokenAsync(string token, CancellationToken ct);
    Task<IReadOnlyList<Guid>> ListVaultsAsync(Guid accountId, CancellationToken ct);
    Task<IReadOnlyList<ExtensionGrant>> ListGrantsAsync(Guid accountId, CancellationToken ct);
    Task<bool> RevokeGrantAsync(Guid grantId, Guid accountId, CancellationToken ct);
    Task<Guid> StartManagementTransactionAsync(Guid accountId, Guid grantId, TimeSpan lifetime, CancellationToken ct);
    Task<bool> ConsumeManagementTransactionAsync(Guid id, Guid accountId, Guid grantId, CancellationToken ct);
}

public sealed class ExtensionAuthorizationService(IExtensionAuthStore store, ExtensionAuthOptions options)
{
    public ExtensionAuthOptions Options => options;
    public Task<Guid> StartAsync(ExtensionAuthorizationRequest request, CancellationToken ct) => store.StartTransactionAsync(request, options.TransactionLifetime, ct);
    public Task<ExtensionAuthTransaction?> GetAsync(Guid id, CancellationToken ct) => store.GetTransactionAsync(id, ct);
    public Task<bool> AuthenticateAsync(Guid id, Guid accountId, CancellationToken ct) => store.AuthenticateTransactionAsync(id, accountId, ct);
    public async Task<(bool Success, bool ConsentRequired, ExtensionCode? Code)> ConsentAsync(Guid id, bool consent, CancellationToken ct)
    {
        var transaction = await store.GetTransactionAsync(id, ct);
        if (transaction is null || !options.AllowsScope(transaction.Scope)) return (false, false, null);
        return await store.CompleteConsentAsync(id, consent, transaction.Scope, options.CodeLifetime, ct);
    }
    public Task<ExtensionCode?> IssueCodeAsync(Guid id, CancellationToken ct) => store.IssueCodeAsync(id, options.CodeLifetime, ct);
    public Task<IReadOnlyList<ExtensionGrant>> ListGrantsAsync(Guid accountId, CancellationToken ct) => store.ListGrantsAsync(accountId, ct);
    public Task<bool> RevokeGrantAsync(Guid grantId, Guid accountId, CancellationToken ct) => store.RevokeGrantAsync(grantId, accountId, ct);
    public Task<Guid> StartManagementTransactionAsync(Guid accountId, Guid grantId, CancellationToken ct) => store.StartManagementTransactionAsync(accountId, grantId, options.TransactionLifetime, ct);
    public Task<bool> ConsumeManagementTransactionAsync(Guid id, Guid accountId, Guid grantId, CancellationToken ct) => store.ConsumeManagementTransactionAsync(id, accountId, grantId, ct);
    public Task<ExtensionAccessToken?> ExchangeAsync(string code, string client, string redirect, string verifier, CancellationToken ct)
    {
        if (verifier.Length is < 43 or > 128 || verifier.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~'))) return Task.FromResult<ExtensionAccessToken?>(null);
        var digest = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier));
        try
        {
            var challenge = Convert.ToBase64String(digest).TrimEnd('=').Replace('+','-').Replace('/','_');
            return store.ExchangeCodeAsync(code, client, redirect, challenge,
                options.AllowsEntryWrites && options.AccessTokenLifetime > TimeSpan.FromMinutes(5)
                    ? TimeSpan.FromMinutes(5) : options.AccessTokenLifetime, ct);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(digest); }
    }
}
