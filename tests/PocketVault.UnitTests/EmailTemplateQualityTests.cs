// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using PocketVault.Web.Application.Email;

namespace PocketVault.UnitTests;

/// <summary>Propriedades comuns a todos os modelos de email: HTML + texto simples, HTTPS oficial, sem scripts, conteúdo escapado.</summary>
public sealed partial class EmailTemplateQualityTests
{
    private const string Hostile = "<img src=x onerror=alert(1)> \"quoted\" & <script>alert(2)</script>";

    [GeneratedRegex("href=\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Href();

    public static IEnumerable<object[]> Templates()
    {
        foreach (var language in new[] { EmailLanguage.PortuguesePortugal, EmailLanguage.English })
        {
            yield return [EmailTemplates.AccountAction(Hostile, Hostile, Hostile, "https://pocketvault.pt/account/recovery#verify=synthetic",
                Hostile, TimeSpan.FromMinutes(30), Hostile, language), language];
            yield return [EmailTemplates.SecurityNotice(Hostile, Hostile, language), language];
            yield return [EmailTemplates.SecurityNotice(Hostile, Hostile, language, SecurityNoticeAdvice.ReplyToThisMessage), language];
        }
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void Every_template_has_html_and_plain_text_and_escapes_untrusted_content(EmailTemplate template, EmailLanguage language)
    {
        Assert.False(string.IsNullOrWhiteSpace(template.TextBody));
        Assert.StartsWith("<!doctype html>", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(language == EmailLanguage.English ? "lang=\"en-GB\"" : "lang=\"pt-PT\"", template.HtmlBody);
        // Nada do conteúdo hostil chega ao HTML como marcação; o texto simples fica literal (sem HTML interpretado).
        Assert.DoesNotContain("<img src=x", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror=alert(1)>", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", template.HtmlBody);
        Assert.DoesNotContain("javascript:", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<html", template.TextBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<table", template.TextBody, StringComparison.OrdinalIgnoreCase);
        // Só o logótipo embebido (cid:); nenhum recurso remoto, folha de estilos ou script.
        Assert.DoesNotContain("src=\"https://", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<link", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@import", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.True(template.IncludeBrandLogo);
        Assert.Contains(language == EmailLanguage.English ? "The PocketVault team" : "Equipa PocketVault", template.TextBody);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void Every_link_uses_the_official_https_origin(EmailTemplate template, EmailLanguage language)
    {
        _ = language;
        foreach (Match match in Href().Matches(template.HtmlBody))
        {
            var uri = new Uri(System.Net.WebUtility.HtmlDecode(match.Groups[1].Value), UriKind.Absolute);
            Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
            Assert.Equal("pocketvault.pt", uri.Host);
            Assert.True(string.IsNullOrEmpty(uri.UserInfo));
        }
    }

    [Fact]
    public void Portuguese_copy_is_informal_pt_pt_without_formal_or_brazilian_forms()
    {
        var action = EmailTemplates.AccountAction("Confirma o teu email", "Olá,", "Confirma o endereço da tua conta.",
            "https://pocketvault.pt/account/recovery#verify=synthetic", "Confirmar email", TimeSpan.FromMinutes(30), "Pede outra ligação.");
        var notice = EmailTemplates.SecurityNotice("Aviso", "Algo mudou na tua conta.");
        var reply = EmailTemplates.SecurityNotice("Aviso", "Conta eliminada.", advice: SecurityNoticeAdvice.ReplyToThisMessage);
        foreach (var text in new[] { action.TextBody, notice.TextBody, reply.TextBody })
        {
            Assert.DoesNotMatch(@"\b(você|seu|sua|seus|suas|clique|acesse|senha|usuário)\b", text.ToLowerInvariant());
        }
        Assert.Contains("tua", notice.TextBody);
    }

    [Fact]
    public void A_notice_about_a_deleted_account_does_not_send_the_reader_to_account_settings()
    {
        var reply = EmailTemplates.SecurityNotice("A tua conta PocketVault foi eliminada", "A conta foi eliminada.",
            advice: SecurityNoticeAdvice.ReplyToThisMessage);
        Assert.DoesNotContain("/account", reply.TextBody);
        Assert.DoesNotContain("/account", reply.HtmlBody);
        Assert.Contains("https://pocketvault.pt/support", reply.HtmlBody);
        Assert.Contains("equipa de suporte", reply.TextBody);
        var protect = EmailTemplates.SecurityNotice("Aviso", "Alterámos algo.");
        Assert.Contains("https://pocketvault.pt/support", protect.TextBody);
    }

    [Theory]
    [InlineData("http://pocketvault.pt/account")]
    [InlineData("https://example.test/account")]
    [InlineData("https://pocketvault.pt.example.test/account")]
    [InlineData("https://user:pass@pocketvault.pt/account")]
    [InlineData("javascript:alert(1)")]
    public void Links_outside_the_official_https_origin_are_refused(string link)
    {
        Assert.Throws<ArgumentException>(() => EmailTemplates.AccountAction("T", "Olá,", "D", link, "Abrir",
            TimeSpan.FromMinutes(30), "Renova."));
    }

    [Fact]
    public void The_validity_shown_is_the_configured_one()
    {
        var template = EmailTemplates.AccountAction("T", "Olá,", "D", "https://pocketvault.pt/account/recovery#verify=synthetic",
            "Abrir", TimeSpan.FromMinutes(45), "Renova.");
        Assert.Contains("45 minutos", template.TextBody);
        Assert.Throws<ArgumentOutOfRangeException>(() => EmailTemplates.AccountAction("T", "Olá,", "D",
            "https://pocketvault.pt/account", "Abrir", TimeSpan.Zero, "Renova."));
    }
}
