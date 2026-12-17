// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.Vault;

/// <summary>
/// Retenção das chaves de idempotência das escritas (ADR-0112): apaga, em lotes curtos e de hora a hora, as chaves com mais de
/// <c>PocketVault:Vault:IdempotencyRetentionHours</c> (168 h = 7 dias por omissão, mínimo 24 h). Uma chave só serve para repetir
/// uma escrita cuja resposta se perdeu, o que acontece em segundos ou minutos; passado esse prazo o cliente gera outra. Sem isto
/// a tabela crescia sem limite (724 000 linhas num soak de 4 h).
/// </summary>
public sealed class IdempotencyRetentionService(IIdempotencyStore store, IConfiguration configuration,
    ILogger<IdempotencyRetentionService> logger) : BackgroundService
{
    public const string RetentionHoursKey = "PocketVault:Vault:IdempotencyRetentionHours";
    public const int DefaultRetentionHours = 168;
    public const int MinimumRetentionHours = 24;
    public const int BatchSize = 2000;
    private const int MaximumBatchesPerRun = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await RunOnceAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("A retenção das chaves de idempotência falhou; será repetida. Tipo={ExceptionType}", exception.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var hours = Math.Max(MinimumRetentionHours,
            int.TryParse(configuration[RetentionHoursKey], out var configured) ? configured : DefaultRetentionHours);
        var total = 0;
        for (var batch = 0; batch < MaximumBatchesPerRun; batch++)
        {
            var removed = await store.PurgeAsync(TimeSpan.FromHours(hours), cancellationToken, BatchSize).ConfigureAwait(false);
            total += removed;
            if (removed < BatchSize) break;
        }
        if (total > 0) logger.LogInformation("Retenção da idempotência: {Count} chaves removidas.", total);
        return total;
    }
}
