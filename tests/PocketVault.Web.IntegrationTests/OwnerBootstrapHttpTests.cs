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
using Microsoft.AspNetCore.Identity;
using PocketVault.Web.Application.Auth;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class OwnerBootstrapHttpTests : IAsyncLifetime
{
    private const string OwnerCode = "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE";
    private static readonly string OwnerCodeExpiresUtc = DateTimeOffset.UtcNow.AddHours(1).ToString("O");
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _vaultId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Owner_registration_requires_code_totp_and_can_be_claimed_only_once()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["VaultReplica:Path"] = null,
                ["PocketVault:WebAuthn:InitialVaultId"] = _vaultId.ToString("D"),
                ["PocketVault:Auth:OwnerBootstrapCode"] = OwnerCode,
                ["PocketVault:Auth:OwnerBootstrapCodeExpiresUtc"] = OwnerCodeExpiresUtc
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<AccountRegistrationService>();
                services.AddSingleton(provider => new AccountRegistrationService(
                    provider.GetRequiredService<IAccountIdentityStore>(),
                    provider.GetRequiredService<IPasswordHasher<AccountIdentity>>(),
                    provider.GetRequiredService<TotpAccountService>(), _vaultId, OwnerCode,
                    provider.GetRequiredService<TimeProvider>(), OwnerCodeExpiresUtc));
            });
        });
        var effectiveConfiguration = factory.Services.GetRequiredService<IConfiguration>();
        Assert.Equal(OwnerCode, effectiveConfiguration["PocketVault:Auth:OwnerBootstrapCode"]);
        Assert.Equal(_vaultId.ToString("D"), effectiveConfiguration["PocketVault:WebAuthn:InitialVaultId"]);
        Assert.True(await new SqlServerAuthStore(_fixture.ConnectionString).CanClaimInitialOwnerAsync(
            _vaultId, DateTimeOffset.UtcNow, CancellationToken.None));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var antiforgery = await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery");
        var token = antiforgery.GetProperty("requestToken").GetString()!;

        using var denied = await PostAsync(client, "/api/auth/register/begin", new
        {
            email = "visitor@example.test", password = "Synthetic account password 2026!", bootstrapCode = "A".PadRight(43, 'A'),
            firstName = "Rita", lastName = "Sintética"
        }, token);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.DoesNotContain("invalid-name", await denied.Content.ReadAsStringAsync());

        // Nome e Apelido obrigatórios (P-12): sem eles, ou inválidos, o pedido falha com um código próprio que só depende destes campos
        // (com o código de arranque certo ou errado a resposta é a mesma, logo não revela nada sobre o estado do servidor).
        foreach (var body in new object[]
        {
            new { email = "owner@example.test", password = "Synthetic account password 2026!", bootstrapCode = OwnerCode },
            new { email = "owner@example.test", password = "Synthetic account password 2026!", bootstrapCode = OwnerCode, firstName = "Rita" },
            new { email = "owner@example.test", password = "Synthetic account password 2026!", bootstrapCode = OwnerCode, firstName = "Rita", lastName = "x@y" },
            new { email = "owner@example.test", password = "Synthetic account password 2026!", bootstrapCode = "A".PadRight(43, 'A'), firstName = " ", lastName = "Sintética" },
            new { email = "owner@example.test", password = "Synthetic account password 2026!", bootstrapCode = OwnerCode, firstName = new string('R', 65), lastName = "Sintética" }
        })
        {
            using var invalid = await PostAsync(client, "/api/auth/register/begin", body, token);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Contains("invalid-name", await invalid.Content.ReadAsStringAsync());
        }

        using var started = await PostAsync(client, "/api/auth/register/begin", new
        {
            email = "owner@example.test", password = "Synthetic account password 2026!", bootstrapCode = OwnerCode,
            firstName = "Rita", lastName = "Sintética"
        }, token);
        Assert.True(started.StatusCode == HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
        var registration = await started.Content.ReadFromJsonAsync<JsonElement>();
        var secretText = registration.GetProperty("secret").GetString()!;
        Assert.True(Base32.TryDecode(secretText, out var secret));
        try
        {
            var totpCode = Totp.Compute(secret!, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            using var confirmed = await PostAsync(client, "/api/auth/register/confirm", new
            {
                registrationId = registration.GetProperty("registrationId").GetGuid(),
                enrollmentId = registration.GetProperty("enrollmentId").GetGuid(),
                code = totpCode
            }, token);
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
            Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture,
                "SELECT COUNT(*) FROM dbo.accounts WHERE email_normalized=N'OWNER@EXAMPLE.TEST' AND display_name=N'Rita Sintética';"));

            using var secondOwner = await PostAsync(client, "/api/auth/register/begin", new
            {
                email = "second@example.test", password = "Another synthetic password 2026!", bootstrapCode = OwnerCode,
                firstName = "Rita", lastName = "Sintética"
            }, token);
            Assert.Equal(HttpStatusCode.BadRequest, secondOwner.StatusCode);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(secret!); }
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string requestToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", requestToken);
        return client.SendAsync(request);
    }
}
