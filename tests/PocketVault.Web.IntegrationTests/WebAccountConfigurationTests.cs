// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class WebAccountConfigurationTests
{
    private static string NewVault() => Guid.NewGuid().ToString();

    [Fact]
    public void Production_Rejects_A_Missing_Vault_A_Wildcard_Host_And_An_Empty_Host_List()
    {
        Assert.Throws<InvalidOperationException>(() => new WebAccountConfiguration().Validate(true, "vault.example"));
        Assert.Throws<InvalidOperationException>(() => new WebAccountConfiguration { InitialVaultId = NewVault() }.Validate(true, "*"));
        Assert.Throws<InvalidOperationException>(() => new WebAccountConfiguration { InitialVaultId = NewVault() }.Validate(true, "vault.example;*"));
        Assert.Throws<InvalidOperationException>(() => new WebAccountConfiguration { InitialVaultId = NewVault() }.Validate(true, ""));
    }

    [Fact]
    public void Production_Accepts_An_Explicit_Vault_And_Host_And_Needs_No_Relying_Party()
    {
        new WebAccountConfiguration { InitialVaultId = NewVault() }.Validate(true, "vault.example");
        new WebAccountConfiguration { InitialVaultId = NewVault() }.Validate(true, "vault.example;other.example");
    }

    [Fact]
    public void Development_Needs_Nothing()
    {
        new WebAccountConfiguration().Validate(false, "*");
        Assert.Equal(WebAccountConfiguration.DevelopmentInitialVaultId,
            new WebAccountConfiguration().ResolveInitialVaultId(isDevelopment: true));
    }

    [Fact]
    public void Development_Uses_An_Explicit_Initial_Vault_Id_When_Configured()
    {
        var vaultId = Guid.NewGuid();
        Assert.Equal(vaultId, new WebAccountConfiguration { InitialVaultId = vaultId.ToString("D") }
            .ResolveInitialVaultId(isDevelopment: true));
        Assert.Equal(Guid.Empty, new WebAccountConfiguration().ResolveInitialVaultId(isDevelopment: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Production_InitialVaultId_Is_Required_And_Never_Empty(string value) =>
        Assert.Throws<InvalidOperationException>(() => new WebAccountConfiguration { InitialVaultId = value }.Validate(true, "vault.example"));

    [Fact]
    public void A_Deployment_File_That_Still_Has_The_Old_Passkey_Keys_Binds_Without_Error()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PocketVault:WebAuthn:RpId"] = "vault.example",
                ["PocketVault:WebAuthn:Origins:0"] = "https://vault.example",
                ["PocketVault:WebAuthn:InitialVaultId"] = "11111111-1111-1111-1111-111111111111"
            }).Build();
        var bound = configuration.GetSection(WebAccountConfiguration.SectionName).Get<WebAccountConfiguration>();
        Assert.Equal("11111111-1111-1111-1111-111111111111", bound!.InitialVaultId);
    }
}
