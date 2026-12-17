// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth.Onboarding;

namespace PocketVault.Web.IntegrationTests;

public sealed class AcademicOnboardingHttpTests
{
    [Fact]
    public async Task PendingAccountCannotAccessVaultButCanReadSetupProgress()
    {
        var identities = new AccountEmailProofPolicyTests.SyntheticIdentityStore { CurrentEmailProof = true };
        var ledger = new Ledger(AcademicOnboarding.Start(AccountEmailProofPolicyTests.AccountId));
        await using var factory = AccountEmailProofPolicyTests.CreateFactory(identities, new())
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAcademicOnboardingStore>();
                services.AddSingleton<IAcademicOnboardingStore>(ledger);
                services.RemoveAll<AcademicOnboardingService>();
                services.AddSingleton<AcademicOnboardingService>();
            }));
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        async Task<HttpResponseMessage> Get(string path)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}");
            return await client.SendAsync(request);
        }
        using var vault = await Get("/api/account/vaults");
        Assert.Equal(HttpStatusCode.Forbidden, vault.StatusCode);
        using var shell = await Get("/vault");
        Assert.Equal(HttpStatusCode.Found, shell.StatusCode);
        Assert.Equal("/account/setup", shell.Headers.Location?.ToString());
        using var setup = await Get("/api/account/onboarding");
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var body = await setup.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.False(body.GetProperty("active").GetBoolean());
        Assert.Equal("no-store", setup.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task PendingOnboardingSessionCanFetchOnlyTheArgon2idWasmAssets()
    {
        var identities = new AccountEmailProofPolicyTests.SyntheticIdentityStore { CurrentEmailProof = true };
        var ledger = new Ledger(AcademicOnboarding.Start(AccountEmailProofPolicyTests.AccountId));
        await using var factory = AccountEmailProofPolicyTests.CreateFactory(identities, new())
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAcademicOnboardingStore>();
                services.AddSingleton<IAcademicOnboardingStore>(ledger);
                services.RemoveAll<AcademicOnboardingService>();
                services.AddSingleton<AcademicOnboardingService>();
            }));
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        async Task<HttpResponseMessage> Get(string path)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}");
            return await client.SendAsync(request);
        }
        foreach (var asset in new[] { "/security/argon2id/dist/simd.wasm", "/security/argon2id/dist/no-simd.wasm" })
        {
            using var response = await Get(asset);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        // Só os dois .wasm: o resto de /security não fica público.
        using var other = await Get("/security/argon2id/LICENSE");
        Assert.NotEqual(HttpStatusCode.OK, other.StatusCode);
    }

    private sealed class Ledger(AcademicOnboarding state) : IAcademicOnboardingStore
    {
        private long _revision;
        public Task<StoredAcademicOnboarding?> ReadAsync(Guid id, CancellationToken ct) =>
            Task.FromResult<StoredAcademicOnboarding?>(id == state.AccountId ? new(state, _revision) : null);
        public Task<bool> CreateAsync(AcademicOnboarding value, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> TryUpdateAsync(AcademicOnboarding value, long revision, CancellationToken ct)
        {
            if (revision != _revision) return Task.FromResult(false);
            state = value; _revision++; return Task.FromResult(true);
        }
    }
}
