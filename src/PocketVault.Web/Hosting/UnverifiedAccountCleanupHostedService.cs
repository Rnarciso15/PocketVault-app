// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Hosting;

/// <summary>Executa de hora a hora a limpeza das contas por verificar com mais de 7 dias (ADR-0091 adenda (iii)).</summary>
public sealed class UnverifiedAccountCleanupHostedService(UnverifiedAccountCleanupService cleanup,
    ILogger<UnverifiedAccountCleanupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Atraso inicial: o arranque não compete com a prontidão nem com os testes que partilham a base.
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        while (true)
        {
            await RunRoundAsync(stoppingToken).ConfigureAwait(false);
            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false)) return;
        }
    }

    private async Task RunRoundAsync(CancellationToken stoppingToken)
    {
        try
        {
            await cleanup.CleanAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("A ronda de limpeza de contas por verificar falhou; será repetida na próxima execução. Tipo={ExceptionType}",
                exception.GetType().Name);
        }
    }
}
