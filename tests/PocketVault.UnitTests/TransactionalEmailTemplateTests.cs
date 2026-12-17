// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Email;

namespace PocketVault.UnitTests;

public sealed class TransactionalEmailTemplateTests
{
    [Fact]
    public void Portuguese_account_action_uses_official_tokens_logo_and_equivalent_text_version()
    {
        var template = EmailTemplates.AccountAction("Confirmar conta", "Olá, Ana", "Confirma o endereço.",
            "https://pocketvault.pt/account?token=a&b=<unsafe>", "Confirmar endereço", TimeSpan.FromMinutes(30), "Pede outra ligação se esta expirar.");

        Assert.Contains("lang=\"pt-PT\"", template.HtmlBody);
        Assert.Contains("#222428", template.HtmlBody);
        Assert.Contains("#1768c9", template.HtmlBody);
        Assert.Contains("cid:pocketvault-logo@pocketvault.pt", template.HtmlBody);
        Assert.Contains("alt=\"PocketVault\"", template.HtmlBody);
        Assert.Contains("bgcolor=", template.HtmlBody);
        Assert.True(template.IncludeBrandLogo);
        Assert.Contains("&amp;", template.HtmlBody);
        Assert.DoesNotContain("<unsafe>", template.HtmlBody);
        Assert.Contains("https://pocketvault.pt/account?token=a&b=<unsafe>", template.TextBody);
        Assert.Contains("Equipa PocketVault", template.HtmlBody);
        Assert.Contains("Equipa PocketVault", template.TextBody);
        Assert.DoesNotContain("<script", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("src=\"https://", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("válida durante 30 minutos", template.TextBody);
        Assert.Contains("Pede outra ligação", template.TextBody);
        Assert.Contains("válida durante 30 minutos", System.Net.WebUtility.HtmlDecode(template.HtmlBody));
        Assert.Contains("Pede outra ligação", System.Net.WebUtility.HtmlDecode(template.HtmlBody));
        Assert.DoesNotContain("http://", template.HtmlBody);
    }

    [Fact]
    public void English_account_action_localizes_system_copy_and_security_notice()
    {
        var template = EmailTemplates.AccountAction("Confirm account", "Hello, Ana", "Confirm this address.",
            "https://pocketvault.pt/account/recovery#verify=synthetic", "Confirm email", TimeSpan.FromMinutes(30),
            "Request another link if this one expires.", EmailLanguage.English);

        Assert.Contains("lang=\"en-GB\"", template.HtmlBody);
        Assert.Contains("This link is valid for 30 minutes.", template.TextBody);
        Assert.Contains("If you did not expect this message", template.TextBody);
        Assert.Contains("The PocketVault team", template.TextBody);
        Assert.Contains("Request another link", template.TextBody);
        Assert.True(template.IncludeBrandLogo);

        var notice = EmailTemplates.SecurityNotice("Password changed", "Your account password was changed.", EmailLanguage.English);
        Assert.Contains("lang=\"en-GB\"", notice.HtmlBody);
        Assert.Contains("Protect my account", notice.HtmlBody);
        Assert.DoesNotContain("ignore", notice.TextBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Account_action_button_meets_normal_text_contrast()
    {
        var template = EmailTemplates.AccountAction("Confirmar conta", "Olá", "Confirma o endereço.",
            "https://pocketvault.pt/account/recovery#verify=synthetic", "Confirmar email", TimeSpan.FromMinutes(30), "Pede outra ligação.");
        var match = System.Text.RegularExpressions.Regex.Match(template.HtmlBody,
            "background-color:(#[0-9a-f]{6});color:(#[0-9a-f]{6});.*?text-decoration:none", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.True(match.Success);
        Assert.True(Contrast(match.Groups[1].Value, match.Groups[2].Value) >= 4.5);
    }

    private static double Contrast(string first, string second)
    {
        static double Luminance(string color)
        {
            var channels = Enumerable.Range(0, 3).Select(index => Convert.ToInt32(color.Substring(1 + index * 2, 2), 16) / 255d)
                .Select(value => value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4)).ToArray();
            return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
        }

        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }
}
