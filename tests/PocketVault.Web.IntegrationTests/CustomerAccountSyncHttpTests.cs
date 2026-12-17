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

public sealed class CustomerAccountSyncHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;
    private string _sessionA = null!;
    private string _sessionB = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        _sessionA = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _sessionB = (await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["Vault:WritesEnabled"] = "true"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new ActiveSyntheticEntitlement());
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Two_synthetic_clients_reconcile_concurrent_changes_reconnect_and_session_revocation()
    {
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();
        var antiforgeryA = await GetAntiforgeryAsync(clientA, _sessionA);
        var antiforgeryB = await GetAntiforgeryAsync(clientB, _sessionB);
        var recordId = Guid.NewGuid();
        using var baseline = await ReadChangesAsync(clientA, _sessionA, antiforgeryA, 0);
        using var baselineJson = JsonDocument.Parse(await baseline.Content.ReadAsStringAsync());
        var baselineCursor = long.Parse(baselineJson.RootElement.GetProperty("storeVersion").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        using var created = await SendAsync(clientA, _sessionA, antiforgeryA, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries",
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ" }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var initialChanges = await ReadChangesAsync(clientB, _sessionB, antiforgeryB, baselineCursor);
        using var initialJson = JsonDocument.Parse(await initialChanges.Content.ReadAsStringAsync());
        var firstChange = Assert.Single(initialJson.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal("AQ", firstChange.GetProperty("envelope").GetString());
        var offlineCursor = long.Parse(initialJson.RootElement.GetProperty("storeVersion").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updateA = UpdateAfterGateAsync(clientA, _sessionA, antiforgeryA, recordId, "Ag", gate.Task);
        var updateB = UpdateAfterGateAsync(clientB, _sessionB, antiforgeryB, recordId, "Aw", gate.Task);
        gate.TrySetResult();
        using var responseA = await updateA;
        using var responseB = await updateB;
        Assert.Equal(1, new[] { responseA.StatusCode, responseB.StatusCode }.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(1, new[] { responseA.StatusCode, responseB.StatusCode }.Count(status => status == HttpStatusCode.Conflict));
        var winningEnvelope = responseA.IsSuccessStatusCode ? "Ag" : "Aw";

        using var conflictRecovery = await ReadChangesAsync(clientB, _sessionB, antiforgeryB, offlineCursor);
        using var conflictJson = JsonDocument.Parse(await conflictRecovery.Content.ReadAsStringAsync());
        var resolvedChange = Assert.Single(conflictJson.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal("2", resolvedChange.GetProperty("revision").GetString());
        Assert.Equal(winningEnvelope, resolvedChange.GetProperty("envelope").GetString());
        var conflictCursor = long.Parse(conflictJson.RootElement.GetProperty("storeVersion").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        using var laterCreate = await SendAsync(clientA, _sessionA, antiforgeryA, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries",
            JsonContent.Create(new { RecordId = Guid.NewGuid(), Revision = "1", Envelope = "Aw" }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, laterCreate.StatusCode);
        using var reconnectedChanges = await ReadChangesAsync(clientB, _sessionB, antiforgeryB, conflictCursor);
        using var reconnectJson = JsonDocument.Parse(await reconnectedChanges.Content.ReadAsStringAsync());
        Assert.Equal("Aw", Assert.Single(reconnectJson.RootElement.GetProperty("changes").EnumerateArray())
            .GetProperty("envelope").GetString());

        await new SqlServerAuthStore(_fixture.ConnectionString).RevokeSessionAsync(_sessionB, CancellationToken.None);
        using var revoked = await SendAsync(clientB, _sessionB, antiforgeryB, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/changes?since={conflictCursor}");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

        using var clientAStillActive = await SendAsync(clientA, _sessionA, antiforgeryA, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/changes?since={conflictCursor}");
        Assert.Equal(HttpStatusCode.OK, clientAStillActive.StatusCode);
    }

    private async Task<HttpResponseMessage> UpdateAfterGateAsync(HttpClient client, string session,
        (string Cookie, string? Token) antiforgery, Guid recordId, string envelope, Task gate)
    {
        await gate;
        return await SendAsync(client, session, antiforgery, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/records/entries/{recordId:D}",
            JsonContent.Create(new { ExpectedRevision = "1", Revision = "2", Envelope = envelope }), Guid.NewGuid());
    }

    private async Task<HttpResponseMessage> ReadChangesAsync(HttpClient client, string session,
        (string Cookie, string? Token) antiforgery, long since) =>
        await SendAsync(client, session, antiforgery, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/changes?since={since.ToString(System.Globalization.CultureInfo.InvariantCulture)}", null);

    private static async Task<(string Cookie, string? Token)> GetAntiforgeryAsync(HttpClient client, string session)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={session}");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0], json.GetProperty("requestToken").GetString());
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string session,
        (string Cookie, string? Token) antiforgery, HttpMethod method, string path, HttpContent? content = null, Guid? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={session}; {antiforgery.Cookie}");
        if (antiforgery.Token is not null) request.Headers.Add("RequestVerificationToken", antiforgery.Token);
        if (idempotencyKey is { } key) request.Headers.Add("Idempotency-Key", key.ToString("D"));
        return client.SendAsync(request);
    }

    private sealed class ActiveSyntheticEntitlement : ICloudEntitlementSource
    {
        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Active,
                new EntitlementState(false, new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), 2_000_000)));
        }
    }
}
