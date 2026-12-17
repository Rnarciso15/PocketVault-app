// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using MailKit.Net.Smtp;
using MailKit;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Infrastructure.Email;

public sealed class MailKitEmailSender(IOptions<MonsterAspSmtpOptions> options, ILogger<MailKitEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(TransactionalEmail message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        // Só os nomes das opções inválidas: nunca valores nem a password.
        var invalid = settings.Validate();
        if (invalid.Count != 0) throw new InvalidOperationException("Email SMTP is not configured or is invalid: " + string.Join(", ", invalid) + ".");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        var email = BuildMessage(message, settings);
        using var client = CreateClient(settings);
        var sending = false;
        var accepted = false;
        try
        {
            await client.ConnectAsync(settings.Host, settings.Port, SecureSocketOptions.StartTls, timeout.Token).ConfigureAwait(false);
            await client.AuthenticateAsync(settings.Username, settings.Password, timeout.Token).ConfigureAwait(false);
            sending = true;
            await client.SendAsync(email, timeout.Token).ConfigureAwait(false);
            accepted = true;
            await client.DisconnectAsync(true, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (accepted) return;
            logger.LogWarning(new EventId(4520, "TransactionalEmailFailed"), "Transactional email delivery failed.");
            throw new EmailDeliveryException(ClassifyFailure(exception, sending));
        }
    }

    /// <summary>
    /// Cliente SMTP com a validação do certificado do servidor e a revogação ativas (sem callback permissivo) e só TLS 1.2+.
    /// Não existe configuração que as desligue.
    /// </summary>
    internal static SmtpClient CreateClient(MonsterAspSmtpOptions settings) => new()
    {
        Timeout = settings.TimeoutSeconds * 1000,
        CheckCertificateRevocation = true,
        SslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13
    };

    internal static MimeMessage BuildMessage(TransactionalEmail message, MonsterAspSmtpOptions settings)
    {
        var email = new MimeMessage();
        email.From.Add(string.IsNullOrWhiteSpace(settings.DisplayName)
            ? MailboxAddress.Parse(settings.From)
            : new MailboxAddress(settings.DisplayName, settings.From));
        email.To.Add(MailboxAddress.Parse(message.To));
        // O Reply-To da mensagem (feedback, ADR-0098) só é aceite como caixa simples validada; caso contrário aplica-se o da configuração.
        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
        {
            if (!PocketVault.Web.Application.Feedback.FeedbackAddress.IsSafeMailbox(message.ReplyTo))
                throw new InvalidOperationException("The message reply-to address is not a plain mailbox.");
            email.ReplyTo.Add(new MailboxAddress(null, message.ReplyTo));
        }
        else if (!string.IsNullOrWhiteSpace(settings.ReplyTo)) email.ReplyTo.Add(MailboxAddress.Parse(settings.ReplyTo));
        email.Subject = message.Subject;
        var body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody };
        if (message.IncludeBrandLogo)
        {
            using var resource = typeof(MailKitEmailSender).Assembly.GetManifestResourceStream(
                "PocketVault.Web.Infrastructure.Email.pocketvault-primary-blue-email.png")
                ?? throw new InvalidOperationException("The embedded PocketVault email logo is missing.");
            var logo = new MemoryStream();
            resource.CopyTo(logo);
            logo.Position = 0;
            body.LinkedResources.Add("pocketvault-primary-blue-email.png", logo).ContentId = EmailTemplates.LogoContentId;
        }
        email.Body = body.ToMessageBody();
        return email;
    }

    public static EmailDeliveryOutcome ClassifyFailure(Exception exception, bool sendStarted) =>
        exception is SmtpCommandException rejected
            ? (int)rejected.StatusCode is >= 400 and < 500 ? EmailDeliveryOutcome.Retryable : EmailDeliveryOutcome.Permanent
            : sendStarted ? EmailDeliveryOutcome.Ambiguous
            : exception is IOException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException or SmtpProtocolException
                ? EmailDeliveryOutcome.Retryable : EmailDeliveryOutcome.Permanent;
}
