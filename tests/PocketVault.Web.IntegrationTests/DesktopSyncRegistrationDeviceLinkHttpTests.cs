// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

internal static class DesktopRegistrationHttp
{
    internal static Task<HttpResponseMessage> PostAsync(HttpClient client, string? bearer, object body, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/desktop/register") { Content = JsonContent.Create(body) };
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (cookie is not null) request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request);
    }
}

/// <summary>
/// Registo de cliente de sincronização do Desktop autorizado pela ligação de dispositivo (ADR-0062, adenda de 2026-11-18):
/// a conta vem sempre do token no servidor, o cofre tem de lhe pertencer e o TOTP da conta é o segundo fator. Servidor
/// Kestrel real com SQL descartável; dados sintéticos.
/// </summary>
public sealed class DesktopSyncRegistrationDeviceLinkHttpTests
{
    private static object Body(Guid vault, Guid client, string code) =>
        new { vaultId = vault, clientId = client, displayName = "Synthetic Desktop", code };

    [Fact]
    public async Task A_cofre_of_another_account_is_refused_before_the_totp_is_tried()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();

        using var response = await DesktopRegistrationHttp.PostAsync(client, token,
            Body(fixture.OtherVaultId, Guid.NewGuid(), fixture.TotpCode()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal((0, 0L), await fixture.ReadTotpCounterAsync(fixture.AccountId));
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }

    [Fact]
    public async Task The_account_comes_from_the_token_never_from_the_body()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, deviceId) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();

        using var response = await DesktopRegistrationHttp.PostAsync(client, token, new
        {
            vaultId = fixture.VaultId, clientId, displayName = "Synthetic Desktop", code = fixture.TotpCode(),
            accountId = fixture.OtherAccountId, accountDeviceId = Guid.NewGuid(), deviceId = Guid.NewGuid(),
            email = "account-b@example.invalid", password = "ignored"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var row = await fixture.ReadDesktopClientAsync(clientId);
        Assert.Equal(fixture.AccountId, row!.Value.AccountId);
        Assert.Equal(deviceId, row.Value.AccountDeviceId);
    }

    [Fact]
    public async Task A_device_link_of_another_account_cannot_register_the_vault_of_the_first_account()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (tokenB, _) = await fixture.IssueDeviceTokenAsync(fixture.OtherAccountId);
        using var client = fixture.CreateHttpClient();

        using var response = await DesktopRegistrationHttp.PostAsync(client, tokenB,
            Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal((0, 0L), await fixture.ReadTotpCounterAsync(fixture.OtherAccountId));
        Assert.Equal((0, 0L), await fixture.ReadTotpCounterAsync(fixture.AccountId));
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }

    [Fact]
    public async Task A_valid_device_link_alone_does_not_register_without_the_second_factor()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();

        foreach (var code in new[] { "", "000000" })
        {
            using var response = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), code));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }

    [Fact]
    public async Task One_origin_is_stopped_before_it_locks_the_account_and_the_rejection_stays_neutral()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();

        for (var attempt = 0; attempt < TotpOriginGuard.DefaultMaximumFailures; attempt++)
        {
            using var wrong = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), "000000"));
            Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        }
        using var limited = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode()));

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var (failures, _) = await fixture.ReadTotpCounterAsync(fixture.AccountId);
        Assert.Equal(TotpOriginGuard.DefaultMaximumFailures, failures);
        Assert.True(failures < TotpPolicy.MaximumFailures);
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }

    [Fact]
    public async Task Missing_unknown_revoked_or_mixed_credentials_are_refused_with_401_and_create_nothing()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, deviceId) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var body = Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode());

        using (var anonymous = await DesktopRegistrationHttp.PostAsync(client, null, body))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var unknown = await DesktopRegistrationHttp.PostAsync(client, new string('Z', 43), body))
            Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        using (var mixed = await DesktopRegistrationHttp.PostAsync(client, token, body, cookie: "__Host-PocketVault-Session=synthetic"))
            Assert.Equal(HttpStatusCode.Unauthorized, mixed.StatusCode);

        Assert.True(await fixture.RevokeDeviceAsync(fixture.AccountId, deviceId));
        using (var revoked = await DesktopRegistrationHttp.PostAsync(client, token, body))
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
        Assert.Equal((0, 0L), await fixture.ReadTotpCounterAsync(fixture.AccountId));
    }

    [Fact]
    public async Task A_sync_client_bearer_is_not_a_device_link()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        using var first = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode()));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var syncBearer = (await first.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("token").GetString()!;

        using var second = await DesktopRegistrationHttp.PostAsync(client, syncBearer, Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode(1)));

        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
    }

    [Fact]
    public async Task Revoking_the_device_link_revokes_the_sync_clients_it_registered_and_blocks_new_ones()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, deviceId) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();
        using var created = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, clientId, fixture.TotpCode()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        Assert.True(await fixture.RevokeDeviceAsync(fixture.AccountId, deviceId));

        Assert.True((await fixture.ReadDesktopClientAsync(clientId))!.Value.Revoked);
        using var again = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode(1)));
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
    }

    [Fact]
    public async Task A_device_link_loses_the_registration_right_when_the_account_loses_its_email_proof()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync();
        await fixture.RemoveEmailProofAsync(fixture.AccountId);
        using var client = fixture.CreateHttpClient();

        using var response = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }

    [Fact]
    public async Task The_profile_photo_scope_link_also_registers_and_the_response_never_echoes_the_device_token()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync(scope: PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope);
        using var client = fixture.CreateHttpClient();

        using var response = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, Guid.NewGuid(), fixture.TotpCode()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(token, text, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> DeleteClientAsync(HttpClient client, Guid clientId, string? bearer, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "api/auth/desktop/clients/" + clientId.ToString("D"));
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (cookie is not null) request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request);
    }

    // M4 (revisão .NET de 2026-11-18): o DELETE do cliente só aceitava sessão Web, por isso a limpeza do cliente órfão do Desktop
    // (com o token de dispositivo) nunca funcionava. A conta e o dispositivo vêm do token; o cliente tem de ser desse dispositivo.
    [Fact]
    public async Task The_device_link_removes_a_sync_client_it_registered_and_a_repeat_is_a_clean_not_found()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, deviceId) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();
        using var created = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, clientId, fixture.TotpCode()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(deviceId, (await fixture.ReadDesktopClientAsync(clientId))!.Value.AccountDeviceId);

        using var removed = await DeleteClientAsync(client, clientId, token);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal("no-store", removed.Headers.CacheControl?.ToString());
        Assert.True((await fixture.ReadDesktopClientAsync(clientId))!.Value.Revoked);
        using var again = await DeleteClientAsync(client, clientId, token);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task A_device_link_cannot_remove_a_client_of_another_device_of_the_same_account_or_of_another_account()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (tokenA, _) = await fixture.IssueDeviceTokenAsync();
        var (tokenSameAccountOtherDevice, _) = await fixture.IssueDeviceTokenAsync();
        var (tokenOtherAccount, _) = await fixture.IssueDeviceTokenAsync(fixture.OtherAccountId);
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();
        using var created = await DesktopRegistrationHttp.PostAsync(client, tokenA, Body(fixture.VaultId, clientId, fixture.TotpCode()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var otherDevice = await DeleteClientAsync(client, clientId, tokenSameAccountOtherDevice);
        using var otherAccount = await DeleteClientAsync(client, clientId, tokenOtherAccount);

        Assert.Equal(HttpStatusCode.NotFound, otherDevice.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherAccount.StatusCode);
        Assert.False((await fixture.ReadDesktopClientAsync(clientId))!.Value.Revoked);
    }

    [Fact]
    public async Task Missing_unknown_mixed_or_sync_client_credentials_cannot_remove_a_client()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, _) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();
        using var created = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, clientId, fixture.TotpCode()));
        var syncBearer = (await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("token").GetString()!;

        using (var anonymous = await DeleteClientAsync(client, clientId, null))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var unknown = await DeleteClientAsync(client, clientId, new string('Z', 43)))
            Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        using (var mixed = await DeleteClientAsync(client, clientId, token, cookie: "__Host-PocketVault-Session=synthetic"))
            Assert.Equal(HttpStatusCode.Unauthorized, mixed.StatusCode);
        using (var sync = await DeleteClientAsync(client, clientId, syncBearer))
            Assert.Equal(HttpStatusCode.Unauthorized, sync.StatusCode);

        Assert.False((await fixture.ReadDesktopClientAsync(clientId))!.Value.Revoked);
    }

    [Fact]
    public async Task A_revoked_device_link_cannot_remove_clients_and_the_web_cookie_still_needs_anti_forgery()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (token, deviceId) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();
        using var created = await DesktopRegistrationHttp.PostAsync(client, token, Body(fixture.VaultId, clientId, fixture.TotpCode()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Cookie sem anti-forgery: recusado (o cliente continua ativo).
        using (var browser = fixture.CreateCookieHttpClient(out var cookies))
        {
            cookies.Add(fixture.HttpsAddress, new System.Net.Cookie("__Host-PocketVault-Session", fixture.SessionToken, "/"));
            using var refused = await browser.DeleteAsync("api/auth/desktop/clients/" + clientId.ToString("D"));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.False((await fixture.ReadDesktopClientAsync(clientId))!.Value.Revoked);

            // Com anti-forgery, a sessão Web continua a poder retirar o cliente (comportamento anterior preservado).
            using var antiforgeryResponse = await browser.GetAsync("api/auth/antiforgery");
            var antiforgery = (await antiforgeryResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
                .GetProperty("requestToken").GetString()!;
            using var request = new HttpRequestMessage(HttpMethod.Delete, "api/auth/desktop/clients/" + clientId.ToString("D"));
            request.Headers.Add("RequestVerificationToken", antiforgery);
            using var removed = await browser.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            Assert.True((await fixture.ReadDesktopClientAsync(clientId))!.Value.Revoked);
        }

        Assert.True(await fixture.RevokeDeviceAsync(fixture.AccountId, deviceId));
        using var afterRevocation = await DeleteClientAsync(client, clientId, token);
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevocation.StatusCode);
    }
}
