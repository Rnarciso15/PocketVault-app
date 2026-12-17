// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.Application.Vault;

/// <summary>Aborta uploads antigos e remove os respetivos blocos opacos, sem tocar em conteúdo confirmado.</summary>
public sealed class DocumentUploadCleanupService(IDocumentContentsStore contents, IVaultDocumentContentStore blocks,
    ICloudQuotaReservationStore quota, IDocumentUploadCoordinator coordinator)
{
    private readonly IDocumentContentsStore _contents = contents ?? throw new ArgumentNullException(nameof(contents));
    private readonly IVaultDocumentContentStore _blocks = blocks ?? throw new ArgumentNullException(nameof(blocks));
    private readonly ICloudQuotaReservationStore _quota = quota ?? throw new ArgumentNullException(nameof(quota));
    private readonly IDocumentUploadCoordinator _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));

    /// <summary>
    /// Limpa apenas uploads que já eram antigos quando a ronda começou.
    /// </summary>
    /// <remarks>
    /// A transição <c>Uploading → Aborted</c> é condicional e ocorre enquanto o lock exclusivo do
    /// filesystem impede a publicação de outro bloco. Um PUT já em curso termina antes; um commit
    /// entretanto concluído devolve conflito e o conteúdo confirmado não é removido. Uma falha de
    /// I/O deixa uma linha aborted e bytes órfãos, que uma próxima ronda pode limpar.
    /// </remarks>
    public async Task<DocumentUploadCleanupResult> CleanAsync(DateTimeOffset olderThan,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var stale = await _contents.ListStaleUploadsAsync(olderThan, now - TimeSpan.FromHours(1), cancellationToken).ConfigureAwait(false);
        var expired = await _quota.ListExpiredUploadsAsync(now, cancellationToken).ConfigureAwait(false);
        var candidates = stale.Select(upload => (VaultId: upload.VaultId, ContentId: upload.ContentId, AccountId: (Guid?)null))
            .Concat(expired.Select(reservation => (VaultId: reservation.VaultId, ContentId: reservation.ReservationId, AccountId: (Guid?)reservation.AccountId)))
            .GroupBy(candidate => (candidate.VaultId, candidate.ContentId))
            .Select(group => group.OrderByDescending(candidate => candidate.AccountId.HasValue).First())
            .Take(500).ToArray();
        var aborted = 0;
        var removed = 0;
        var races = 0;
        var failures = 0;
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var uploadLock = await _coordinator.AcquireAsync(candidate.VaultId, candidate.ContentId, cancellationToken).ConfigureAwait(false);
                var current = await _contents.GetAsync(candidate.VaultId, candidate.ContentId, cancellationToken).ConfigureAwait(false);
                var shouldMarkCleanup = current is { State: DocumentContentState.Aborted };
                if (current is { State: DocumentContentState.Uploading })
                {
                    if (current.LastActivityUtc >= olderThan) { races++; continue; }
                    var becameCommitted = false;
                    var becameActive = false;
                    await uploadLock.EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
                    var deleted = await _blocks.DeleteIfAsync(candidate.VaultId, candidate.ContentId, async token =>
                    {
                        var latest = await _contents.GetAsync(candidate.VaultId, candidate.ContentId, token).ConfigureAwait(false);
                        if (latest is { State: DocumentContentState.Committed })
                        {
                            becameCommitted = true;
                            return false;
                        }
                        if (latest is { State: DocumentContentState.Uploading })
                        {
                            if (latest.LastActivityUtc >= olderThan)
                            {
                                becameActive = true;
                                return false;
                            }
                            var outcome = await _contents.AbortAsync(candidate.VaultId, candidate.ContentId, token).ConfigureAwait(false);
                            if (outcome == DocumentContentAbortOutcome.Conflict) return false;
                            aborted++;
                        }
                        return true;
                    }, cancellationToken).ConfigureAwait(false);
                    if (!deleted)
                    {
                        if (becameCommitted)
                            await _quota.ReleaseUploadAsync(candidate.VaultId, candidate.ContentId, CancellationToken.None).ConfigureAwait(false);
                        else if (!becameActive) races++;
                        continue;
                    }
                    await _quota.ReleaseUploadAsync(candidate.VaultId, candidate.ContentId, CancellationToken.None).ConfigureAwait(false);
                    await _contents.MarkCleanupAttemptedAsync(candidate.VaultId, candidate.ContentId, now, cancellationToken).ConfigureAwait(false);
                    removed++;
                    continue;
                }
                else if (current is { State: DocumentContentState.Committed })
                {
                    if (current.LifecycleManaged && current.DocumentRecordId is null && current.CreatedUtc < olderThan)
                    {
                        await uploadLock.EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
                        var removedOrphan = await _blocks.DeleteIfAsync(candidate.VaultId, candidate.ContentId,
                            token => _contents.AbortOrphanAsync(candidate.VaultId, candidate.ContentId, olderThan, token), cancellationToken).ConfigureAwait(false);
                        if (!removedOrphan) { races++; continue; }
                        await _quota.ReleaseUploadAsync(candidate.VaultId, candidate.ContentId, CancellationToken.None).ConfigureAwait(false);
                        await _contents.MarkCleanupAttemptedAsync(candidate.VaultId, candidate.ContentId, now, cancellationToken).ConfigureAwait(false);
                        removed++;
                        continue;
                    }
                    // Uma falha depois do commit pode deixar a reserva. Libertá-la não toca no conteúdo confirmado.
                    await _quota.ReleaseUploadAsync(candidate.VaultId, candidate.ContentId, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (current is null)
                {
                    if (candidate.AccountId is not { } accountId) { races++; continue; }
                    await uploadLock.EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
                    var deletedExpiredOrphan = await _quota.CleanupExpiredUploadAsync(accountId,
                        candidate.VaultId, candidate.ContentId, token => _contents.DeleteIfMissingAsync(
                            candidate.VaultId, candidate.ContentId,
                            deleteToken => _blocks.DeleteIfAsync(candidate.VaultId, candidate.ContentId,
                                static _ => Task.FromResult(true), deleteToken), token), cancellationToken).ConfigureAwait(false);
                    if (!deletedExpiredOrphan) { races++; continue; }
                    removed++;
                    continue;
                }

                await uploadLock.EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
                var deletedAborted = await _blocks.DeleteIfAsync(candidate.VaultId, candidate.ContentId, async token =>
                {
                    // The row remains as an Aborted tombstone, so Begin cannot recreate this identity.
                    var latest = await _contents.GetAsync(candidate.VaultId, candidate.ContentId, token).ConfigureAwait(false);
                    return latest is { State: DocumentContentState.Aborted };
                }, cancellationToken).ConfigureAwait(false);
                if (!deletedAborted)
                {
                    races++;
                    continue;
                }
                await _quota.ReleaseUploadAsync(candidate.VaultId, candidate.ContentId, CancellationToken.None).ConfigureAwait(false);
                if (shouldMarkCleanup)
                    await _contents.MarkCleanupAttemptedAsync(candidate.VaultId, candidate.ContentId, now, cancellationToken).ConfigureAwait(false);
                removed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                failures++;
                try
                {
                    await _contents.MarkCleanupAttemptedAsync(candidate.VaultId, candidate.ContentId, now, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception) { }
            }
        }
        return new DocumentUploadCleanupResult(candidates.Length, aborted, removed, races, failures);
    }
}

/// <summary>Resultado agregado, sem IDs, nomes ou conteúdo de documentos.</summary>
public sealed record DocumentUploadCleanupResult(int Candidates, int Aborted, int BlockDirectoriesRemoved,
    int CommittedDuringCleanup, int FileSystemFailures);
