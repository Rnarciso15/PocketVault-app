// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Sharing;

namespace PocketVault.Web.Hosting;

/// <summary>Purga periodicamente as partilhas expiradas e liberta a quota do remetente (ADR-0100, revisão M2). Só corre com a partilha ativa.</summary>
public sealed class SharingPurgeHostedService(SharingService sharing, ILogger<SharingPurgeHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        while (true)
        {
            try { await sharing.PurgeExpiredAsync(200, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("A purga de partilhas expiradas falhou; repete na próxima ronda. Tipo={ExceptionType}", exception.GetType().Name);
            }
            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false)) return;
        }
    }
}
