// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.Feedback;

/// <summary>
/// Aplica automaticamente o prazo máximo de conservação do feedback e do suporte (por omissão 365 dias, mínimo 30,
/// <c>Feedback:RetentionDays</c>), sem depender de um administrador. Corre uma vez por dia, apaga em lotes limitados e
/// regista apenas contagens. Cada lote deixa uma linha de auditoria com o actor de sistema (<see cref="Guid.Empty"/>).
/// </summary>
public sealed class FeedbackRetentionWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock,
    ILogger<FeedbackRetentionWorker> logger) : BackgroundService
{
    internal const string AuditAction = "retention-auto";
    internal const int MaximumBatchesPerRound = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("PocketVaultAuth"))) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), clock, stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                logger.LogWarning(new EventId(4540, "FeedbackRetentionUnavailable"), "Feedback retention round failed; it will be retried.");
            }
            try { await Task.Delay(TimeSpan.FromHours(24), clock, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Uma ronda: lotes de até 1000 até não haver mais expirados (máximo de <see cref="MaximumBatchesPerRound"/>).</summary>
    internal async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var days = configuration.GetValue("Feedback:RetentionDays", 365);
        var total = 0;
        for (var batch = 0; batch < MaximumBatchesPerRound; batch++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<FeedbackAdminService>();
            var result = await service.DeleteExpiredAsync(days, new FeedbackMutation(Guid.Empty, AuditAction, clock.GetUtcNow()), ct).ConfigureAwait(false);
            total += result.Deleted;
            if (result.Deleted < 1000) break;
        }
        if (total > 0)
            logger.LogInformation(new EventId(4541, "FeedbackRetentionApplied"), "Feedback retention removed {Count} expired submissions.", total);
        return total;
    }
}
