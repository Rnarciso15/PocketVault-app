// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Vault;

public sealed record DocumentContentPurgeItem(Guid VaultId, Guid ContentId, int Attempts);

/// <summary>Fila persistente da remoção, depois do commit, do conteúdo em disco de cofres apagados (ADR-0080).</summary>
public interface IDocumentContentPurgeStore
{
    Task<IReadOnlyList<DocumentContentPurgeItem>> ListDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);
    /// <summary>O cofre já não existe e não tem purgas pendentes: a pasta vazia pode ser removida.</summary>
    Task<bool> IsVaultReleasedAsync(Guid vaultId, CancellationToken cancellationToken);
    /// <summary>Existe uma linha viva em <c>document_contents</c> para este conteúdo: o disco não pode ser purgado.</summary>
    Task<bool> HasLiveContentAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);
    Task RecordAttemptAsync(Guid vaultId, Guid contentId, DateTimeOffset now, CancellationToken cancellationToken);
    Task CompleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);
}
