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
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountQuotaHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _session = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _session = (await new SqlServerAuthStore(_fixture.ConnectionString)
            .CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                    ["Vault:WritesEnabled"] = "true"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new ActiveQuotaSource(34));
                services.RemoveAll<ICloudQuotaReservationStore>();
                services.AddSingleton<ICloudQuotaReservationStore, SqlServerCloudQuotaReservationStore>();
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Concurrent_record_creates_cannot_exceed_the_account_quota()
    {
        using var client = _factory.CreateClient();
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        tokenRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var tokenResponse = await client.SendAsync(tokenRequest);
        tokenResponse.EnsureSuccessStatusCode();
        var tokenJson = await tokenResponse.Content.ReadFromJsonAsync<JsonElement>();
        var antiforgeryCookie = Assert.Single(tokenResponse.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];
        var requestToken = tokenJson.GetProperty("requestToken").GetString();

        Task<HttpResponseMessage> CreateAsync() => SendCreateAsync(client, antiforgeryCookie, requestToken,
            Guid.NewGuid(), Guid.NewGuid());
        // The fixture uses 33 logical bytes; only one additional encrypted byte fits.
        var concurrent = await Task.WhenAll(CreateAsync(), CreateAsync());
        try
        {
            var observedStatuses = string.Join(",", concurrent.Select(response => (int)response.StatusCode));
            Assert.True(concurrent.Count(response => response.StatusCode == HttpStatusCode.Created) == 1,
                $"Expected one accepted create. HTTP statuses: {observedStatuses}");
            Assert.True(concurrent.Count(response => response.StatusCode == HttpStatusCode.RequestEntityTooLarge) == 1,
                $"Expected one quota rejection. HTTP statuses: {observedStatuses}");
            Assert.Equal(2, await CountRecordsAsync());

            using var update = await SendUpdateAsync(client, antiforgeryCookie, requestToken, _accounts.RecordA,
                Convert.ToBase64String(new byte[34]).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, update.StatusCode);
            Assert.Equal(32, await ReadRecordBytesAsync(_accounts.RecordA));
        }
        finally
        {
            foreach (var response in concurrent) response.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendCreateAsync(HttpClient client, string antiforgeryCookie,
        string? requestToken, Guid recordId, Guid operationId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries")
        {
            Content = JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ" })
        };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", requestToken);
        request.Headers.Add("Idempotency-Key", operationId.ToString("D"));
        return await client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendUpdateAsync(HttpClient client, string antiforgeryCookie,
        string? requestToken, Guid recordId, string envelope)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{recordId:D}")
        {
            Content = JsonContent.Create(new { ExpectedRevision = "1", Revision = "2", Envelope = envelope })
        };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", requestToken);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        return await client.SendAsync(request);
    }

    private async Task<int> CountRecordsAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM encrypted_vault_records WHERE vault_id=@vault;";
        command.Parameters.AddWithValue("@vault", _accounts.VaultA);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<int> ReadRecordBytesAsync(Guid recordId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DATALENGTH(envelope) FROM encrypted_vault_records WHERE vault_id=@vault AND record_id=@record AND is_deleted=0;";
        command.Parameters.AddWithValue("@vault", _accounts.VaultA);
        command.Parameters.AddWithValue("@record", recordId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private sealed class ActiveQuotaSource(long bytes) : ICloudEntitlementSource
    {
        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Active, new EntitlementState(false,
                new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), bytes)));
        }
    }
}
