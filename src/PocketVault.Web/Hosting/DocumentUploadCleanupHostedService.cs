// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.Hosting;

/// <summary>Executa a limpeza idempotente de uploads abandonados no arranque e de hora a hora.</summary>
public sealed class DocumentUploadCleanupHostedService(DocumentUploadCleanupService cleanup, IConfiguration configuration,
    ILogger<DocumentUploadCleanupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = int.TryParse(configuration["Vault:DocumentUploads:CleanupAfterHours"], out var configuredHours) && configuredHours > 0
            ? Math.Min(configuredHours, (int)CloudQuotaReservationPolicy.UploadLifetime.TotalHours)
            : (int)CloudQuotaReservationPolicy.UploadLifetime.TotalHours;
        var age = TimeSpan.FromHours(hours);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (true)
        {
            await RunCleanupRoundAsync(age, stoppingToken).ConfigureAwait(false);
            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false)) return;
        }
    }

    private async Task RunCleanupRoundAsync(TimeSpan age, CancellationToken stoppingToken)
    {
        try
        {
            await cleanup.CleanAsync(DateTimeOffset.UtcNow - age, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // Uma falha transitória não deve parar o Web host nem expor detalhes de persistência nos logs.
            logger.LogWarning("A ronda de limpeza de uploads falhou; será repetida na próxima execução. Tipo={ExceptionType}",
                exception.GetType().Name);
        }
    }
}
