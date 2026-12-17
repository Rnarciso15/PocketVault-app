// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PocketVault.Web.IntegrationTests;

/// <summary>O aviso de instalações Desktop mostra o limite configurado, não um número fixo no markup.</summary>
public sealed class AccountPageDeviceLimitTests
{
    [Theory]
    [InlineData(null, "máximo 5 instalações Desktop")]
    [InlineData("8", "máximo 8 instalações Desktop")]
    public async Task The_account_page_states_the_configured_installation_limit(string? configured, string expected)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            // UseSetting (e não ConfigureAppConfiguration): o Program lê esta secção durante o arranque.
            if (configured is not null) builder.UseSetting("PocketVault:Beta:MaxDesktopClientsPerAccount", configured);
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/account");
        var body = System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Contains(expected, body, StringComparison.Ordinal);
    }
}
