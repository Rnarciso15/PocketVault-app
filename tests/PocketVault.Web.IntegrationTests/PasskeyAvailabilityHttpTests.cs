// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class PasskeyAvailabilityHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture = new();
    public async Task InitializeAsync()
    {
        await fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(fixture.ConnectionString)).MigrateAsync();
    }
    public Task DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task Discoverable_login_options_are_not_bound_to_an_empty_account()
    {
        var recording = new RecordingChallenges();
        await using var factory = CreateFactory(recording);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost")
        });
        var antiforgery = await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        client.DefaultRequestHeaders.Add("RequestVerificationToken", antiforgery.GetProperty("requestToken").GetString());
        using var response = await client.PostAsJsonAsync("/api/auth/login/passkey/begin", new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(recording.State);
        using var state = JsonDocument.Parse(recording.State);
        Assert.DoesNotContain(state.RootElement.EnumerateObject().Where(x => x.Value.ValueKind != JsonValueKind.Null).Select(x => x.Name),
            name => name.Equals("userId", StringComparison.OrdinalIgnoreCase));
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        var options = result.GetProperty("options");
        Assert.Equal("localhost", options.GetProperty("rpId").GetString());
        Assert.False(options.TryGetProperty("allowCredentials", out var allowed) && allowed.GetArrayLength() != 0);
    }

    [Theory]
    [InlineData("/api/auth/login/passkey/begin")]
    [InlineData("/api/auth/login/passkey/complete")]
    public async Task Store_outage_returns_503_without_exposing_the_exception(string path)
    {
        var unavailable = new UnavailableChallenges();
        await using var factory = CreateFactory(unavailable);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost")
        });
        var antiforgery = await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        client.DefaultRequestHeaders.Add("RequestVerificationToken", antiforgery.GetProperty("requestToken").GetString());
        using var response = await client.PostAsJsonAsync(path, new { ChallengeId = Guid.NewGuid(), CredentialJson = "{}" });
        Assert.True(unavailable.Calls > 0);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }

    private WebApplicationFactory<Program> CreateFactory(IPasskeyChallengeStore store) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["PocketVault:WebAuthn:RpId"] = "localhost",
                    ["PocketVault:WebAuthn:AllowedOrigin"] = "https://localhost"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(fixture.ConnectionString));
                services.RemoveAll<IPasskeyChallengeStore>();
                services.AddSingleton<IPasskeyChallengeStore>(store);
                services.RemoveAll<PasskeyRpConfiguration>();
                services.AddSingleton(new PasskeyRpConfiguration("localhost", "https://localhost"));
                services.PostConfigure<Microsoft.AspNetCore.Identity.IdentityPasskeyOptions>(options => options.ServerDomain = "localhost");
            });
        });

    private sealed class UnavailableChallenges : IPasskeyChallengeStore
    {
        public int Calls { get; private set; }
        public Task<bool> CreateAsync(PasskeyChallenge challenge, CancellationToken cancellationToken)
        { Calls++; throw new PasskeyChallengeUnavailableException(); }
        public Task<PasskeyChallenge?> ConsumeAsync(Guid challengeId, PasskeyCeremonyPurpose purpose, Guid? accountId,
            DateTimeOffset now, CancellationToken cancellationToken)
        { Calls++; throw new PasskeyChallengeUnavailableException(); }
    }

    private sealed class RecordingChallenges : IPasskeyChallengeStore
    {
        public string? State { get; private set; }
        public Task<bool> CreateAsync(PasskeyChallenge challenge, CancellationToken cancellationToken)
        { State = challenge.StateJson; return Task.FromResult(true); }
        public Task<PasskeyChallenge?> ConsumeAsync(Guid challengeId, PasskeyCeremonyPurpose purpose, Guid? accountId,
            DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<PasskeyChallenge?>(null);
    }
}
