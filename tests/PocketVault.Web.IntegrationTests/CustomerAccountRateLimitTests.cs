// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountRateLimitTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _sessionA = null!;
    private string _sessionB = null!;
    private string _sessionC = null!;
    private string _desktopA = null!;
    private string _desktopB = null!;
    private string _desktopC = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@accountB,@vault,1),(@accountC,@vault,1);";
            command.Parameters.Add("@accountB", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountB;
            command.Parameters.Add("@accountC", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountWithoutVault;
            command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.VaultA;
            await command.ExecuteNonQueryAsync();
        }

        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        _sessionA = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _sessionB = (await auth.CreateSessionAsync(_accounts.AccountB, CancellationToken.None))!.Value.Token;
        _sessionC = (await auth.CreateSessionAsync(_accounts.AccountWithoutVault, CancellationToken.None))!.Value.Token;
        var desktop = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        _desktopA = (await desktop.CreateAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(), "Synthetic A", CancellationToken.None))!.Value.Token;
        _desktopB = (await desktop.CreateAsync(_accounts.AccountB, _accounts.VaultA, Guid.NewGuid(), "Synthetic B", CancellationToken.None))!.Value.Token;
        _desktopC = (await desktop.CreateAsync(_accounts.AccountWithoutVault, _accounts.VaultA, Guid.NewGuid(), "Synthetic C", CancellationToken.None))!.Value.Token;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PocketVault:WebAuthn:InitialVaultId"] = _accounts.VaultA.ToString("D"),
                ["PocketVault:ExtensionAuth:ClientId"] = "synthetic-extension",
                ["PocketVault:ExtensionAuth:ExtensionId"] = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                ["PocketVault:ExtensionAuth:RedirectUris:0"] = "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.chromiumapp.org/",
                ["PocketVault:ExtensionAuth:Scopes:0"] = "vault.read",
                ["PocketVault:ExtensionAuth:CorsOrigins:0"] = "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                // Tetos globais baixos (os valores de produção são muito superiores): estes testes exercitam o último recurso.
                ["PocketVault:RateLimits:AuthGlobalPerMinute"] = "20",
                ["PocketVault:RateLimits:VaultReadsGlobalPerMinute"] = "60",
                ["PocketVault:RateLimits:VaultWritesGlobalPerMinute"] = "60"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new SyntheticCloudEntitlementSource());
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Reads_are_partitioned_by_account_and_remote_address_and_keep_a_global_cap()
    {
        using var client = _factory.CreateClient();
        var path = $"/api/vaults/{_accounts.VaultA:D}/records/entries";

        for (var index = 0; index < 30; index++)
        {
            using var response = await SendReadAsync(client, path, _sessionA, $"198.51.100.{index + 1}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var accountB = await SendReadAsync(client, path, _sessionB, "203.0.113.250"))
            Assert.Equal(HttpStatusCode.OK, accountB.StatusCode);
        for (var index = 1; index < 30; index++)
        {
            using var response = await SendReadAsync(client, path, _sessionB, $"203.0.113.{index}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var thirdAccount = await SendReadAsync(client, path, _sessionC, "192.0.2.44");
        Assert.Equal(HttpStatusCode.TooManyRequests, thirdAccount.StatusCode);
    }

    [Fact]
    public async Task Writes_are_partitioned_by_account_and_remote_address_and_keep_a_global_cap()
    {
        using var client = _factory.CreateClient();
        var path = $"/api/vaults/{_accounts.VaultA:D}/sync-snapshots";
        for (var index = 0; index < 30; index++)
        {
            using var response = await SendSnapshotAsync(client, path, _desktopA, $"198.51.100.{index + 1}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        for (var index = 0; index < 30; index++)
        {
            using var response = await SendSnapshotAsync(client, path, _desktopB, $"203.0.113.{index + 1}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var thirdAccount = await SendSnapshotAsync(client, path, _desktopC, "192.0.2.44");
        Assert.Equal(HttpStatusCode.TooManyRequests, thirdAccount.StatusCode);
    }

    [Fact]
    public async Task Authentication_rate_limit_keeps_the_service_wide_cap()
    {
        using var client = _factory.CreateClient();
        for (var index = 0; index < 20; index++)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/register/begin", new
            {
                email = $"synthetic-{index}@example.invalid",
                password = "Synthetic test-only password 2026!",
                bootstrapCode = "not-a-valid-bootstrap-code"
            });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync("/api/auth/register/begin", new
        {
            email = "synthetic-last@example.invalid",
            password = "Synthetic test-only password 2026!",
            bootstrapCode = "not-a-valid-bootstrap-code"
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Extension_token_endpoint_uses_the_authentication_limit()
    {
        using var client = _factory.CreateClient();
        for (var index = 0; index < 20; index++)
        {
            using var response = await client.PostAsJsonAsync("/connect/token", new
            {
                grant_type = "invalid",
                code = "",
                redirect_uri = "",
                client_id = "",
                code_verifier = ""
            });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync("/connect/token", new
        {
            grant_type = "invalid",
            code = "",
            redirect_uri = "",
            client_id = "",
            code_verifier = ""
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private static Task<HttpResponseMessage> SendReadAsync(HttpClient client, string path, string cookie, string untrustedForwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={cookie}");
        request.Headers.Add("X-Forwarded-For", untrustedForwardedFor);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SendSnapshotAsync(HttpClient client, string path, string bearer, string untrustedForwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        request.Headers.Add("X-Forwarded-For", untrustedForwardedFor);
        return client.SendAsync(request);
    }
}
