// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Infrastructure.Email;

public sealed class TransactionalEmailWorker(SqlServerEmailOutbox outbox, IEmailSender sender, AccountEmailService accountEmail,
    IConfiguration configuration, IOptions<MonsterAspSmtpOptions> options, ILogger<TransactionalEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = configuration.GetValue<bool>("PocketVault:Email:DeliveryEnabled");
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("PocketVaultAuth"))) return;
        if (enabled && !options.Value.IsValid()) throw new InvalidOperationException("Email delivery configuration is invalid.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!enabled) await outbox.MaintainAsync(DateTimeOffset.UtcNow, stoppingToken).ConfigureAwait(false);
                var delivery = enabled ? await outbox.ClaimAsync(DateTimeOffset.UtcNow, stoppingToken).ConfigureAwait(false) : null;
                if (delivery is not null)
                {
                    var outcome = EmailDeliveryOutcome.Permanent;
                    try
                    {
                        var workItem = outbox.ReadWorkItem(delivery);
                        if (workItem.PasswordResetRequest is { } resetRequest)
                        {
                            outcome = EmailDeliveryOutcome.Retryable;
                            await accountEmail.ProcessQueuedPasswordResetRequestAsync(resetRequest, stoppingToken).ConfigureAwait(false);
                            outcome = EmailDeliveryOutcome.Sent;
                        }
                        else
                        {
                            outcome = EmailDeliveryOutcome.Ambiguous;
                            await sender.SendAsync(workItem.Email!, stoppingToken).ConfigureAwait(false);
                            outcome = EmailDeliveryOutcome.Sent;
                        }
                    }
                    catch (EmailDeliveryException failure) { outcome = failure.Outcome; }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                    catch (Exception) { /* Emails mantêm falha ambígua; pedidos de reset ficam limitados a quatro tentativas. */ }
                    finally { CryptographicOperations.ZeroMemory(delivery.Payload); }
                    await outbox.FinishAsync(delivery, outcome, DateTimeOffset.UtcNow, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                logger.LogWarning(new EventId(4523, "EmailOutboxUnavailable"), "Email outbox processing unavailable.");
            }
            await Task.Delay(enabled ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(5), stoppingToken).ConfigureAwait(false);
        }
    }
}
