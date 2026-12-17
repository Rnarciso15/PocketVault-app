// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;

namespace PocketVault.Web.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LegacyReplicaAuthorizationCollection
{
    public const string Name = "Legacy replica authorization";
}

[Collection(LegacyReplicaAuthorizationCollection.Name)]
public sealed class LegacyReplicaAuthorizationHttpTests
{
    private static readonly Guid AccountA = Guid.Parse("15000000-0000-0000-0000-000000000001");
    private static readonly Guid AccountB = Guid.Parse("15000000-0000-0000-0000-000000000002");
    private static readonly Guid VaultA = WebAccountConfiguration.DevelopmentInitialVaultId;
    private static readonly Guid VaultB = Guid.Parse("25000000-0000-0000-0000-000000000002");
    private const string InitialVaultIdVariable = "PocketVault__WebAuthn__InitialVaultId";

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public async Task Anonymous_legacy_replica_requests_are_denied_without_reading_snapshot(string environment)
    {
        await using var harness = await CreateHarnessAsync(environment);
        using var response = await harness.Client.GetAsync("/api/vault/replica");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(0, harness.Reader.ReadCount);
    }

    [Fact]
    public void Production_host_fails_closed_when_authentication_configuration_is_missing()
    {
        using var environmentValues = new EnvironmentValues();
        Environment.SetEnvironmentVariable(InitialVaultIdVariable, VaultA.ToString("D"));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder, Environments.Production);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["AllowedHosts"] = "vault.example"
                }));
        });

        var error = Assert.ThrowsAny<InvalidOperationException>(() => factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));

        Assert.Equal("PocketVault Web authentication configuration is incomplete.", error.Message);
    }

    [Fact]
    public async Task Invalid_cookie_credential_is_denied_without_reading_snapshot()
    {
        await using var harness = await CreateHarnessAsync("Testing");
        using var request = CookieRequest("invalid-session");
        using var response = await harness.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(0, harness.Reader.ReadCount);
    }

    [Fact]
    public async Task Credential_for_another_purpose_is_denied_without_reading_snapshot()
    {
        await using var harness = await CreateHarnessAsync("Testing");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/vault/replica");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "synthetic-extension-token");
        using var response = await harness.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(0, harness.Reader.ReadCount);
    }

    [Fact]
    public async Task Authenticated_account_without_ownership_is_denied_without_reading_snapshot()
    {
        await using var harness = await CreateHarnessAsync("Testing");
        using var request = CookieRequest("account-b-session");
        using var response = await harness.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(0, harness.Reader.ReadCount);
    }

    [Fact]
    public async Task Owner_session_can_read_legacy_replica_after_ownership_check()
    {
        await using var harness = await CreateHarnessAsync("Testing");
        using var request = CookieRequest("account-a-session");
        using var response = await harness.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(1, harness.Reader.ReadCount);
        Assert.Equal(VaultA, harness.Reader.LastVaultId);
    }

    [Fact]
    public async Task Account_cannot_read_another_accounts_parameterized_replica()
    {
        await using var harness = await CreateHarnessAsync("Testing");
        using var request = CookieRequest("account-a-session", $"/api/vaults/{VaultB:D}/replica");
        using var response = await harness.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(0, harness.Reader.ReadCount);
    }

    private static HttpRequestMessage CookieRequest(string token, string path = "/api/vault/replica")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={token}");
        return request;
    }

    private static async Task<Harness> CreateHarnessAsync(string environment)
    {
        var reader = new SyntheticOriginSnapshotReader();
        var environmentValues = new EnvironmentValues();
        var webRoot = (string?)null;
        var hostEnvironment = environment;
        Environment.SetEnvironmentVariable(InitialVaultIdVariable, VaultA.ToString("D"));
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder, hostEnvironment);
            if (webRoot is not null) builder.UseWebRoot(webRoot);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(new SyntheticAuthStore());
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(new SyntheticIdentityStore());
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new SyntheticCloudEntitlementSource());
                services.RemoveAll<IDesktopClientStore>();
                services.AddSingleton<IDesktopClientStore>(new RejectingDesktopClientStore());
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(reader);
            });
        });
        try
        {
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            return new Harness(factory, client, reader, environmentValues, webRoot);
        }
        catch
        {
            await factory.DisposeAsync();
            environmentValues.Dispose();
            if (webRoot is not null && Directory.Exists(webRoot)) Directory.Delete(webRoot, recursive: true);
            throw;
        }
    }

    private sealed class Harness(WebApplicationFactory<Program> factory, HttpClient client,
        SyntheticOriginSnapshotReader reader, EnvironmentValues environmentValues, string? webRoot) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;
        public SyntheticOriginSnapshotReader Reader { get; } = reader;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
            environmentValues.Dispose();
            if (webRoot is not null && Directory.Exists(webRoot)) Directory.Delete(webRoot, recursive: true);
        }
    }

    private sealed class EnvironmentValues : IDisposable
    {
        private readonly Dictionary<string, string?> _previous = new()
        {
            [InitialVaultIdVariable] = Environment.GetEnvironmentVariable(InitialVaultIdVariable)
        };

        public void Dispose()
        {
            foreach (var pair in _previous) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    private sealed class SyntheticAuthStore : IAuthStore
    {
        public Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(accountId == AccountA || accountId == AccountB);
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) => Task.FromResult<AuthSession?>(token switch
        {
            "account-a-session" => new AuthSession(AccountA, DateTimeOffset.UtcNow.AddHours(1)),
            "account-b-session" => new AuthSession(AccountB, DateTimeOffset.UtcNow.AddHours(1)),
            _ => null
        });
        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken) => Task.FromResult(accountId == AccountA && vaultId == VaultA);
    }

    private sealed class RejectingDesktopClientStore : IDesktopClientStore
    {
        public Task<(string Token, DesktopClientSession Session)?> CreateAsync(Guid accountId, Guid vaultId, Guid clientId, string displayName, CancellationToken cancellationToken, Guid? accountDeviceId = null) => Task.FromResult<(string Token, DesktopClientSession Session)?>(null);
        public Task<DesktopClientSession?> ResolveAsync(string token, CancellationToken cancellationToken) => Task.FromResult<DesktopClientSession?>(null);
        public Task<IReadOnlyList<DesktopClientSummary>> ListAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DesktopClientSummary>>([]);
        public Task<bool> RevokeAsync(Guid accountId, Guid clientId, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class SyntheticIdentityStore : IAccountIdentityStore
    {
        public Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized, string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
        public Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
        public Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep, Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken) => Task.FromResult<AccountIdentity?>(null);
        public Task<AccountIdentity?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<AccountIdentity?>(null);
        public Task<bool> HasCurrentEmailProofAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(accountId == AccountA || accountId == AccountB);
        public Task<bool> UpgradeLegacyAccountAsync(Guid accountId, Guid initialVaultId, string emailNormalized, string passwordHash, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<Guid?> CreateLoginChallengeAsync(Guid accountId, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<Guid?> CreatePasswordLoginChallengeAsync(Guid accountId, string expectedPasswordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    }

    private sealed class SyntheticOriginSnapshotReader : IEncryptedVaultSnapshotReader
    {
        public int ReadCount { get; private set; }
        public Guid? LastVaultId { get; private set; }

        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            LastVaultId = vaultId;
            var header = new EncryptedVaultHeader(2, 1, vaultId, 1, 8192, 1, 1,
                new byte[16], Guid.Parse("35000000-0000-0000-0000-000000000001"), new byte[126]);
            return Task.FromResult(new EncryptedVaultReplicaSnapshot(2, header,
                [new EncryptedVaultEntry(Guid.Parse("45000000-0000-0000-0000-000000000001"), [1, 2, 3])], []));
        }
    }
}
