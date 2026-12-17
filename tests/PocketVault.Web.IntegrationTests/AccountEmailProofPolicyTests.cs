// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Identity;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountEmailProofPolicyTests
{
    internal static readonly Guid AccountId = Guid.Parse("ec078ed6-62c3-4de1-8ff4-26ce2fd25ea2");
    internal const string Session = "synthetic-account-session";

    [Fact]
    public async Task Historical_verified_flag_without_proof_allows_reverification_but_restricts_sensitive_endpoints()
    {
        var identities = new SyntheticIdentityStore();
        var emailStore = new SyntheticEmailStore();
        await using var factory = CreateFactory(identities, emailStore);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var stateRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/session");
        stateRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}");
        using var state = await client.SendAsync(stateRequest);
        Assert.Equal(HttpStatusCode.OK, state.StatusCode);
        using var body = JsonDocument.Parse(await state.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("emailVerified").GetBoolean());
        Assert.True(body.RootElement.GetProperty("emailProofRequired").GetBoolean());

        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);
        using var resend = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/verification/resend")
        {
            Content = JsonContent.Create(new { email = "legacy@example.test" })
        };
        resend.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}; {antiforgeryCookie}");
        resend.Headers.Add("RequestVerificationToken", requestToken);
        using var resendResponse = await client.SendAsync(resend);
        Assert.Equal(HttpStatusCode.Accepted, resendResponse.StatusCode);
        Assert.Single(emailStore.Messages);

        using var sensitive = new HttpRequestMessage(HttpMethod.Post, "/api/auth/passkey/register/begin");
        sensitive.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}");
        using var sensitiveResponse = await client.SendAsync(sensitive);
        Assert.Equal(HttpStatusCode.Forbidden, sensitiveResponse.StatusCode);
        Assert.Equal("no-store", Assert.Single(sensitiveResponse.Headers.GetValues("Cache-Control")));
    }

    [Fact]
    public async Task Historical_session_without_proof_can_open_the_email_confirmation_page()
    {
        var identities = new SyntheticIdentityStore();
        var emailStore = new SyntheticEmailStore();
        await using var factory = CreateFactory(identities, emailStore);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/account/recovery");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync();
        Assert.Contains("data-account-email-confirmation", page);
        var assets = Regex.Matches(page, "(?:href|src)=\"(?<path>/[^\"?#]+\\.(?:css|js))\"", RegexOptions.IgnoreCase)
            .Select(match => match.Groups["path"].Value).Append("/sw.js").Distinct(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(assets);
        foreach (var path in assets)
        {
            using var assetRequest = new HttpRequestMessage(HttpMethod.Get, path);
            assetRequest.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}");
            using var assetResponse = await client.SendAsync(assetRequest);
            Assert.True(assetResponse.IsSuccessStatusCode, $"Historical session blocked public asset {path}: {(int)assetResponse.StatusCode}.");
        }

        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);
        using var resend = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/verification/resend")
        {
            Content = JsonContent.Create(new { })
        };
        resend.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}; {antiforgeryCookie}");
        resend.Headers.Add("RequestVerificationToken", requestToken);
        using var resendResponse = await client.SendAsync(resend);
        Assert.Equal(HttpStatusCode.Accepted, resendResponse.StatusCode);
        Assert.Single(emailStore.Messages);
    }

    [Fact]
    public async Task Anonymous_verification_resend_is_neutral_and_does_no_account_work()
    {
        var identities = new SyntheticIdentityStore();
        var emailStore = new SyntheticEmailStore();
        await using var factory = CreateFactory(identities, emailStore);
        using var client = factory.CreateClient();
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);

        async Task<HttpStatusCode> RequestAsync(string email)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/verification/resend")
            {
                Content = JsonContent.Create(new { email })
            };
            request.Headers.Add("Cookie", antiforgeryCookie);
            request.Headers.Add("RequestVerificationToken", requestToken);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        // Sem sessão, o email do corpo é ignorado: o mesmo trabalho (nenhum) para uma conta que existe e para uma que não existe,
        // logo não há oráculo de existência nem temporal. Nada é consultado nem enfileirado.
        var proofChecksBefore = identities.ProofCheckCalls;
        Assert.Equal(HttpStatusCode.Accepted, await RequestAsync("legacy@example.test"));
        identities.Exists = false;
        Assert.Equal(HttpStatusCode.Accepted, await RequestAsync("missing@example.test"));
        Assert.Empty(emailStore.Messages);
        Assert.Equal(0, identities.FindByEmailCalls);
        Assert.Equal(proofChecksBefore, identities.ProofCheckCalls);
    }

    [Fact]
    public async Task Password_reset_request_is_neutral_for_existing_unproven_and_missing_addresses()
    {
        var hasher = new PasswordHasher<AccountIdentity>();
        var identity = new AccountIdentity(AccountId, AccountEmail.Normalize("legacy@example.test"), null, true, true);
        identity = identity with { PasswordHash = hasher.HashPassword(identity, "Synthetic account password 123!") };
        var identities = new SyntheticIdentityStore(identity) { CurrentEmailProof = true };
        var emailStore = new SyntheticEmailStore();
        var resetQueue = new SyntheticPasswordResetRequestQueue();
        await using var factory = CreateFactory(identities, emailStore, resetQueue: resetQueue);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);

        async Task<(HttpStatusCode Status, string Body)> RequestAsync(string email, string? host = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/request")
            {
                Content = JsonContent.Create(new { email, language = "pt-PT" })
            };
            if (host is not null) request.Headers.Host = host;
            request.Headers.Add("Cookie", antiforgeryCookie);
            request.Headers.Add("RequestVerificationToken", requestToken);
            using var response = await client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        var eligible = await RequestAsync("legacy@example.test", "attacker.invalid");
        identities.CurrentEmailProof = false;
        var noCurrentProof = await RequestAsync("legacy@example.test");
        identities.Exists = false;
        var missing = await RequestAsync("missing@example.test");

        Assert.Equal((HttpStatusCode.Accepted, string.Empty), eligible);
        Assert.Equal(eligible, noCurrentProof);
        Assert.Equal(eligible, missing);
        Assert.Equal(3, resetQueue.Requests.Count);
        Assert.Equal(0, identities.FindByEmailCalls);
        Assert.Equal(1, identities.ProofCheckCalls);
        Assert.Empty(emailStore.Messages);
    }

    [Fact]
    public async Task Password_reset_request_requires_antiforgery_and_does_not_create_a_session()
    {
        var identities = new SyntheticIdentityStore();
        var emailStore = new SyntheticEmailStore();
        await using var factory = CreateFactory(identities, emailStore);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/request")
        {
            Content = JsonContent.Create(new { email = "missing@example.test", language = "en" })
        };
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(emailStore.Messages);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(cookie => cookie.Contains("__Host-PocketVault-Session", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Password_reset_completion_rejects_a_missing_token_without_creating_a_session()
    {
        var identities = new SyntheticIdentityStore();
        var emailStore = new SyntheticEmailStore();
        await using var factory = CreateFactory(identities, emailStore);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/complete")
        {
            Content = JsonContent.Create(new { token = new string('A', 43), newPassword = "Synthetic new account password 456!" })
        };
        request.Headers.Add("Cookie", antiforgeryCookie);
        request.Headers.Add("RequestVerificationToken", requestToken);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(cookie => cookie.Contains("__Host-PocketVault-Session", StringComparison.Ordinal)));
        Assert.Empty(emailStore.Messages);
    }

    [Fact]
    public async Task Password_reset_request_is_rate_limited_by_source_without_address_specific_responses()
    {
        var identities = new SyntheticIdentityStore();
        var emailStore = new SyntheticEmailStore();
        await using var factory = CreateFactory(identities, emailStore);
        using var client = factory.CreateClient();
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);

        var statuses = new List<HttpStatusCode>();
        for (var index = 0; index < 6; index++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/request")
            {
                Content = JsonContent.Create(new { email = $"missing-{index}@example.test", language = "en" })
            };
            request.Headers.Add("Cookie", antiforgeryCookie);
            request.Headers.Add("RequestVerificationToken", requestToken);
            using var response = await client.SendAsync(request);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal(5, statuses.Count(status => status == HttpStatusCode.Accepted));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
        Assert.Empty(emailStore.Messages);
    }

    [Fact]
    public async Task Recovery_code_is_not_consumed_when_email_change_request_is_rejected()
    {
        var hasher = new PasswordHasher<AccountIdentity>();
        const string password = "Synthetic account password 123!";
        var identity = new AccountIdentity(AccountId, AccountEmail.Normalize("legacy@example.test"), null, true, true);
        identity = identity with { PasswordHash = hasher.HashPassword(identity, password) };
        var identities = new SyntheticIdentityStore(identity);
        var emailStore = new SyntheticEmailStore { AllowTokenCreation = false };
        var recoveryCodes = new SyntheticRecoveryCodeStore();
        await using var factory = CreateFactory(identities, emailStore, recoveryCodes);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/change/request")
        {
            Content = JsonContent.Create(new
            {
                currentPassword = password,
                newEmail = "new@example.test",
                recoveryCode = new string('R', 43),
                totpCode = (string?)null
            })
        };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", requestToken);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, recoveryCodes.ConsumeAttempts);
        Assert.Equal(1, emailStore.AtomicRecoveryCodeCalls);
        Assert.Empty(emailStore.Messages);
    }

    [Fact]
    public async Task Email_change_request_does_not_disclose_whether_target_email_is_registered()
    {
        var hasher = new PasswordHasher<AccountIdentity>();
        const string password = "Synthetic account password 123!";
        var identity = new AccountIdentity(AccountId, AccountEmail.Normalize("legacy@example.test"), null, true, true);
        identity = identity with { PasswordHash = hasher.HashPassword(identity, password) };
        var identities = new SyntheticIdentityStore(identity);
        var emailStore = new SyntheticEmailStore();
        emailStore.RegisteredEmails.Add(AccountEmail.Normalize("registered@example.test")!);
        var recoveryCodes = new SyntheticRecoveryCodeStore();
        await using var factory = CreateFactory(identities, emailStore, recoveryCodes);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);

        async Task<HttpStatusCode> RequestAsync(string email)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/change/request")
            {
                Content = JsonContent.Create(new
                {
                    currentPassword = password,
                    newEmail = email,
                    recoveryCode = new string('R', 43),
                    totpCode = (string?)null
                })
            };
            request.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}; {antiforgeryCookie}");
            request.Headers.Add("RequestVerificationToken", requestToken);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Accepted, await RequestAsync("registered@example.test"));
        Assert.Equal(HttpStatusCode.Accepted, await RequestAsync("available@example.test"));
        Assert.Single(emailStore.Messages);
    }

    [Fact]
    public async Task Registered_target_email_does_not_bypass_recovery_code_validation()
    {
        var hasher = new PasswordHasher<AccountIdentity>();
        const string password = "Synthetic account password 123!";
        var identity = new AccountIdentity(AccountId, AccountEmail.Normalize("legacy@example.test"), null, true, true);
        identity = identity with { PasswordHash = hasher.HashPassword(identity, password) };
        var identities = new SyntheticIdentityStore(identity);
        var emailStore = new SyntheticEmailStore();
        emailStore.RegisteredEmails.Add(AccountEmail.Normalize("registered@example.test")!);
        await using var factory = CreateFactory(identities, emailStore, new SyntheticRecoveryCodeStore());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (requestToken, antiforgeryCookie) = await GetAntiforgeryAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email/change/request")
        {
            Content = JsonContent.Create(new
            {
                currentPassword = password,
                newEmail = "registered@example.test",
                recoveryCode = new string('I', 43),
                totpCode = (string?)null
            })
        };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", requestToken);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(emailStore.Messages);
        Assert.Equal(1, emailStore.AtomicRecoveryCodeCalls);
    }

    internal static WebApplicationFactory<Program> CreateFactory(SyntheticIdentityStore identities, SyntheticEmailStore emailStore,
        IAccountRecoveryCodeStore? recoveryCodes = null, SyntheticPasswordResetRequestQueue? resetQueue = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(new SyntheticAuthStore());
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(identities);
                services.RemoveAll<IAccountEmailStore>();
                services.AddSingleton<IAccountEmailStore>(emailStore);
                services.RemoveAll<IAccountPasswordResetRequestQueue>();
                services.AddSingleton<IAccountPasswordResetRequestQueue>(resetQueue ?? new SyntheticPasswordResetRequestQueue());
                if (recoveryCodes is not null)
                {
                    services.RemoveAll<IAccountRecoveryCodeStore>();
                    services.AddSingleton<IAccountRecoveryCodeStore>(recoveryCodes);
                }
            });
        });

    internal static async Task<(string RequestToken, string Cookie)> GetAntiforgeryAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={Session}");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];
        return (json.GetProperty("requestToken").GetString()!, cookie);
    }

    internal sealed class SyntheticAuthStore : IAuthStore
    {
        public Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(accountId == AccountId);
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<(string, AuthSession)?>(null);
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult<AuthSession?>(token == Session ? new AuthSession(AccountId, DateTimeOffset.UtcNow.AddHours(1)) : null);
        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    internal sealed class SyntheticIdentityStore : IAccountIdentityStore
    {
        public int FindByEmailCalls { get; private set; }
        public int ProofCheckCalls { get; private set; }
        public bool Exists { get; set; } = true;
        public bool CurrentEmailProof { get; set; }
        public AccountIdentity Identity { get; set; }
        public SyntheticIdentityStore(AccountIdentity? identity = null) =>
            Identity = identity ?? new AccountIdentity(AccountId, AccountEmail.Normalize("legacy@example.test"), null, true, true);
        public Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized, string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
        public Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
        public Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep, Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken)
        { FindByEmailCalls++; return Task.FromResult<AccountIdentity?>(Exists && Identity.EmailNormalized == emailNormalized ? Identity : null); }
        public Task<AccountIdentity?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<AccountIdentity?>(accountId == AccountId ? Identity : null);
        public Task<bool> HasCurrentEmailProofAsync(Guid accountId, CancellationToken cancellationToken)
        { ProofCheckCalls++; return Task.FromResult(accountId == AccountId && CurrentEmailProof); }
        public Task<bool> UpgradeLegacyAccountAsync(Guid accountId, Guid initialVaultId, string emailNormalized, string passwordHash, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<Guid?> CreateLoginChallengeAsync(Guid accountId, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<Guid?> CreatePasswordLoginChallengeAsync(Guid accountId, string expectedPasswordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<(string, AuthSession)?>(null);
        public Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
        public Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    }

    internal sealed class SyntheticPasswordResetRequestQueue : IAccountPasswordResetRequestQueue
    {
        public List<AccountPasswordResetWorkItem> Requests { get; } = [];
        public Task EnqueueAsync(AccountPasswordResetWorkItem request, DateTimeOffset now, CancellationToken cancellationToken)
        { Requests.Add(request); return Task.CompletedTask; }
    }

    internal sealed class SyntheticEmailStore : IAccountEmailStore
    {
        public List<TransactionalEmail> Messages { get; } = [];
        public HashSet<string> RegisteredEmails { get; } = new(StringComparer.Ordinal);
        public bool AllowTokenCreation { get; set; } = true;
        public byte[] ValidRecoveryCodeHash { get; set; } = HashRecoveryCode(new string('R', 43));
        public int AtomicRecoveryCodeCalls { get; private set; }
        public Task<bool> CreateTokenAsync(Guid accountId, string purpose, string? targetEmail, byte[] tokenHash, DateTimeOffset now,
            DateTimeOffset expiresUtc, CancellationToken cancellationToken, TransactionalEmail message,
            TransactionalEmail? notice = null, string? expectedEmail = null, string? expectedPasswordHash = null,
            byte[]? recoveryCodeHash = null)
        {
            if (recoveryCodeHash is not null)
            {
                AtomicRecoveryCodeCalls++;
                Assert.Equal(32, recoveryCodeHash.Length);
                if (!CryptographicOperations.FixedTimeEquals(recoveryCodeHash, ValidRecoveryCodeHash)) return Task.FromResult(false);
            }
            if (targetEmail is not null && RegisteredEmails.Contains(targetEmail)) return Task.FromResult(true);
            if (AllowTokenCreation) Messages.Add(message);
            return Task.FromResult(AllowTokenCreation);
        }
        public Task<AccountEmailToken?> FindEmailTokenAsync(byte[] tokenHash, string purpose, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<AccountEmailToken?>(null);
        public Task<bool> ApplyEmailTokenAsync(byte[] tokenHash, string purpose, string? expectedHash, string? newHash, DateTimeOffset now,
            CancellationToken cancellationToken, TransactionalEmail? notice = null) => Task.FromResult(false);
        public Task<bool> ChangePasswordAsync(Guid accountId, string? expectedHash, string newHash, DateTimeOffset now,
            CancellationToken cancellationToken, TransactionalEmail? notice = null) => Task.FromResult(false);
    }

    private static byte[] HashRecoveryCode(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));

    private sealed class SyntheticRecoveryCodeStore : IAccountRecoveryCodeStore
    {
        public int ConsumeAttempts { get; private set; }
        public Task ReplaceRecoveryCodeHashesAsync(Guid accountId, IReadOnlyList<byte[]> hashes, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> ConsumeRecoveryCodeAsync(Guid accountId, string code, CancellationToken cancellationToken)
        { ConsumeAttempts++; return Task.FromResult(true); }
    }
}
