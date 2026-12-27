// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Core.Accounts;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Sharing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Rotas Desktop da partilha (ADR-0100): bearer da conta com o âmbito de partilha, sem cookies nem antiforgery, e sem mistura de esquemas.</summary>
public sealed class AccountSharingDesktopHttpTests
{
    private const string SharingToken = "SSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSS";
    private const string BaseToken = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
    private static readonly Guid Account = Guid.Parse("0f3c8a52-6d19-4b7e-9a40-2c5e1b7d8f31");

    private static readonly Guid Vault = Guid.Parse("7d1c2b3a-4f5e-4d6c-8b9a-0a1b2c3d4e5f");

    private static WebApplicationFactory<Program> CreateFactory(AccountSharingHttpTests.MemoryStore store, bool enabled = true, bool desktop = true) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.UseSetting("PocketVault:Sharing:Enabled", enabled ? "true" : "false");
            builder.UseSetting("PocketVault:Sharing:DesktopEnabled", desktop ? "true" : "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDesktopAccountAuthStore>();
                services.AddSingleton<IDesktopAccountAuthStore>(_ => new Devices(new()
                {
                    [SharingToken] = Session(DesktopAccountProtocol.SharingScope),
                    [BaseToken] = Session(DesktopAccountProtocol.Scope)
                }));
                // Só o serviço de autorização de cofres usa o duplo; a autenticação dos pedidos fica como estava.
                services.RemoveAll<VaultAuthorizationService>();
                services.AddSingleton(new VaultAuthorizationService(OwnedVaultStore.Create(Account, Vault)));
                services.RemoveAll<ISharingStore>();
                services.AddSingleton<ISharingStore>(store);
                services.RemoveAll<SharingService>();
                services.AddSingleton<SharingService>();
            });
        });

    /// <summary>Só responde à pergunta «qual é o cofre da conta»; qualquer outra leitura falha o teste.</summary>
    public class OwnedVaultStore : DispatchProxy
    {
        private Guid _account, _vault;

        public static IAuthStore Create(Guid account, Guid vault)
        {
            var proxy = DispatchProxy.Create<IAuthStore, OwnedVaultStore>();
            var store = (OwnedVaultStore)proxy;
            store._account = account; store._vault = vault;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IAuthStore.FindOwnedVaultIdAsync)
                ? Task.FromResult((Guid)args![0]! == _account ? _vault : (Guid?)null)
                : throw new NotSupportedException(targetMethod?.Name);
    }

    private static DesktopAccountDeviceSession Session(string scope) =>
        new(Account, Guid.NewGuid(), "Synthetic device", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1), scope);

    private static HttpRequestMessage Bearer(HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-PocketVault-Sharing-Client", "2");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    [Fact]
    public async Task The_desktop_routes_need_the_sharing_scope_and_never_accept_cookies_or_web_routes_a_bearer()
    {
        var store = new AccountSharingHttpTests.MemoryStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using (var me = await client.SendAsync(Bearer(HttpMethod.Get, "/api/account/desktop/sharing/me", SharingToken)))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            Assert.True(me.Headers.CacheControl is { NoStore: true, Private: true });
            Assert.Contains(Account.ToString(), await me.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }
        foreach (var path in new[] { "/api/account/desktop/sharing/me", "/api/account/desktop/sharing/shares/received", "/api/account/desktop/sharing/blocks" })
        {
            using var noScope = await client.SendAsync(Bearer(HttpMethod.Get, path, BaseToken));
            Assert.Equal(HttpStatusCode.Unauthorized, noScope.StatusCode);
            using var unauthenticated = new HttpRequestMessage(HttpMethod.Get, path);
            unauthenticated.Headers.Add("X-PocketVault-Sharing-Client", "2");
            using var anonymous = await client.SendAsync(unauthenticated);
            Assert.True(anonymous.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, path);
        }
        // O bearer da conta não é aceite pelas rotas Web (só cookie), nem o cookie pelas Desktop.
        using var onWeb = await client.SendAsync(Bearer(HttpMethod.Get, "/api/account/sharing/me", SharingToken));
        Assert.True(onWeb.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
        using var cookieOnDesktop = new HttpRequestMessage(HttpMethod.Get, "/api/account/desktop/sharing/me");
        cookieOnDesktop.Headers.Add("Cookie", "__Host-PocketVault-Session=synthetic-session");
        cookieOnDesktop.Headers.Add("X-PocketVault-Sharing-Client", "2");
        using var cookieResponse = await client.SendAsync(cookieOnDesktop);
        Assert.True(cookieResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Desktop_writes_reach_the_service_without_antiforgery_but_only_with_the_scope()
    {
        var store = new AccountSharingHttpTests.MemoryStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var denied = await client.SendAsync(Bearer(HttpMethod.Put, "/api/account/desktop/sharing/identity", BaseToken, new { }));
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(0, store.Calls);
        using var malformed = await client.SendAsync(Bearer(HttpMethod.Put, "/api/account/desktop/sharing/identity", SharingToken, new { }));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var block = await client.SendAsync(Bearer(HttpMethod.Put, $"/api/account/desktop/sharing/blocks/{Guid.NewGuid()}", SharingToken));
        Assert.Equal(HttpStatusCode.NotFound, block.StatusCode);
    }

    // Com a partilha desligada, a aplicação tem de receber «não existe» e não «ligação expirada»: um 401 mandava religar a conta sem fim.
    [Fact]
    public async Task With_sharing_off_a_linked_desktop_gets_not_found_instead_of_a_rejected_credential()
    {
        await using var factory = CreateFactory(new AccountSharingHttpTests.MemoryStore(), enabled: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var (method, path) in new[] { (HttpMethod.Get, "/api/account/desktop/sharing/me"), (HttpMethod.Get, "/api/account/desktop/sharing/shares/received"), (HttpMethod.Put, "/api/account/desktop/sharing/identity") })
        {
            using var linked = await client.SendAsync(Bearer(method, path, SharingToken));
            Assert.Equal(HttpStatusCode.NotFound, linked.StatusCode);
            using var unknown = await client.SendAsync(Bearer(method, path, new string('Z', 43)));
            Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        }
    }

    // A aplicação só cria a identidade de partilha com o cofre da conta aberto: o servidor diz-lhe qual é.
    [Fact]
    public async Task The_desktop_learns_the_vault_of_its_own_account()
    {
        await using var factory = CreateFactory(new AccountSharingHttpTests.MemoryStore());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var vault = await client.SendAsync(Bearer(HttpMethod.Get, "/api/account/desktop/sharing/vault", SharingToken));
        Assert.Equal(HttpStatusCode.OK, vault.StatusCode);
        Assert.Contains(Vault.ToString(), await vault.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        using var noScope = await client.SendAsync(Bearer(HttpMethod.Get, "/api/account/desktop/sharing/vault", BaseToken));
        Assert.Equal(HttpStatusCode.Unauthorized, noScope.StatusCode);
    }

    // As versões que não confirmam o cofre nem deixam as notas de fora não se identificam e continuam sem partilha.
    [Fact]
    public async Task A_desktop_build_without_the_vault_check_gets_not_found()
    {
        var store = new AccountSharingHttpTests.MemoryStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var old = new HttpRequestMessage(HttpMethod.Get, "/api/account/desktop/sharing/me");
        old.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SharingToken);
        using var response = await client.SendAsync(old);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, store.Calls);
    }

    // A partilha na Web pode estar ligada com a do Desktop desligada: versões antigas enviavam as notas sem avisar.
    [Fact]
    public async Task The_desktop_routes_need_their_own_switch()
    {
        await using var factory = CreateFactory(new AccountSharingHttpTests.MemoryStore(), enabled: true, desktop: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.SendAsync(Bearer(HttpMethod.Get, "/api/account/desktop/sharing/me", SharingToken));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed class Devices(Dictionary<string, DesktopAccountDeviceSession> sessions) : IDesktopAccountAuthStore
    {
        public Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request, byte[] codeHash, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId, string redirectUri, string state, string challenge, Guid deviceId, byte[] tokenHash, TimeSpan lifetime, CancellationToken cancellationToken, string scope) => Task.FromResult<DesktopAccountDeviceSession?>(null);
        public Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken) => Task.FromResult(sessions.GetValueOrDefault(token));
        public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
