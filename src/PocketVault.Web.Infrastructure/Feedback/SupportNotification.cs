// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.Infrastructure.Feedback;

public sealed class SupportNotification(IConfiguration configuration, IOptions<MonsterAspSmtpOptions> options,
    SqlServerEmailOutbox outbox, ILogger<SupportNotification> logger) : ISupportNotification
{
    public async Task<bool> ConfirmAsync(Guid requestId, string email, string? locale, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("PocketVault:Email:DeliveryEnabled") ||
            !options.Value.IsValid() || !FeedbackAddress.IsSafeMailbox(email))
            return false;

        var template = PocketVaultEmailCopy.Render(AccountEmailKind.SupportReceipt, EmailLanguages.FromLocale(locale), reference: requestId);
        try
        {
            await outbox.EnqueueAsync(new TransactionalEmail(email, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo),
                requestId, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            logger.LogWarning(new EventId(4511, "SupportNotificationFailed"), "Support receipt unavailable for request {RequestId}.", requestId);
            return false;
        }
    }

    public async Task NotifyAsync(Guid requestId, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("PocketVault:Email:DeliveryEnabled"))
        {
            logger.LogInformation(new EventId(4510, "SupportNotificationDevelopment"), "Support request received: {RequestId}. Email disabled.", requestId);
            return;
        }

        var settings = options.Value;
        if (!settings.IsValid() || string.IsNullOrWhiteSpace(settings.ReplyTo))
        {
            logger.LogWarning(new EventId(4511, "SupportNotificationFailed"), "Support notification unavailable for request {RequestId}.", requestId);
            return;
        }

        var template = PocketVaultEmailCopy.Render(AccountEmailKind.Support, EmailLanguages.Fallback, reference: requestId);
        try
        {
            await outbox.EnqueueAsync(new TransactionalEmail(settings.ReplyTo, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Nunca incluir a exceção SMTP: pode conter endereços ou detalhes de configuração.
            logger.LogWarning(new EventId(4511, "SupportNotificationFailed"), "Support notification unavailable for request {RequestId}.", requestId);
        }
    }
}
