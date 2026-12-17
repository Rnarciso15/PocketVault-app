// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class EncryptedReplicaTenantHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private Guid _initializableVault;
    private string _sessionA = null!;
    private string _sessionB = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private MutableSyntheticCloudEntitlementSource _entitlements = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _initializableVault = Guid.NewGuid();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);";
            command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = _initializableVault;
            command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountA;
            await command.ExecuteNonQueryAsync();
        }

        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        var sessionA = await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None);
        var sessionB = await auth.CreateSessionAsync(_accounts.AccountB, CancellationToken.None);
        Assert.True(sessionA.HasValue);
        Assert.True(sessionB.HasValue);
        _sessionA = sessionA.Value.Token;
        _sessionB = sessionB.Value.Token;
        _entitlements = new MutableSyntheticCloudEntitlementSource();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.UseSetting("Vault:ReplicaSource", "Store");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D"),
                ["Vault:ReplicaSource"] = "Store"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(_entitlements);
            });
        });
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Replica_reads_are_scoped_to_the_requested_vault_and_active_account_entitlement()
    {
        using var accountA = CreateClient(_sessionA);

        _entitlements.EntitledAccountId = _accounts.AccountA;
        foreach (var status in new[] { CloudEntitlementStatus.Unknown, CloudEntitlementStatus.Expired,
                     CloudEntitlementStatus.Revoked, CloudEntitlementStatus.Unavailable })
        {
            _entitlements.Status = status;
            using var denied = await accountA.GetAsync($"/api/vaults/{_accounts.VaultA:D}/replica");
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("no-store", Assert.Single(denied.Headers.GetValues("Cache-Control")));
        }

        _entitlements.Status = CloudEntitlementStatus.Active;

        using var own = await accountA.GetAsync($"/api/vaults/{_accounts.VaultA:D}/replica");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("no-store", Assert.Single(own.Headers.GetValues("Cache-Control")));
        using var bodyA = JsonDocument.Parse(await own.Content.ReadAsStringAsync());
        Assert.Equal(Base64UrlBigEndian(_accounts.VaultA), bodyA.RootElement.GetProperty("header").GetProperty("vaultId").GetString());
        Assert.Contains(Base64UrlBigEndian(_accounts.RecordA), bodyA.RootElement.GetProperty("entries").GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(Base64UrlBigEndian(_accounts.VaultB), bodyA.RootElement.GetRawText(), StringComparison.Ordinal);

        var beforeCrossVault = _entitlements.CallCount;
        using var crossVault = await accountA.GetAsync($"/api/vaults/{_accounts.VaultB:D}/replica");
        Assert.Equal(HttpStatusCode.NotFound, crossVault.StatusCode);
        Assert.Equal("no-store", Assert.Single(crossVault.Headers.GetValues("Cache-Control")));
        Assert.Equal(beforeCrossVault, _entitlements.CallCount);

        using var accountB = CreateClient(_sessionB);
        using var wrongEntitlement = await accountB.GetAsync($"/api/vaults/{_accounts.VaultB:D}/replica");
        Assert.Equal(HttpStatusCode.Forbidden, wrongEntitlement.StatusCode);
        _entitlements.EntitledAccountId = _accounts.AccountB;
        using var ownB = await accountB.GetAsync($"/api/vaults/{_accounts.VaultB:D}/replica");
        Assert.Equal(HttpStatusCode.OK, ownB.StatusCode);
        using var bodyB = JsonDocument.Parse(await ownB.Content.ReadAsStringAsync());
        Assert.Equal(Base64UrlBigEndian(_accounts.VaultB), bodyB.RootElement.GetProperty("header").GetProperty("vaultId").GetString());
        Assert.Contains(Base64UrlBigEndian(_accounts.RecordB), bodyB.RootElement.GetProperty("entries").GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(Base64UrlBigEndian(_accounts.VaultA), bodyB.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Vault_initialization_requires_entitlement_ownership_and_antiforgery()
    {
        using var anonymous = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonymousResponse = await anonymous.GetAsync($"/api/vaults/{_initializableVault:D}/initialize");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var accountA = CreateClient(_sessionA);
        using var denied = await accountA.GetAsync($"/api/vaults/{_initializableVault:D}/initialize");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        _entitlements.Status = CloudEntitlementStatus.Active;
        _entitlements.EntitledAccountId = _accounts.AccountA;
        using var accountB = CreateClient(_sessionB);
        var callsBeforeCrossVault = _entitlements.CallCount;
        using var crossVault = await accountB.GetAsync($"/api/vaults/{_initializableVault:D}/initialize");
        Assert.Equal(HttpStatusCode.NotFound, crossVault.StatusCode);
        Assert.Equal(callsBeforeCrossVault, _entitlements.CallCount);

        using var allowed = await accountA.GetAsync($"/api/vaults/{_initializableVault:D}/initialize");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal("no-store", Assert.Single(allowed.Headers.GetValues("Cache-Control")));
        Assert.True((await allowed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canInitialize").GetBoolean());

        var antiforgery = await accountA.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        var requestToken = antiforgery.GetProperty("requestToken").GetString()!;
        var requestBody = InitializationBody(_initializableVault);
        using var createRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/vaults/{_initializableVault:D}/initialize")
        {
            Content = JsonContent.Create(requestBody)
        };
        createRequest.Headers.Add("RequestVerificationToken", requestToken);
        using var created = await accountA.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.NotNull(await new SqlServerVaultHeaderStore(_fixture.ConnectionString).GetAsync(_initializableVault, CancellationToken.None));

        var before = await HeaderDigestAsync(_accounts.VaultB);
        using var crossWrite = new HttpRequestMessage(HttpMethod.Post, $"/api/vaults/{_accounts.VaultB:D}/initialize")
        {
            Content = JsonContent.Create(InitializationBody(_accounts.VaultB))
        };
        crossWrite.Headers.Add("RequestVerificationToken", requestToken);
        using var rejected = await accountA.SendAsync(crossWrite);
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        Assert.Equal(before, await HeaderDigestAsync(_accounts.VaultB));
    }

    private HttpClient CreateClient(string session)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-PocketVault-Session={session}");
        return client;
    }

    private async Task<string?> HeaderDigestAsync(Guid vaultId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT(format_version,'|',schema_version,'|',kdf_algorithm,'|',kdf_memory_kib,'|',kdf_iterations,'|',kdf_parallelism,'|',CONVERT(varchar(max),salt,2),'|',CONVERT(varchar(36),vault_key_id),'|',CONVERT(varchar(max),wrapped_vault_key,2))), 2) FROM vault_headers WHERE vault_id=@vault;";
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = vaultId;
        return (string?)await command.ExecuteScalarAsync();
    }

    private static object InitializationBody(Guid vaultId) => new
    {
        formatVersion = (byte)2,
        schemaVersion = 1u,
        vaultId = Base64UrlBigEndian(vaultId),
        kdfAlgorithm = (byte)1,
        kdfMemoryKiB = 262_144,
        kdfIterations = 3,
        kdfParallelism = 4,
        salt = Base64Url(new byte[16]),
        vaultKeyId = Base64UrlBigEndian(Guid.NewGuid()),
        wrappedVaultKey = Base64Url(new byte[126])
    };

    private static string Base64UrlBigEndian(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Base64Url(bytes.ToArray());
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
