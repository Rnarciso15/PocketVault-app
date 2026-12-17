// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Uma sessão com o email por confirmar abre as páginas de confirmação/recuperação, por isso tem de receber os estáticos
/// com impressão digital (<c>/css/auth.i3i4zo448w.css</c>) e os .wasm do Argon2id; tudo o resto continua recusado.
/// </summary>
public sealed partial class PublicStaticAssetAccessTests
{
    [GeneratedRegex(@"\.[a-z0-9]{10}\.(css|js|wasm|png|svg)$")]
    private static partial Regex FingerprintedName();

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, bool withSession = true, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        if (withSession) request.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}");
        return await client.SendAsync(request);
    }

    private static WebApplicationFactory<Program> Factory() =>
        AccountEmailProofPolicyTests.CreateFactory(new AccountEmailProofPolicyTests.SyntheticIdentityStore(), new());

    private static string[] FingerprintedAssets(WebApplicationFactory<Program> factory) =>
        factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Where(path => FingerprintedName().IsMatch(path)).Distinct(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Unverified_email_session_receives_every_fingerprinted_static_asset()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var assets = FingerprintedAssets(factory);
        // Cobre CSS (as folhas das páginas Razor), JS e os módulos wasm do cliente.
        Assert.Contains(assets, path => path.StartsWith("/css/auth.", StringComparison.Ordinal) && path.EndsWith(".css", StringComparison.Ordinal));
        Assert.Contains(assets, path => path.StartsWith("/app.", StringComparison.Ordinal) && path.EndsWith(".css", StringComparison.Ordinal));
        Assert.Contains(assets, path => path.StartsWith("/security/argon2id/dist/simd.", StringComparison.Ordinal) && path.EndsWith(".wasm", StringComparison.Ordinal));
        var refused = new List<string>();
        foreach (var path in assets)
        {
            // Referência: o que um visitante anónimo recebe. A sessão por confirmar não pode receber menos
            // (alguns ficheiros do framework não existem no anfitrião de teste: dão 404 ao anónimo e só interessa o que o anónimo recebe com 200).
            using var anonymous = await GetAsync(client, path, withSession: false);
            using var response = await GetAsync(client, path);
            if (anonymous.StatusCode == HttpStatusCode.OK && response.StatusCode != HttpStatusCode.OK) refused.Add($"{(int)response.StatusCode} (anónimo {(int)anonymous.StatusCode}) {path}");
        }
        Assert.True(refused.Count == 0, "Estáticos recusados: " + string.Join(", ", refused));
    }

    [Fact]
    public async Task Head_requests_for_fingerprinted_assets_follow_the_same_rule()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var css = FingerprintedAssets(factory).First(path => path.StartsWith("/css/auth.", StringComparison.Ordinal));
        using var head = await GetAsync(client, css, method: HttpMethod.Head);
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        using var post = await GetAsync(client, css, method: HttpMethod.Post);
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
    }

    [Theory]
    [InlineData("/dist/.vite/manifest.json", false)]
    [InlineData("/dist/.vite/manifest.json", true)]
    [InlineData("/DIST/.VITE/manifest.json", false)]
    [InlineData("/dist/.vite/", false)]
    [InlineData("/dist/assets/.hidden.js", false)]
    public async Task The_vite_build_manifest_and_dot_folders_under_dist_are_never_served(string path, bool withSession)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await GetAsync(client, path, withSession);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("\"file\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_host_still_reads_the_manifest_from_disk_and_serves_the_hashed_entry_scripts()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var manifest = factory.Services.GetRequiredService<PocketVault.Web.Components.ClientAssetManifest>();
        var script = Assert.Single(manifest.EntryScripts.Take(1));
        using var response = await GetAsync(client, script, withSession: false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/account/vaults")]
    [InlineData("/api/vault/records/entries")]
    [InlineData("/api/auth/passkey/register/begin")]
    [InlineData("/vault")]
    [InlineData("/api/account/vaults.css")]
    [InlineData("/api/account/vaults.abcdefghij.css")]
    [InlineData("/security/argon2id/LICENSE")]
    public async Task Unverified_email_session_still_cannot_reach_protected_routes_or_look_alike_names(string path)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await GetAsync(client, path);
        // O LICENSE existe como estático mas não é apresentação: fica fora da lista fechada de extensões.
        Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound
            || (path.StartsWith("/api/auth/passkey", StringComparison.Ordinal) && response.StatusCode == HttpStatusCode.Forbidden),
            $"{path} devolveu {(int)response.StatusCode}.");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/account/setup.css")]
    [InlineData("/vault/estilos.abcdefghij.js")]
    [InlineData("/definicoes.wasm")]
    public async Task An_allowed_extension_alone_never_makes_a_path_public(string path)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        // Só o descritor do endpoint estático conta: um nome com ar de ficheiro, sem ficheiro, continua a ser recusado.
        using var response = await GetAsync(client, path);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/css/auth.i3i4zo448w.css", true, true)]
    [InlineData("/security/argon2id/dist/simd.wsuf6vfr4v.wasm", true, true)]
    [InlineData("/images/logo.abcdefghij.SVG", true, true)]
    [InlineData("/account/setup.css", false, false)]
    [InlineData("/definicoes.wasm", false, false)]
    [InlineData("/security/argon2id/LICENSE", true, false)]
    [InlineData("/dist/.vite/manifest.8xu6ozkjev.json", true, false)]
    [InlineData("/dist/assets/x.js.map", true, false)]
    [InlineData("/api/vault/x.css", true, false)]
    [InlineData("/admin/x.js", true, false)]
    public void Only_a_static_endpoint_with_a_presentation_extension_is_public_without_email_proof(string path, bool staticEndpoint, bool expected)
    {
        Assert.Equal(expected, PocketVault.Web.Auth.AccountAuthenticationMiddleware.IsStaticAssetAllowedWithoutProof(path, staticEndpoint));
    }

    [Fact]
    public async Task Protected_routes_still_require_a_session_when_anonymous()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var css = FingerprintedAssets(factory).First(path => path.StartsWith("/css/auth.", StringComparison.Ordinal));
        using var asset = await GetAsync(client, css, withSession: false);
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        using var vault = await GetAsync(client, "/api/account/vaults", withSession: false);
        Assert.NotEqual(HttpStatusCode.OK, vault.StatusCode);
    }
}
