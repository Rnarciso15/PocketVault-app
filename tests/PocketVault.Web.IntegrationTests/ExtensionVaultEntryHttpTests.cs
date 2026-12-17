// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.IntegrationTests;

public sealed class ExtensionVaultEntryHttpTests
{
    private static readonly Guid AccountId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid VaultId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid EntryId = Guid.Parse("33333333-3333-4333-8333-333333333333");

    [Fact]
    public async Task Valid_extension_bearer_reads_one_opaque_entry_page_with_no_store()
    {
        var records = new Records(new EncryptedVaultRecord(VaultId, EncryptedVaultRecordType.VaultEntry, EntryId, 1,
            [1, 2, 3, 4], false, DateTimeOffset.UtcNow));
        await using var factory = Factory(records, ownsVault: true); using var client = Client(factory);
        Assert.Contains(ExtensionAuthOptions.ReadScope, factory.Services.GetRequiredService<ExtensionAuthOptions>().Scopes);
        Assert.True(factory.Services.GetRequiredService<ExtensionAuthOptions>().IsValid());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-extension-token");

        using var response = await client.GetAsync($"/api/vaults/{VaultId:D}/entries");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var entry = Assert.Single(json.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(EntryId, entry.GetProperty("recordId").GetGuid());
        Assert.Equal("AQIDBA", entry.GetProperty("envelope").GetString());
        Assert.Equal(1, records.LastLimit);
        Assert.Equal(1, records.ListCalls);
    }

    [Fact]
    public async Task Missing_wrong_scope_and_non_owner_bearers_do_not_read_records()
    {
        foreach (var scenario in new[] { (token: (string?)null, scope: "vault.read", owns: true, status: HttpStatusCode.Unauthorized),
                                         (token: "synthetic-extension-token", scope: "vault.write", owns: true, status: HttpStatusCode.Unauthorized),
                                         (token: "synthetic-extension-token", scope: "vault.read", owns: false, status: HttpStatusCode.NotFound) })
        {
            var records = new Records();
            await using var factory = Factory(records, scenario.owns, scenario.scope); using var client = Client(factory);
            if (scenario.token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", scenario.token);
            using var response = await client.GetAsync($"/api/vaults/{VaultId:D}/entries");
            Assert.Equal(scenario.status, response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            Assert.Equal(0, records.ListCalls);
        }
    }

    [Theory]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("not-a-number")]
    public async Task Entry_endpoint_refuses_unbounded_page_sizes_before_reading_store(string limit)
    {
        var records = new Records();
        await using var factory = Factory(records, ownsVault: true); using var client = Client(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-extension-token");
        using var response = await client.GetAsync($"/api/vaults/{VaultId:D}/entries?limit={limit}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, records.ListCalls);
    }

    [Fact]
    public async Task Web_server_configures_bounded_request_body_limits_for_Kestrel_and_IIS()
    {
        await using var factory = Factory(new Records(), ownsVault: true); using var client = Client(factory);

        Assert.Equal(2 * 1024 * 1024, factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits.MaxRequestBodySize);
        Assert.Equal(2 * 1024 * 1024, factory.Services.GetRequiredService<IOptions<IISServerOptions>>().Value.MaxRequestBodySize);
    }

    [Fact]
    public void Global_request_cap_fits_the_largest_legal_record_and_document_chunk()
    {
        const int globalLimitBytes = 2 * 1024 * 1024;
        var envelope = Convert.ToBase64String(new byte[EncryptedVaultRecordLimits.MaximumEnvelopeBytes])
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var maximumRecordUpdate = JsonSerializer.SerializeToUtf8Bytes(new
        {
            expectedRevision = "4611686018427387903",
            revision = "4611686018427387904",
            previousContentId = Guid.Parse("44444444-4444-4444-8444-444444444444"),
            contentId = Guid.Parse("55555555-5555-4555-8555-555555555555"),
            envelope
        });

        Assert.True(maximumRecordUpdate.Length < globalLimitBytes);
        Assert.True(DocumentContentLimits.MaximumChunkBytes < globalLimitBytes);
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });

    [Theory]
    [InlineData(false, true, "vault.read vault.entries.write", "entries", HttpStatusCode.Unauthorized)]
    [InlineData(true, false, "vault.read vault.entries.write", "entries", HttpStatusCode.Unauthorized)]
    [InlineData(true, true, "vault.read", "entries", HttpStatusCode.Unauthorized)]
    [InlineData(true, true, "vault.read vault.entries.write", "notes", HttpStatusCode.Unauthorized)]
    [InlineData(true, true, "vault.read vault.entries.write", "documents", HttpStatusCode.Unauthorized)]
    public async Task Entry_write_is_narrow_and_dormant_without_both_gates(bool enabled, bool review, string scope, string type, HttpStatusCode expected)
    {
        var records = new Records();
        await using var factory = Factory(records, true, scope, enabled, review);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-extension-token");
        using var response = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/{type}", new { recordId=EntryId, revision="1", envelope="AQ" });
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Authorized_entry_write_still_requires_idempotency_and_ownership()
    {
        foreach (var owner in new[] { true, false })
        {
            await using var factory = Factory(new Records(), owner, ExtensionAuthOptions.EntryWriteScope, true, true);
            using var client = Client(factory);
            client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-extension-token");
            using var response = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", new { recordId=EntryId, revision="1", envelope="AQ" });
            Assert.Equal(owner ? HttpStatusCode.BadRequest : HttpStatusCode.NotFound, response.StatusCode);
            if (owner) Assert.Contains("missing-idempotency-key", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Extension_write_rate_bucket_does_not_exhaust_the_same_accounts_web_bucket()
    {
        await using var factory = Factory(new Records(), true, ExtensionAuthOptions.EntryWriteScope, true, true);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-extension-token");
        for (var index = 0; index < 30; index++)
        {
            using var response = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", new { recordId=EntryId, revision="1", envelope="AQ" });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var limited = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", new { recordId=EntryId, revision="1", envelope="AQ" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
        client.DefaultRequestHeaders.Authorization = null;
        client.DefaultRequestHeaders.Add("Cookie", "__Host-PocketVault-Session=synthetic-cookie");
        using var web = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", new { recordId=EntryId, revision="1", envelope="AQ" });
        Assert.Equal(HttpStatusCode.BadRequest, web.StatusCode); // CSRF mantém-se obrigatório no percurso Web.
    }

    [Fact]
    public async Task Scoped_entry_create_update_replay_and_conflict_use_the_existing_write_pipeline()
    {
        var records = new Records();
        await using var factory = Factory(records, true, ExtensionAuthOptions.EntryWriteScope, true, true);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-extension-token");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var create = new { recordId=EntryId, revision="1", envelope="AQ" };
        using var first = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", create);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var replay = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", create);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(1, records.CreateCalls);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var update = await client.PutAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries/{EntryId:D}", new { expectedRevision="1", revision="2", envelope="Ag" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var conflict = await client.PutAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries/{EntryId:D}", new { expectedRevision="1", revision="2", envelope="Aw" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(2, records.CurrentRevision);
    }

    [Fact]
    public async Task Extension_writer_cannot_pin_arbitrary_revisions()
    {
        var records = new Records();
        await using var factory = Factory(records, true, ExtensionAuthOptions.EntryWriteScope, true, true);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-extension-token");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var highCreate = await client.PostAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries", new { recordId=EntryId, revision="4611686018427387904", envelope="AQ" });
        Assert.Equal(HttpStatusCode.BadRequest, highCreate.StatusCode);
        using var jump = await client.PutAsJsonAsync($"/api/vaults/{VaultId:D}/records/entries/{EntryId:D}", new { expectedRevision="1", revision="1000", envelope="Ag" });
        Assert.Equal(HttpStatusCode.BadRequest, jump.StatusCode);
        Assert.Equal(0, records.CreateCalls);
    }

    private static WebApplicationFactory<Program> Factory(Records records, bool ownsVault, string scope = "vault.read", bool writes = false, bool review = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PocketVault:ExtensionAuth:ClientId"] = "pocketvault-extension",
                ["PocketVault:ExtensionAuth:ExtensionId"] = "abcdefghijklmnopabcdefghijklmnop",
                ["PocketVault:ExtensionAuth:RedirectUris:0"] = "https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/",
                ["PocketVault:ExtensionAuth:Scopes:0"] = "vault.read",
                ["PocketVault:ExtensionAuth:Scopes:1"] = writes && review ? ExtensionAuthOptions.EntryWriteScope : null,
                ["PocketVault:ExtensionAuth:EntryWritesEnabled"] = writes.ToString(),
                ["PocketVault:ExtensionAuth:EntryWriteSecurityReviewApproved"] = review.ToString(),
                ["PocketVault:ExtensionAuth:CorsOrigins:0"] = "chrome-extension://abcdefghijklmnopabcdefghijklmnop"
            }.Where(entry => entry.Value is not null)));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IExtensionAuthStore>(); services.AddSingleton<IExtensionAuthStore>(new Extensions(scope));
                services.RemoveAll<IAuthStore>(); services.AddSingleton<IAuthStore>(new Owners(ownsVault));
                services.RemoveAll<IEncryptedVaultRecordStore>(); services.AddSingleton<IEncryptedVaultRecordStore>(records);
                services.RemoveAll<IIdempotencyStore>(); services.AddSingleton<IIdempotencyStore>(new SyntheticIdempotencyStore());
            });
        });

    private sealed class Extensions(string scope) : IExtensionAuthStore
    {
        public Task<ExtensionTokenSession?> ResolveTokenAsync(string token, CancellationToken ct) => Task.FromResult<ExtensionTokenSession?>(token == "synthetic-extension-token" ? new(AccountId, Guid.NewGuid(), "pocketvault-extension", scope, DateTimeOffset.UtcNow.AddMinutes(5)) : null);
        public Task<Guid> StartTransactionAsync(ExtensionAuthorizationRequest request, TimeSpan lifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task<ExtensionAuthTransaction?> GetTransactionAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> AuthenticateTransactionAsync(Guid id, Guid accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<(bool Success, bool ConsentRequired, ExtensionCode? Code)> CompleteConsentAsync(Guid id, bool consent, string scope, TimeSpan codeLifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task<ExtensionCode?> IssueCodeAsync(Guid id, TimeSpan codeLifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task<ExtensionAccessToken?> ExchangeCodeAsync(string code, string clientId, string redirectUri, string verifierHash, TimeSpan lifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task RevokeTokenAsync(string token, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Guid>> ListVaultsAsync(Guid accountId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Guid>>([]);
        public Task<IReadOnlyList<ExtensionGrant>> ListGrantsAsync(Guid accountId, CancellationToken ct) => Task.FromResult<IReadOnlyList<ExtensionGrant>>([]);
        public Task<bool> RevokeGrantAsync(Guid grantId, Guid accountId, CancellationToken ct) => Task.FromResult(false);
        public Task<Guid> StartManagementTransactionAsync(Guid accountId, Guid grantId, TimeSpan lifetime, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> ConsumeManagementTransactionAsync(Guid id, Guid accountId, Guid grantId, CancellationToken ct) => Task.FromResult(false);
    }

    private sealed class Owners(bool ownsVault) : IAuthStore
    {
        public Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken) => Task.FromResult(ownsVault && accountId == AccountId && vaultId == VaultId);
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult<AuthSession?>(token == "synthetic-cookie" ? new(AccountId, DateTimeOffset.UtcNow.AddMinutes(5)) : null);
        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private sealed class Records(params EncryptedVaultRecord[] values) : IEncryptedVaultRecordStore
    {
        private readonly IReadOnlyList<EncryptedVaultRecord> values = values;
        public int ListCalls { get; private set; }
        public int LastLimit { get; private set; }
        public int CreateCalls { get; private set; }
        public long CurrentRevision { get; private set; }
        public Task<EncryptedVaultRecordPage> ListPageAsync(Guid vaultId, EncryptedVaultRecordType type, Guid? afterRecordId, int limit, CancellationToken ct)
        {
            ListCalls++; LastLimit = limit;
            return Task.FromResult(new EncryptedVaultRecordPage(values, null));
        }
        public Task<bool> CursorExistsAsync(Guid vaultId, EncryptedVaultRecordType type, Guid recordId, CancellationToken ct) => Task.FromResult(values.Any(value => value.RecordId == recordId));
        public Task<EncryptedVaultRecord?> GetAsync(Guid vaultId, EncryptedVaultRecordType type, Guid recordId, CancellationToken ct) => Task.FromResult(values.SingleOrDefault(value => value.RecordId == recordId));
        public Task<EncryptedVaultRecordMutationResult> CreateAsync(Guid accountId, Guid vaultId, EncryptedVaultRecordType type, Guid recordId, long revision, byte[] envelope, long quotaBytes, CancellationToken ct)
        { CreateCalls++; CurrentRevision=revision; return Task.FromResult(EncryptedVaultRecordMutationResult.Applied); }
        public Task<EncryptedVaultRecordMutationResult> UpdateAsync(Guid accountId, Guid v, EncryptedVaultRecordType t, Guid id, long expected, long revision, byte[] e, long quotaBytes, CancellationToken ct)
        { if (expected!=CurrentRevision) return Task.FromResult(EncryptedVaultRecordMutationResult.Conflict); CurrentRevision=revision; return Task.FromResult(EncryptedVaultRecordMutationResult.Applied); }
        public Task<bool> DeleteAsync(Guid v, EncryptedVaultRecordType t, Guid id, long expected, long tombstoneRevision, CancellationToken ct) => throw new NotSupportedException();
        public Task<(long StoreVersion, IReadOnlyList<VaultChange> Changes)> ReadChangesAsync(Guid vaultId, long since, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<VaultSyncSnapshot> CreateSnapshotAsync(Guid vaultId, DateTimeOffset expiresUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<VaultSyncSnapshotPage?> ReadSnapshotAsync(Guid snapshotId, Guid vaultId, int offset, int limit, CancellationToken ct) => throw new NotSupportedException();
    }

    // Fixture sequencial do pipeline HTTP; as garantias SQL têm testes próprios.
    private sealed class SyntheticIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<(Guid,Guid),(byte[] Hash,IdempotencyDecision Decision)> _items = [];
        public Task<IdempotencyDecision> BeginAsync(Guid vaultId, Guid key, byte[] hash, CancellationToken ct)
        {
            if (_items.TryGetValue((vaultId,key),out var existing))
                return Task.FromResult(existing.Hash.AsSpan().SequenceEqual(hash) ? existing.Decision : new(IdempotencyState.Mismatch));
            _items[(vaultId,key)]=(hash,new(IdempotencyState.InProgress));
            return Task.FromResult(new IdempotencyDecision(IdempotencyState.New));
        }
        public Task CompleteAsync(Guid vaultId, Guid key, int status, byte[]? body, CancellationToken ct)
        { _items[(vaultId,key)]=(_items[(vaultId,key)].Hash,new(IdempotencyState.Replay,status,body)); return Task.CompletedTask; }
        public Task AbandonAsync(Guid vaultId, Guid key, CancellationToken ct) { _items.Remove((vaultId,key));return Task.CompletedTask; }
        public Task<int> PurgeAsync(TimeSpan age, CancellationToken ct, int maximum = int.MaxValue) => Task.FromResult(0);
    }
}
