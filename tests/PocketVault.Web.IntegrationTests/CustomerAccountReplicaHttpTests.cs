// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountReplicaHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _accountAToken = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _accountAToken = "synthetic-account-a";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D"),
                    ["Vault:ReplicaSource"] = "Store",
                    ["Vault:WritesEnabled"] = "false"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(new SyntheticAuthStore(_accounts.AccountA, _accounts.VaultA));
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(new SyntheticSnapshotReader(_accounts.VaultA));
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task AccountA_cannot_read_accountB_replica_by_known_vault_id()
    {
        using var client = CreateClient();
        using var denied = await client.GetAsync($"/api/vaults/{_accounts.VaultB:D}/replica");
        using var own = await client.GetAsync($"/api/vaults/{_accounts.VaultA:D}/replica");

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal("no-store", Assert.Single(denied.Headers.GetValues("Cache-Control")));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var ownBody = await own.Content.ReadAsStringAsync();
        Assert.Contains(Base64UrlBigEndian(_accounts.VaultA), ownBody, StringComparison.Ordinal);
        Assert.DoesNotContain(Base64UrlBigEndian(_accounts.VaultB), ownBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccountA_cannot_initialize_or_replace_accountB_vault_header()
    {
        using var client = CreateClient();
        var before = await ReadHeaderDigestAsync(_accounts.VaultB);
        using var check = await client.GetAsync($"/api/vaults/{_accounts.VaultB:D}/initialize");
        var antiforgery = await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/vaults/{_accounts.VaultB:D}/initialize")
        {
            Content = JsonContent.Create(new
            {
                formatVersion = (byte)2, schemaVersion = 1u, vaultId = Base64UrlBigEndian(_accounts.VaultB),
                kdfAlgorithm = (byte)1, kdfMemoryKiB = 262144, kdfIterations = 3, kdfParallelism = 4,
                salt = Base64Url(new byte[16]), vaultKeyId = Base64UrlBigEndian(Guid.NewGuid()), wrappedVaultKey = Base64Url(new byte[126])
            })
        };
        request.Headers.Add("RequestVerificationToken", antiforgery.GetProperty("requestToken").GetString());
        using var post = await client.SendAsync(request);
        var after = await ReadHeaderDigestAsync(_accounts.VaultB);

        Assert.Equal(HttpStatusCode.NotFound, check.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task Anonymous_replica_requests_are_denied_in_testing_environment()
    {
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync($"/api/vaults/{_accounts.VaultA:D}/replica");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private HttpClient CreateClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-PocketVault-Session={_accountAToken}");
        return client;
    }

    private async Task<string> ReadHeaderDigestAsync(Guid vaultId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT(format_version,'|',schema_version,'|',kdf_algorithm,'|',kdf_memory_kib,'|',kdf_iterations,'|',kdf_parallelism,'|',CONVERT(varchar(max),salt,2),'|',CONVERT(varchar(36),vault_key_id),'|',CONVERT(varchar(max),wrapped_vault_key,2))), 2) FROM vault_headers WHERE vault_id=@vault;";
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = vaultId;
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static string Base64UrlBigEndian(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Base64Url(bytes.ToArray());
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class SyntheticAuthStore(Guid accountId, Guid vaultId) : IAuthStore
    {
        public Task<bool> IsActiveAccountAsync(Guid requestedAccountId, CancellationToken cancellationToken) => Task.FromResult(requestedAccountId == accountId);
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid requestedAccountId, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) => Task.FromResult<AuthSession?>(token == "synthetic-account-a" ? new(accountId, DateTimeOffset.UtcNow.AddHours(1)) : null);
        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid requestedAccountId, string currentToken, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<bool> HasOwnerAccessAsync(Guid requestedAccountId, Guid requestedVaultId, CancellationToken cancellationToken) => Task.FromResult(requestedAccountId == accountId && requestedVaultId == vaultId);
    }

    private sealed class SyntheticSnapshotReader(Guid vaultId) : IEncryptedVaultSnapshotReader
    {
        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid requestedVaultId, CancellationToken cancellationToken = default)
        {
            if (requestedVaultId != vaultId) throw new EncryptedVaultReplicaUnavailableException();
            var header = new EncryptedVaultHeader(2, 1, vaultId, 1, 262144, 3, 4,
                new byte[16], Guid.NewGuid(), new byte[126]);
            return Task.FromResult(new EncryptedVaultReplicaSnapshot(2, header,
                [new EncryptedVaultEntry(Guid.NewGuid(), [1, 2, 3])], []));
        }
    }
}
