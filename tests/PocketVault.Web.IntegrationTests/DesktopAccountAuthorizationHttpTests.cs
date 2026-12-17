// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class DesktopAccountAuthorizationHttpTests
{
    [Fact]
    public async Task Authorize_rejects_a_request_without_a_valid_native_redirect()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/connect/desktop/authorize");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Valid_authorize_request_redirects_to_login_with_same_origin_return_path()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var query = new Dictionary<string, string>
        {
            ["client_id"] = PocketVault.Core.Accounts.DesktopAccountProtocol.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = "http://127.0.0.1:49152/oauth/callback",
            ["state"] = new string('s', 43),
            ["code_challenge"] = PocketVault.Core.Accounts.DesktopAccountProtocol.CreateChallenge(new string('v', 43)),
            ["code_challenge_method"] = "S256",
            ["scope"] = PocketVault.Core.Accounts.DesktopAccountProtocol.Scope,
            ["device_id"] = Guid.NewGuid().ToString("D"),
            ["device_name"] = "Synthetic test device"
        };

        using var response = await client.GetAsync("/connect/desktop/authorize?" + await new FormUrlEncodedContent(query).ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        var absoluteLocation = new Uri(new Uri("https://pocketvault.invalid"), location);
        Assert.Equal("/login", absoluteLocation.AbsolutePath);
        var returnUrl = System.Web.HttpUtility.ParseQueryString(absoluteLocation.Query)["returnUrl"];
        Assert.NotNull(returnUrl);
        Assert.StartsWith("/connect/desktop/authorize?", returnUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", returnUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Photo_write_scope_is_explained_and_can_be_declined_without_issuing_a_code()
    {
        var accountId = Guid.NewGuid();
        var deviceId = Guid.NewGuid();
        var store = new SyntheticDesktopAccountAuthStore("unused-token",
            new DesktopAccountDeviceSession(accountId, deviceId, "Synthetic device", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1)));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(store);
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(_ => new SyntheticIdentityStore(accountId));
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(_ => new SyntheticWebSessionStore(accountId));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var scope = PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope;
        var redirectUri = "http://127.0.0.1:49152/oauth/callback";
        var state = new string('s', 43);
        var challenge = PocketVault.Core.Accounts.DesktopAccountProtocol.CreateChallenge(new string('v', 43));
        var query = new Dictionary<string, string>
        {
            ["client_id"] = PocketVault.Core.Accounts.DesktopAccountProtocol.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["scope"] = scope,
            ["device_id"] = deviceId.ToString("D"),
            ["device_name"] = "Synthetic device"
        };
        using var authorize = new HttpRequestMessage(HttpMethod.Get,
            "/connect/desktop/authorize?" + await new FormUrlEncodedContent(query).ReadAsStringAsync());
        authorize.Headers.TryAddWithoutValidation("Cookie", "__Host-PocketVault-Session=synthetic-session");
        using var consentPage = await client.SendAsync(authorize);
        Assert.Equal(HttpStatusCode.OK, consentPage.StatusCode);
        var html = await consentPage.Content.ReadAsStringAsync();
        Assert.Contains("Também poderá consultar, substituir ou remover a fotografia de perfil", html, StringComparison.Ordinal);
        Assert.Contains("pode ser recusado sem bloquear as restantes funções", html, StringComparison.Ordinal);
        var requestToken = System.Text.RegularExpressions.Regex.Match(html,
            "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrWhiteSpace(requestToken));
        var csrfCookies = consentPage.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]);
        var cookies = string.Join("; ", new[] { "__Host-PocketVault-Session=synthetic-session" }.Concat(csrfCookies));

        using var consent = new HttpRequestMessage(HttpMethod.Post, "/connect/desktop/authorize/consent")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = requestToken,
                ["clientId"] = PocketVault.Core.Accounts.DesktopAccountProtocol.ClientId,
                ["redirectUri"] = redirectUri,
                ["responseType"] = "code",
                ["state"] = state,
                ["challenge"] = challenge,
                ["challengeMethod"] = "S256",
                ["scope"] = scope,
                ["deviceId"] = deviceId.ToString("D"),
                ["deviceName"] = "Synthetic device",
                ["decision"] = "deny"
            })
        };
        consent.Headers.TryAddWithoutValidation("Cookie", cookies);
        using var denied = await client.SendAsync(consent);

        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("error=access_denied", denied.Headers.Location?.Query, StringComparison.Ordinal);
        Assert.Equal(0, store.IssueCalls);
        using var session = new HttpRequestMessage(HttpMethod.Get, "/api/auth/session");
        session.Headers.TryAddWithoutValidation("Cookie", "__Host-PocketVault-Session=synthetic-session");
        using var sessionResponse = await client.SendAsync(session);
        Assert.Contains("\"authenticated\":true", await sessionResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Account_device_token_is_profile_only_and_sync_token_cannot_read_profile()
    {
        const string accountToken = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        const string syncToken = "SSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSS";
        var accountId = Guid.NewGuid();
        var deviceId = Guid.NewGuid();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopAccountAuthStore(accountToken,
                    new DesktopAccountDeviceSession(accountId, deviceId, "Synthetic device", DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow.AddDays(30))));
                services.RemoveAll<IDesktopClientStore>();
                services.AddSingleton<IDesktopClientStore, RejectAllDesktopClients>();
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(_ => new SyntheticIdentityStore(accountId));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var profile = new HttpRequestMessage(HttpMethod.Get, "/api/account/desktop/profile");
        profile.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accountToken);
        using var profileResponse = await client.SendAsync(profile);
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
        var profileBody = await profileResponse.Content.ReadAsStringAsync();
        Assert.Contains("SYNTHETIC@EXAMPLE.INVALID", profileBody, StringComparison.Ordinal);
        Assert.DoesNotContain("vaultId", profileBody, StringComparison.OrdinalIgnoreCase);

        using var cloud = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{Guid.NewGuid():D}/records/entries");
        cloud.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accountToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(cloud)).StatusCode);

        using var syncProfile = new HttpRequestMessage(HttpMethod.Get, "/api/account/desktop/profile");
        syncProfile.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", syncToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(syncProfile)).StatusCode);
    }

    [Fact]
    public async Task Activation_revalidation_profile_reads_are_rate_limited_per_account_and_origin()
    {
        const string accountToken = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        var accountId = Guid.NewGuid();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopAccountAuthStore(accountToken,
                    new DesktopAccountDeviceSession(accountId, Guid.NewGuid(), "Synthetic device", DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow.AddDays(30))));
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(_ => new SyntheticIdentityStore(accountId));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 40; attempt++)
        {
            using var profile = new HttpRequestMessage(HttpMethod.Get, "/api/account/desktop/profile");
            profile.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accountToken);
            using var response = await client.SendAsync(profile);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, statuses[0]);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
        Assert.Equal(30, statuses.Count(status => status == HttpStatusCode.OK));
    }

    [Fact]
    public async Task Profile_without_any_bearer_credential_is_unauthorized_and_exposes_no_account_data()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/api/account/desktop/profile");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("@", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Account_device_token_without_current_email_proof_is_denied()
    {
        const string accountToken = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        var accountId = Guid.NewGuid();
        var deviceId = Guid.NewGuid();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(_ => new SyntheticDesktopAccountAuthStore(accountToken,
                    new DesktopAccountDeviceSession(accountId, deviceId, "Synthetic device", DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow.AddDays(30))));
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(_ => new SyntheticIdentityStore(accountId, hasProof: false));
            });
        });
        using var client = factory.CreateClient();
        using var profile = new HttpRequestMessage(HttpMethod.Get, "/api/account/desktop/profile");
        profile.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accountToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(profile)).StatusCode);
    }

    private sealed class SyntheticDesktopAccountAuthStore(string token, DesktopAccountDeviceSession session) : IDesktopAccountAuthStore
    {
        public int IssueCalls { get; private set; }
        public Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request, byte[] codeHash, TimeSpan lifetime, CancellationToken cancellationToken)
        {
            IssueCalls++;
            return Task.FromResult(false);
        }
        public Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId, string redirectUri, string state, string challenge, Guid deviceId, byte[] tokenHash, TimeSpan lifetime, CancellationToken cancellationToken, string scope) => Task.FromResult<DesktopAccountDeviceSession?>(null);
        public Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string value, CancellationToken cancellationToken) => Task.FromResult(value == token ? session : null);
        public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken) => Task.FromResult(accountId == session.AccountId && deviceId == session.DeviceId);
    }

    private sealed class SyntheticWebSessionStore(Guid accountId) : IAuthStore
    {
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult<AuthSession?>(token == "synthetic-session" ? new AuthSession(accountId, DateTimeOffset.UtcNow.AddHours(1)) : null);
        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid id, string token, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<bool> HasOwnerAccessAsync(Guid id, Guid vaultId, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<bool> HasAnyOwnerAccessAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<Guid?> FindOwnedVaultIdAsync(Guid id, Guid preferred, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    }

    private sealed class SyntheticIdentityStore(Guid accountId, bool hasProof = true) : IAccountIdentityStore
    {
        private AccountIdentity? Identity(Guid id) => id == accountId ? new AccountIdentity(accountId, "SYNTHETIC@EXAMPLE.INVALID", null, true, false) : null;
        public Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized, string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
        public Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
        public Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep, Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken) => Task.FromResult<AccountIdentity?>(null);
        public Task<AccountIdentity?> FindByAccountIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Identity(id));
        public Task<bool> HasCurrentEmailProofAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(id == accountId && hasProof);
        public Task<bool> UpgradeLegacyAccountAsync(Guid id, Guid initialVaultId, string emailNormalized, string passwordHash, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<Guid?> CreateLoginChallengeAsync(Guid id, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<Guid?> CreatePasswordLoginChallengeAsync(Guid id, string expectedPasswordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    }

    private sealed class RejectAllDesktopClients : IDesktopClientStore
    {
        public Task<(string Token, DesktopClientSession Session)?> CreateAsync(Guid accountId, Guid vaultId, Guid clientId, string displayName, CancellationToken cancellationToken, Guid? accountDeviceId = null) => Task.FromResult<(string Token, DesktopClientSession)?>(null);
        public Task<DesktopClientSession?> ResolveAsync(string token, CancellationToken cancellationToken) => Task.FromResult<DesktopClientSession?>(null);
        public Task<IReadOnlyList<DesktopClientSummary>> ListAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DesktopClientSummary>>([]);
        public Task<bool> RevokeAsync(Guid accountId, Guid clientId, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
