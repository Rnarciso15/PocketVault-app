// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

public sealed class LocalVaultRouteTests
{
    [Fact]
    public async Task LocalVaultShellRendersWithoutAccountSession()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/vault-local");
        var page = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-vault-local=\"true\"", page);
        Assert.Contains("data-vault-local-banner", page);
        Assert.Contains("perfil deste browser", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("A verificar o cofre local", page);
        Assert.Contains("Criar cofre local", page);
        Assert.Contains("data-vault-local-create-confirm", page);
        Assert.Contains("pv-note-editor__header", page);
        Assert.Contains("data-vault-note-editor-back", page);
        Assert.Contains("data-vault-note-editor-lock", page);
        Assert.Contains("data-vault-note-form-save", page);
        Assert.Contains("data-vault-note-editor-content", page);
        Assert.Contains("maxlength=\"262144\"", page);
        var unlockStart = page.IndexOf("data-vault-locked", StringComparison.Ordinal);
        var unlockEnd = page.IndexOf('>', unlockStart);
        Assert.True(unlockStart >= 0 && unlockEnd > unlockStart);
        Assert.Contains("hidden", page[unlockStart..unlockEnd], StringComparison.OrdinalIgnoreCase);
    }
}
