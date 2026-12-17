// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Authentication;
using MimeKit;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.IntegrationTests;

public sealed class MailKitEmailSenderTests
{
    private static MonsterAspSmtpOptions ValidOptions() => new()
    {
        Host = MonsterAspSmtpOptions.RequiredHost,
        Port = 587,
        Username = "notifications@pocketvault.pt",
        Password = "synthetic-only-password",
        From = "notifications@pocketvault.pt",
        ReplyTo = "support@pocketvault.pt"
    };

    [Fact]
    public void Smtp_configuration_accepts_only_the_canonical_starttls_endpoint_and_mailboxes()
    {
        Assert.True(ValidOptions().IsValid());

        var options = ValidOptions();
        options.Port = 25;
        Assert.False(options.IsValid());

        options = ValidOptions();
        options.Host = "smtp.example.test";
        Assert.False(options.IsValid());

        options = ValidOptions();
        options.Username = "other@example.test";
        Assert.False(options.IsValid());

        options = ValidOptions();
        options.ReplyTo = "not an address";
        Assert.False(options.IsValid());
    }

    [Fact]
    public void A_tls_certificate_validation_failure_is_not_retryable_or_sent_as_plaintext()
    {
        var outcome = MailKitEmailSender.ClassifyFailure(new AuthenticationException("synthetic TLS validation failure"), sendStarted: false);

        Assert.Equal(EmailDeliveryOutcome.Permanent, outcome);
    }

    [Fact]
    public void Smtp_connection_loss_after_send_started_is_ambiguous()
    {
        Assert.Equal(EmailDeliveryOutcome.Ambiguous,
            MailKitEmailSender.ClassifyFailure(new IOException("synthetic connection loss"), sendStarted: true));
    }

    [Fact]
    public void Builds_the_brand_logo_as_a_compact_inline_png_without_network_resources()
    {
        var settings = ValidOptions();
        var email = MailKitEmailSender.BuildMessage(new TransactionalEmail("synthetic@example.invalid", "Synthetic",
            "Synthetic text", $"<p>Synthetic</p><img src=\"cid:{EmailTemplates.LogoContentId}\">", IncludeBrandLogo: true), settings);

        Assert.Equal("support@pocketvault.pt", email.ReplyTo.Mailboxes.Single().Address);
        Assert.Equal("notifications@pocketvault.pt", email.From.Mailboxes.Single().Address);
        var logo = Assert.Single(email.BodyParts.OfType<MimePart>(), part => part.ContentType.MimeType == "image/png");
        Assert.Equal(EmailTemplates.LogoContentId, logo.ContentId);
        using var content = new MemoryStream();
        Assert.IsType<MimeContent>(logo.Content).DecodeTo(content);
        var bytes = content.ToArray();
        Assert.InRange(bytes.Length, 1, 100_000);
        Assert.Equal(132, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
        Assert.Equal(132, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
        Assert.Equal(6, bytes[25]);
        var html = Assert.Single(email.BodyParts.OfType<TextPart>(), part => part.IsHtml).Text;
        Assert.Contains($"cid:{EmailTemplates.LogoContentId}", html);
        Assert.DoesNotContain("src=\"https://", html, StringComparison.OrdinalIgnoreCase);
    }
}
