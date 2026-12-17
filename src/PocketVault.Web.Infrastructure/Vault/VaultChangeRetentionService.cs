// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.Vault;

/// <summary>
/// Retenção do feed de alterações (R4-A1): apaga os tombstones de registos eliminados há mais de
/// <c>PocketVault:Vault:TombstoneRetentionDays</c> (90 por omissão, mínimo 7). Os clientes com cursor mais antigo
/// recebem 410 e ressincronizam por snapshot.
/// </summary>
public sealed class VaultChangeRetentionService(IEncryptedVaultRecordStore store, IConfiguration configuration,
    ILogger<VaultChangeRetentionService> logger, TimeProvider? clock = null) : BackgroundService
{
    public const string RetentionDaysKey = "PocketVault:Vault:TombstoneRetentionDays";
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await RunOnceAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("A retenção do feed de alterações falhou; será repetida. Tipo={ExceptionType}", exception.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var days = Math.Max(7, int.TryParse(configuration[RetentionDaysKey], out var configured) ? configured : 90);
        var cutoff = (clock ?? TimeProvider.System).GetUtcNow().AddDays(-days);
        var total = 0;
        int removed;
        do
        {
            removed = await store.PurgeExpiredTombstonesAsync(cutoff, BatchSize, cancellationToken).ConfigureAwait(false);
            total += removed;
        }
        while (removed > 0);
        if (total > 0) logger.LogInformation("Retenção do feed: {Count} tombstones removidos.", total);
        return total;
    }
}
