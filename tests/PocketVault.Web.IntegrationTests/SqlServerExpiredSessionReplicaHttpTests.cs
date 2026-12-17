// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

[Collection(LegacyReplicaAuthorizationCollection.Name)]
public sealed class SqlServerExpiredSessionReplicaHttpTests : IAsyncLifetime
{
    private const string InitialVaultIdVariable = "PocketVault__WebAuthn__InitialVaultId";
    private readonly SqlServerDisposableFixture _fixture = new();
    private string? _previousInitialVaultId;
    private CustomerAccountPair _accounts = null!;
    private SqlServerAuthStore _auth = null!;
    private string _token = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private SyntheticSnapshotReader _reader = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _auth = new SqlServerAuthStore(_fixture.ConnectionString);
        var created = await _auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None);
        Assert.True(created.HasValue, "The active synthetic account must receive a SQL-backed session.");
        _token = created.Value.Token;
        _reader = new SyntheticSnapshotReader();
        _previousInitialVaultId = Environment.GetEnvironmentVariable(InitialVaultIdVariable);
        Environment.SetEnvironmentVariable(InitialVaultIdVariable, _accounts.VaultA.ToString("D"));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D")
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new SyntheticCloudEntitlementSource());
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(_auth);
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(_reader);
            });
        });
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        Environment.SetEnvironmentVariable(InitialVaultIdVariable, _previousInitialVaultId);
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Sql_expired_owner_session_is_denied_before_snapshot_reader_is_called()
    {
        Assert.Equal(_accounts.AccountA, (await _auth.ResolveSessionAsync(_token, CancellationToken.None))?.AccountId);
        Assert.True(await _auth.HasOwnerAccessAsync(_accounts.AccountA, _accounts.VaultA, CancellationToken.None));

        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var validRequest = CookieRequest(_token);
        using var validResponse = await client.SendAsync(validRequest);
        Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        Assert.Equal("no-store", Assert.Single(validResponse.Headers.GetValues("Cache-Control")));
        Assert.Equal(1, _reader.ReadCount);

        await ExpireSessionAsync();
        Assert.Null(await _auth.ResolveSessionAsync(_token, CancellationToken.None));

        using var expiredRequest = CookieRequest(_token);
        using var expiredResponse = await client.SendAsync(expiredRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        Assert.Equal("no-store", Assert.Single(expiredResponse.Headers.GetValues("Cache-Control")));
        Assert.Equal(1, _reader.ReadCount);
    }

    private async Task ExpireSessionAsync()
    {
        var rawToken = Convert.FromBase64String(_token.Replace('-', '+').Replace('_', '/') + new string('=', (4 - _token.Length % 4) % 4));
        var tokenHash = SHA256.HashData(rawToken);
        CryptographicOperations.ZeroMemory(rawToken);
        try
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE web_sessions SET created_utc=DATEADD(day,-1,SYSDATETIMEOFFSET()), expires_utc=DATEADD(second,-1,SYSDATETIMEOFFSET()) WHERE token_hash=@hash AND revoked_utc IS NULL;";
            command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = tokenHash;
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tokenHash);
        }
    }

    private static HttpRequestMessage CookieRequest(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/vault/replica");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={token}");
        return request;
    }

    private sealed class SyntheticSnapshotReader : IEncryptedVaultSnapshotReader
    {
        public int ReadCount { get; private set; }

        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            var header = new EncryptedVaultHeader(2, 1, vaultId, 1, 8192, 1, 1,
                new byte[16], Guid.NewGuid(), new byte[126]);
            return Task.FromResult(new EncryptedVaultReplicaSnapshot(2, header, [], []));
        }
    }
}
