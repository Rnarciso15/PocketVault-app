// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Hosting;

/// <summary>
/// Conclui as eliminações de conta aceites mas interrompidas a meio (ADR-0080, revisão de 2026-11-18, I7): a conta já está
/// desativada e sem credenciais, falta apagar o resto do cofre em lotes e escrever o tombstone. Corre pouco depois do arranque e
/// de cinco em cinco minutos; é idempotente e cada lote respeita os locks bolsa → conta dos escritores.
/// </summary>
public sealed class AccountDeletionResumeHostedService(IAccountDeletionStore deletion, TimeProvider time,
    ILogger<AccountDeletionResumeHostedService> logger) : BackgroundService
{
    private const int MaximumAccountsPerRound = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Atraso inicial: o arranque não compete com a prontidão nem com os testes que partilham a base.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        while (true)
        {
            await RunRoundAsync(stoppingToken).ConfigureAwait(false);
            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false)) return;
        }
    }

    internal async Task<int> RunRoundAsync(CancellationToken stoppingToken)
    {
        try
        {
            var completed = await deletion.ResumeInterruptedAsync(time.GetUtcNow(), MaximumAccountsPerRound, stoppingToken).ConfigureAwait(false);
            if (completed > 0)
                logger.LogInformation(new EventId(4541, "AccountDeletionResumed"), "Eliminações de conta retomadas e concluídas: {Completed}.", completed);
            return completed;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("A ronda de retoma de eliminações de conta falhou; será repetida. Tipo={ExceptionType}", exception.GetType().Name);
            return 0;
        }
    }
}
