// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Feedback;

namespace PocketVault.UnitTests;

public sealed class LocalizedEmailCatalogTests
{
    [Theory]
    [InlineData(EmailLanguage.PortuguesePortugal, "pt-PT", "Equipa PocketVault")]
    [InlineData(EmailLanguage.English, "en-GB", "The PocketVault team")]
    public void Every_existing_message_has_a_localized_branded_multipart_body(EmailLanguage language, string tag, string signature)
    {
        const string origin = "https://pocketvault.pt";
        const string comment = "Inês & <script>ação, coração, avô, órgão, útil.</script>";
        var reference = Guid.Parse("da496faa-f2ee-4554-8a35-fb6bd3bc27dc");
        var entry = new FeedbackEntry(reference, "feedback", "experience", "new", DateTimeOffset.UnixEpoch,
            comment, 4, "Inês", "ines@example.invalid", null, false, false, false,
            new ExperienceRatings(), null, false, "", null, null, null);
        var templates = Enum.GetValues<AccountEmailKind>()
            .Select(kind => PocketVaultEmailCopy.Render(kind, language, origin + "/account/recovery#verify=synthetic",
                TimeSpan.FromMinutes(45), reference))
            .Concat(new[]
            {
                ToTemplate(FeedbackEmailTemplates.Invitation("ines@example.invalid", origin, new string('a', 64), language)),
                ToTemplate(FeedbackEmailTemplates.Forward("support@example.invalid", entry, language))
            })
            .ToArray();

        Assert.Equal(13, templates.Length);
        Assert.Equal(13, templates.Select(template => template.Subject).Distinct().Count());
        foreach (var template in templates)
        {
            Assert.True(template.IncludeBrandLogo);
            Assert.Contains($"lang=\"{tag}\"", template.HtmlBody);
            Assert.Contains($"cid:{EmailTemplates.LogoContentId}", template.HtmlBody);
            Assert.Contains(signature, template.HtmlBody);
            Assert.EndsWith(signature, template.TextBody);
            Assert.DoesNotContain("�", template.Subject + template.TextBody + template.HtmlBody);
            Assert.DoesNotContain("<script", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("src=\"https://", template.HtmlBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"\{(?:InviterName|FamilyName|PlanName)\}", template.TextBody);
        }

        Assert.Contains("45", templates[(int)AccountEmailKind.Reset].TextBody);
        Assert.Contains(reference.ToString("D"), templates[(int)AccountEmailKind.SupportReceipt].TextBody);
        Assert.DoesNotContain(language == EmailLanguage.English ? "ignore" : "ignor", templates[(int)AccountEmailKind.PasswordChanged].TextBody);
        Assert.Contains("https://pocketvault.pt/support", templates[(int)AccountEmailKind.AddressChanged].TextBody);
        Assert.Contains(comment, templates[^1].TextBody);
        Assert.Contains("&lt;script&gt;", templates[^1].HtmlBody);
        Assert.Equal("ines@example.invalid", FeedbackEmailTemplates.Forward("support@example.invalid", entry, language).ReplyTo);
        Assert.Null(FeedbackEmailTemplates.Forward("support@example.invalid", entry with { Email = "x@example.invalid\r\nBcc: other@example.invalid" }, language).ReplyTo);
    }

    [Theory]
    [InlineData(null, EmailLanguage.PortuguesePortugal)]
    [InlineData("fr-FR", EmailLanguage.PortuguesePortugal)]
    [InlineData("pt-PT", EmailLanguage.PortuguesePortugal)]
    [InlineData("en-GB", EmailLanguage.English)]
    [InlineData("en-US", EmailLanguage.English)]
    public void Locale_selection_has_an_explicit_fallback(string? locale, EmailLanguage expected) =>
        Assert.Equal(expected, EmailLanguages.FromLocale(locale));

    [Fact]
    public void Subject_rejects_header_injection() =>
        Assert.Throws<ArgumentException>(() =>
            EmailTemplates.Compose("Subject\r\nBcc: other@example.invalid", "Heading", EmailLanguage.English, ["Body"]));

    private static EmailTemplate ToTemplate(TransactionalEmail message) =>
        new(message.Subject, message.TextBody, message.HtmlBody, message.IncludeBrandLogo);
}
