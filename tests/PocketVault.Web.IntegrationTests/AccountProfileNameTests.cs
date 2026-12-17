// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Nome da conta no perfil (ADR-0086 §11, R-17): contas anteriores ao nome obrigatório (nome vazio ou igual ao email) aparecem como
/// «sem nome» na leitura, sem migração de dados, e o nome completa-se depois pelo perfil.
/// </summary>
public sealed class AccountProfileNameTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private CustomerAccountPair _accounts = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private sealed class MemoryNames : IAccountProfileNameStore
    {
        internal string? Stored;
        internal int Updates;
        public Task<string?> ReadAsync(Guid accountId, CancellationToken ct) => Task.FromResult(Stored);
        public Task<bool> UpdateAsync(Guid accountId, string displayName, CancellationToken ct) { Updates++; Stored = displayName; return Task.FromResult(true); }
    }

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Factory(MemoryNames store) =>
        AccountEmailProofPolicyTests.CreateFactory(new() { CurrentEmailProof = true }, new()).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IAccountProfileNameStore>(); s.AddSingleton<IAccountProfileNameStore>(store);
            s.RemoveAll<AccountProfileNameService>(); s.AddSingleton<AccountProfileNameService>();
        }));

    [Fact]
    public async Task A_legacy_account_whose_name_is_its_email_is_read_as_having_no_name_and_the_profile_completes_it()
    {
        var store = new MemoryNames { Stored = "legacy@exemplo.invalid" };
        await using var factory = Factory(store);
        using var client = factory.CreateClient(new() { HandleCookies = false, BaseAddress = new("https://localhost") });
        using var read = new HttpRequestMessage(HttpMethod.Get, "/api/account/profile");
        read.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}");

        using var before = await client.SendAsync(read);
        var json = await before.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Contains("no-store", before.Headers.CacheControl!.ToString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("displayName").ValueKind);
        Assert.True(json.GetProperty("nameRequired").GetBoolean());
        Assert.Equal("legacy@exemplo.invalid", store.Stored);      // leitura não altera dados

        var (token, cookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);
        using var put = new HttpRequestMessage(HttpMethod.Put, "/api/account/profile") { Content = JsonContent.Create(new { firstName = "Rita", lastName = "Sintética" }) };
        put.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}; {cookie}");
        put.Headers.Add("RequestVerificationToken", token);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(put)).StatusCode);
        Assert.Equal("Rita Sintética", store.Stored);

        using var after = new HttpRequestMessage(HttpMethod.Get, "/api/account/profile");
        after.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}");
        var done = await (await client.SendAsync(after)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Rita Sintética", done.GetProperty("displayName").GetString());
        Assert.False(done.GetProperty("nameRequired").GetBoolean());
    }

    [Fact]
    public async Task Writing_the_name_needs_antiforgery_and_valid_parts_and_never_stores_an_invalid_one()
    {
        var store = new MemoryNames();
        await using var factory = Factory(store);
        using var client = factory.CreateClient(new() { HandleCookies = false, BaseAddress = new("https://localhost") });

        using var noCsrf = new HttpRequestMessage(HttpMethod.Put, "/api/account/profile") { Content = JsonContent.Create(new { firstName = "Rita", lastName = "Sintética" }) };
        noCsrf.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(noCsrf)).StatusCode);

        var (token, cookie) = await AccountEmailProofPolicyTests.GetAntiforgeryAsync(client);
        foreach (var body in new object[] { new { }, new { firstName = "Rita" }, new { firstName = "Rita", lastName = "a@b" }, new { firstName = new string('R', 65), lastName = "S" } })
        {
            using var put = new HttpRequestMessage(HttpMethod.Put, "/api/account/profile") { Content = JsonContent.Create(body) };
            put.Headers.Add("Cookie", $"__Host-PocketVault-Session={AccountEmailProofPolicyTests.Session}; {cookie}");
            put.Headers.Add("RequestVerificationToken", token);
            using var response = await client.SendAsync(put);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("invalid-name", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(0, store.Updates);

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/account/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anonymous)).StatusCode);
    }

    [Fact]
    public async Task The_sql_store_updates_only_the_display_name_of_an_active_account_and_never_another_account()
    {
        var store = new SqlServerAccountProfileNameStore(_fixture.ConnectionString);
        var before = await store.ReadAsync(_accounts.AccountB, default);

        Assert.True(await store.UpdateAsync(_accounts.AccountA, "Rita Sintética", default));

        Assert.Equal("Rita Sintética", await store.ReadAsync(_accounts.AccountA, default));
        Assert.Equal(before, await store.ReadAsync(_accounts.AccountB, default));
        Assert.False(await store.UpdateAsync(Guid.NewGuid(), "Rita Sintética", default));
        Assert.False(await store.UpdateAsync(_accounts.AccountA, "sem-espaco", default));
        Assert.Null(await store.ReadAsync(Guid.NewGuid(), default));
    }
}
