// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountAuthenticationEndpointTests
{
    [Fact]
    public async Task RegistrationAndLoginMutationsRequireAntiforgeryBeforeRunningAuthentication()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var requests = new (string Path, object Body)[]
        {
            ("/api/auth/register/begin", new { Email = "synthetic@example.test", Password = "synthetic-account-password", BootstrapCode = "synthetic-bootstrap-code" }),
            ("/api/auth/register/confirm", new { RegistrationId = Guid.NewGuid(), EnrollmentId = Guid.NewGuid(), Code = "123456" }),
            ("/api/auth/login/password", new { Email = "synthetic@example.test", Password = "synthetic-account-password" }),
            ("/api/auth/login/totp", new { ChallengeId = Guid.NewGuid(), Code = "123456" }),
            ("/api/auth/login/recovery", new { ChallengeId = Guid.NewGuid(), Code = "synthetic-recovery-code" }),
            ("/api/auth/sessions/revoke-others", new { }),
            ("/api/auth/recovery-codes", new { TotpCode = "123456" }),
            ("/api/auth/legacy/upgrade", new { Email = "synthetic@example.test", Password = "synthetic-account-password" }),
            ("/api/auth/passkey/register/begin", new { }),
            ("/api/auth/passkey/register/complete", new { ChallengeId = Guid.NewGuid(), CredentialJson = "{}" }),
            ("/api/auth/login/passkey/begin", new { }),
            ("/api/auth/login/passkey/complete", new { ChallengeId = Guid.NewGuid(), CredentialJson = "{}" }),
            ("/api/vault/initialize", new { FormatVersion = (byte)2, SchemaVersion = 1u, VaultId = "synthetic", KdfAlgorithm = (byte)1, KdfMemoryKiB = 262144, KdfIterations = 3, KdfParallelism = 4, Salt = "synthetic", VaultKeyId = "synthetic", WrappedVaultKey = "synthetic" })
        };

        foreach (var (path, body) in requests)
        {
            using var response = await client.PostAsJsonAsync(path, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Anonymous_initial_vault_status_does_not_disclose_vault_configuration()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/api/vault/initialize");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }
}
