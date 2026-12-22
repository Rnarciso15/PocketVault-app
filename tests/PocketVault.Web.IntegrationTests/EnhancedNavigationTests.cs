// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// <c>ClientScripts.razor</c> injeta os pontos de entrada de <b>todas</b> as páginas em <b>qualquer</b> página (o mesmo
/// <c>&lt;script type="module"&gt;</c> de <c>/vault</c> e de <c>/account</c> aparece nas duas). Por isso a navegação
/// melhorada do Blazor nunca vê esses scripts como alterados entre uma página e outra e nunca os reexecuta: quem
/// navegasse de <c>/vault</c> para <c>/account</c> sem recarregar ficava preso em «A verificar a sessão…» para sempre,
/// porque o código que pede <c>/api/auth/session</c> nunca corria. Os dois links entre as páginas têm de forçar um
/// recarregamento completo.
/// </summary>
public sealed class EnhancedNavigationTests
{
    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));

    [Fact]
    public async Task Both_Entry_Points_Are_Present_On_Both_Pages()
    {
        // O que torna o problema real: se só um estivesse nas duas páginas, a navegação melhorada reexecutá-lo-ia.
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var vault = await client.GetStringAsync("/vault");
        var account = await client.GetStringAsync("/account");

        Assert.Contains("/dist/assets/vault-", vault);
        Assert.Contains("/dist/assets/account-", vault);
        Assert.Contains("/dist/assets/vault-", account);
        Assert.Contains("/dist/assets/account-", account);
    }

    [Fact]
    public async Task The_Vault_Opens_Settings_In_Place_And_Does_Not_Load_Blazor()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var page = await client.GetStringAsync("/vault");

        Assert.Contains("data-vault-panel-open=\"settings\"", page);
        Assert.Contains("data-vault-panel-open=\"profile\"", page);
        // Sem o Blazor não há navegação melhorada a repor o HTML do servidor por cima do cofre aberto.
        Assert.DoesNotContain("_framework/blazor", page);
    }

    [Fact]
    public async Task The_Link_From_Account_To_Vault_Forces_A_Full_Reload()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var page = await client.GetStringAsync("/account");

        Assert.Matches("""<a class="account-signin" href="/vault"[^>]*data-enhance-nav="false"[^>]*>""", page);
    }
}
