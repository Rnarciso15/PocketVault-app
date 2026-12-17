// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountSessionStateHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture = new();
    private readonly Guid account = Guid.NewGuid();
    private readonly Guid vault = Guid.NewGuid();
    private WebApplicationFactory<Program> factory = null!;
    private AuthDbContext Context() => new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(fixture.ConnectionString).Options);
    public async Task InitializeAsync()
    {
        await fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(fixture.ConnectionString)).MigrateAsync();
        await using var db = Context();
        db.Accounts.Add(new AccountRow { AccountId = account, DisplayName = "Synthetic account", Status = AccountStatus.Active,
            EmailNormalized = "SESSION-STATE@EXAMPLE.INVALID", PasswordHash = "synthetic-hash", EmailVerified = true });
        db.Vaults.Add(new VaultRootRow { VaultId = vault });
        db.Memberships.Add(new VaultMembershipRow { AccountId = account, VaultId = vault, Role = VaultRole.Owner });
        await db.SaveChangesAsync();
        db.EmailProofs.Add(new AccountEmailProofRow { AccountId = account, EmailNormalized = "SESSION-STATE@EXAMPLE.INVALID",
            VerificationEventId = Guid.NewGuid(), Method = "verify", ConfirmedUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:PocketVaultAuth"] = fixture.ConnectionString, ["PocketVault:WebAuthn:InitialVaultId"] = vault.ToString("D") }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(fixture.ConnectionString));
                // O estado da sessão vem da identidade real: o anfitrião isolado substitui-a por uma sintética sem contas.
                services.RemoveAll<IAccountIdentityStore>();
                services.AddSingleton<IAccountIdentityStore>(new SqlServerAuthStore(fixture.ConnectionString));
            });
        });
    }
    public async Task DisposeAsync() { if (factory is not null) await factory.DisposeAsync(); await fixture.DisposeAsync(); }
    [Fact]
    public async Task Cookie_session_reports_current_Mfa_without_exposing_account_state_to_bearers_or_anonymous()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        var session = await new SqlServerAuthStore(fixture.ConnectionString).CreateSessionAsync(account, CancellationToken.None);
        Assert.NotNull(session);
        var before = await ReadAsync(client, session.Value.Token);
        Assert.True(before.GetProperty("authenticated").GetBoolean());
        Assert.False(before.GetProperty("hasTotp").GetBoolean());
        await using (var db = Context())
        {
            db.TotpCredentials.Add(new TotpCredentialRow { AccountId = account, SecretProtected = [11, 22, 33], ConfirmedUtc = DateTimeOffset.UtcNow, LastStep = 0 });
            await db.SaveChangesAsync();
        }
        var after = await ReadAsync(client, session.Value.Token);
        Assert.True(after.GetProperty("hasTotp").GetBoolean());
        var desktop = await new SqlServerDesktopClientStore(fixture.ConnectionString).CreateAsync(account, vault, Guid.NewGuid(), "Synthetic device", CancellationToken.None);
        Assert.NotNull(desktop);
        foreach (var state in new[] { await ReadAsync(client), await ReadAsync(client, bearer: desktop.Value.Token) })
        {
            Assert.False(state.GetProperty("authenticated").GetBoolean());
            Assert.False(state.GetProperty("hasTotp").GetBoolean());
        }
        await using (var db = Context()) await db.Accounts.Where(x => x.AccountId == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Disabled));
        Assert.False((await ReadAsync(client, session.Value.Token)).GetProperty("hasTotp").GetBoolean());
    }
    private static async Task<JsonElement> ReadAsync(HttpClient client, string? cookie = null, string? bearer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/session");
        if (cookie is not null) request.Headers.Add("Cookie", $"__Host-PocketVault-Session={cookie}");
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        // Estado só booleano: MFA (master) e estado do email/prova (email); nenhum identificador ou valor da conta.
        Assert.Equal(new[] { "authenticated", "emailProofRequired", "emailVerified", "hasTotp", "requiresUpgrade" }, data.RootElement.EnumerateObject().Select(x => x.Name).Order().ToArray());
        Assert.All(data.RootElement.EnumerateObject(), property => Assert.Contains(property.Value.ValueKind, new[] { JsonValueKind.True, JsonValueKind.False }));
        return data.RootElement.Clone();
    }
}
