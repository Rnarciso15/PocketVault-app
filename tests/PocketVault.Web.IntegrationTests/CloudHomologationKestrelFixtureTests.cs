// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Net.Http.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CloudHomologationKestrelFixtureTests
{
    [Fact]
    public async Task Kestrel_fixture_exposes_loopback_https_tcp_endpoint()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        Assert.Equal(Uri.UriSchemeHttps, fixture.HttpsAddress.Scheme);
        Assert.Contains(fixture.HttpsAddress.Host, new[] { "127.0.0.1", "::1", "localhost" });
        Assert.StartsWith("PocketVaultTest_", fixture.DatabaseName, StringComparison.Ordinal);
        Assert.NotEqual(Guid.Empty, fixture.AccountId);
        Assert.NotEqual(Guid.Empty, fixture.VaultId);
    }

    [Fact]
    public async Task Kestrel_tls_uses_trusted_localhost_certificate()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(fixture.HttpsAddress.Host, fixture.HttpsAddress.Port);
        await using var tls = new SslStream(tcp.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.Online
        });

        Assert.True(tls.IsAuthenticated);
        Assert.True(tls.IsEncrypted);
    }

    [Fact]
    public void Kestrel_fixture_rejects_non_disposable_sql_target()
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerTestTarget.FromValues(
            "Server=sql.example.test;Database=PocketVault;User ID=test;Password=synthetic-only", "1433"));
    }

    [Fact]
    public async Task Kestrel_fixture_uses_synthetic_entitlement_only()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();

        Assert.IsType<SyntheticActiveCloudEntitlementSource>(fixture.EntitlementSource);
        Assert.StartsWith("PocketVaultTest_", fixture.DatabaseName, StringComparison.Ordinal);
        Assert.Matches("^[A-Z2-7]+=*$", fixture.TotpSecretForSyntheticAccount);
    }

    [Fact]
    public async Task Kestrel_registers_a_sync_client_with_the_device_link_and_the_account_totp()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        var (deviceToken, deviceId) = await fixture.IssueDeviceTokenAsync();
        using var client = fixture.CreateHttpClient();
        var clientId = Guid.NewGuid();

        using var response = await DesktopRegistrationHttp.PostAsync(client, deviceToken, new
        {
            vaultId = fixture.VaultId,
            clientId,
            displayName = "Synthetic Kestrel test",
            code = fixture.TotpCode()
        });

        Assert.True(response.StatusCode == System.Net.HttpStatusCode.Created,
            $"Registration returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var row = await fixture.ReadDesktopClientAsync(clientId);
        Assert.NotNull(row);
        Assert.Equal(fixture.AccountId, row.Value.AccountId);
        Assert.Equal(fixture.VaultId, row.Value.VaultId);
        Assert.Equal(deviceId, row.Value.AccountDeviceId);
    }

    [Fact]
    public async Task Kestrel_rejects_a_totp_alone_for_the_seeded_owner_vault()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        using var client = fixture.CreateHttpClient();

        using var response = await client.PostAsJsonAsync("api/auth/desktop/register", new
        {
            vaultId = fixture.VaultId,
            clientId = Guid.NewGuid(),
            displayName = "Synthetic Kestrel test",
            code = fixture.TotpCode()
        });

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }

    [Fact]
    public async Task Kestrel_no_longer_accepts_email_and_password_in_the_body_instead_of_a_device_link()
    {
        await using var fixture = new CloudHomologationKestrelFixture();
        await fixture.InitializeAsync();
        using var client = fixture.CreateHttpClient();

        using var response = await client.PostAsJsonAsync("api/auth/desktop/register", new
        {
            vaultId = fixture.VaultId,
            clientId = Guid.NewGuid(),
            displayName = "Synthetic Kestrel test",
            email = CloudHomologationKestrelFixture.SyntheticEmail,
            password = CloudHomologationKestrelFixture.SyntheticPassword,
            code = fixture.TotpCode()
        });

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await fixture.CountDesktopClientsAsync());
    }
}
