// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class LoopbackPageTests
{
    [Theory]
    [InlineData("Linked", "pt-PT", "Ligação concluída", "Podes fechar esta aba")]
    [InlineData("Cancelled", "pt-PT", "Ligação cancelada", "Podes fechar esta aba")]
    [InlineData("Failed", "pt-PT", "Não foi possível ligar", "tenta novamente")]
    [InlineData("Linked", "en-GB", "Connection complete", "You can close this tab")]
    public void The_page_says_what_happened_and_what_to_do(string outcome, string culture, string title, string action)
    {
        var html = System.Net.WebUtility.HtmlDecode(LoopbackPage.Html(Enum.Parse<LoopbackOutcome>(outcome), CultureInfo.GetCultureInfo(culture)));

        Assert.Contains("<h1>" + title + "</h1>", html);
        Assert.Contains(action, html);
    }

    // A página é servida pela própria aplicação: nada vem de fora e o único estilo é o autorizado pelo hash.
    [Fact]
    public void The_page_has_no_scripts_or_external_resources_and_its_policy_allows_only_its_own_style()
    {
        var html = LoopbackPage.Html(LoopbackOutcome.Linked, CultureInfo.GetCultureInfo("pt-PT"));
        var style = Regex.Match(html, "<style>(.*?)</style>", RegexOptions.Singleline).Groups[1].Value;
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(style)));

        Assert.NotEmpty(style);
        Assert.Contains($"style-src 'sha256-{hash}'", LoopbackPage.ContentSecurityPolicy);
        Assert.StartsWith("default-src 'none'", LoopbackPage.ContentSecurityPolicy);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
        Assert.DoesNotContain("style=", html);
    }
}
