// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.Infrastructure.Feedback;

/// <summary>
/// Encaminha o feedback para o destino fixo configurado através do outbox persistente (ADR-0098). O destinatário nunca vem do
/// pedido; o remetente é sempre o SMTP autenticado de <c>PocketVault:Email</c>; o email do utilizador só segue em Reply-To.
/// </summary>
public sealed class SqlServerFeedbackForwarder(IOptions<FeedbackOptions> options, IServiceProvider services) : IFeedbackForwarder
{
    public bool Enabled => options.Value.ForwardingEnabled;

    public Task EnqueueAsync(FeedbackEntry entry, Guid idempotencyKey, CancellationToken ct)
    {
        if (!Enabled) throw new InvalidOperationException("Feedback forwarding is disabled.");
        var message = FeedbackEmailTemplates.Forward(options.Value.SupportRecipient!, entry);
        return services.GetRequiredService<SqlServerEmailOutbox>().EnqueueAsync(message, idempotencyKey, ct);
    }
}

/// <summary>
/// Serviço em segundo plano do convite. Desligado por omissão e por configuração; idempotente (a conta é a chave do convite) e
/// sem estado em memória: reiniciar ou ter várias instâncias nunca duplica convites. Regista apenas contagens.
/// </summary>
public sealed class FeedbackInvitationWorker(IOptions<FeedbackOptions> options, IFeedbackInvitationStore store, IConfiguration configuration,
    TimeProvider clock, ILogger<FeedbackInvitationWorker> logger) : BackgroundService
{
    internal const int RetentionDays = 365;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value.Invitations;
        if (!settings.Enabled || string.IsNullOrWhiteSpace(configuration.GetConnectionString("PocketVaultAuth"))) return;
        FeedbackAddress.TryReadHttpsOrigin(configuration["PocketVault:Email:PublicOrigin"] ?? "https://pocketvault.pt", out var origin);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = clock.GetUtcNow();
                var queued = await store.InviteDueAsync(now, settings, origin, stoppingToken).ConfigureAwait(false);
                var purged = await store.PurgeAsync(now.AddDays(-RetentionDays), stoppingToken).ConfigureAwait(false);
                if (queued > 0 || purged > 0)
                    logger.LogInformation(new EventId(4530, "FeedbackInvitationsProcessed"), "Feedback invitations queued: {Queued}; purged: {Purged}.", queued, purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                logger.LogWarning(new EventId(4531, "FeedbackInvitationsUnavailable"), "Feedback invitation processing unavailable.");
            }
            await Task.Delay(TimeSpan.FromMinutes(settings.ScanIntervalMinutes), clock, stoppingToken).ConfigureAwait(false);
        }
    }
}
