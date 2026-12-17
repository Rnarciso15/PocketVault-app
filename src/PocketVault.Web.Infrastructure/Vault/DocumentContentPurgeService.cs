// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.Vault;

/// <summary>
/// Remove do disco, depois do commit da eliminação de uma conta, o conteúdo dos documentos dos cofres apagados (ADR-0080).
/// Idempotente: uma pasta ausente conta como feita; uma falha deixa a linha para a próxima ronda, com recuo exponencial.
/// </summary>
public sealed class DocumentContentPurgeService(IDocumentContentPurgeStore queue, IVaultDocumentContentStore blocks,
    IDocumentUploadCoordinator coordinator, ILogger<DocumentContentPurgeService> logger) : BackgroundService
{
    private const int BatchSize = 200;
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await RunOnceAsync(DateTimeOffset.UtcNow, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("A ronda de purga de documentos eliminados falhou; será repetida. Tipo={ExceptionType}", exception.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <returns>O número de conteúdos removidos nesta ronda.</returns>
    public async Task<int> RunOnceAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var done = 0;
        var vaults = new HashSet<Guid>();
        foreach (var item in await queue.ListDueAsync(now, BatchSize, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Defesa em profundidade sob a garantia do conteúdo: uma linha viva (identificador de cofre reutilizado, tarefa
                // obsoleta) nunca perde os blocos; a tarefa obsoleta é descartada.
                var removed = false;
                await using (var guarantee = await coordinator.AcquireAsync(item.VaultId, item.ContentId, cancellationToken).ConfigureAwait(false))
                {
                    if (await queue.HasLiveContentAsync(item.VaultId, item.ContentId, cancellationToken).ConfigureAwait(false))
                        logger.LogWarning("Uma tarefa de purga referia um conteúdo com linha viva; o disco foi preservado e a tarefa descartada.");
                    else
                    {
                        await guarantee.EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
                        await blocks.DeleteAsync(item.VaultId, item.ContentId, cancellationToken).ConfigureAwait(false);
                        removed = true;
                    }
                }
                await queue.CompleteAsync(item.VaultId, item.ContentId, cancellationToken).ConfigureAwait(false);
                vaults.Add(item.VaultId);
                if (removed) done++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                // Sem identificadores nem caminhos no log.
                logger.LogWarning("Não foi possível purgar um documento de uma conta eliminada; será tentado novamente. Tipo={ExceptionType}",
                    exception.GetType().Name);
                await queue.RecordAttemptAsync(item.VaultId, item.ContentId, now, cancellationToken).ConfigureAwait(false);
            }
        }
        foreach (var vaultId in vaults)
        {
            try
            {
                if (await queue.IsVaultReleasedAsync(vaultId, cancellationToken).ConfigureAwait(false))
                    await blocks.RemoveVaultDirectoryIfEmptyAsync(vaultId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception) { /* A pasta vazia é só estética; a próxima purga do mesmo cofre repete. */ }
        }
        return done;
    }
}
