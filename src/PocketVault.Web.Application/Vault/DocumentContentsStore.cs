// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Vault;

/// <summary>Where an upload stands: still receiving blocks, finished, or given up on.</summary>
public enum DocumentContentState
{
    Uploading = 1,
    Committed = 2,
    Aborted = 3
}

public sealed record DocumentContentRow(
    Guid VaultId, Guid ContentId, DocumentContentState State, int TotalChunks, long TotalContentBytes,
    long? CiphertextBytes, byte[]? Header, DateTimeOffset CreatedUtc, DateTimeOffset? CommittedUtc,
    DateTimeOffset LastActivityUtc, Guid? DocumentRecordId = null, bool LifecycleManaged = false);

public enum DocumentContentBeginOutcome
{
    Created,

    /// <summary>Already begun with exactly these totals: resuming an upload after a cut is harmless.</summary>
    AlreadyPresent,

    QuotaExceeded,

    /// <summary>Already begun with <b>different</b> totals, or already committed or aborted.</summary>
    Conflict
}

public enum DocumentContentCommitOutcome
{
    Committed,

    /// <summary>Already committed with exactly this header: repeating a commit is harmless.</summary>
    AlreadyCommitted,

    /// <summary>Already committed with a different header, or aborted, or never begun.</summary>
    Conflict
}

public enum DocumentContentAbortOutcome
{
    Aborted,

    /// <summary>Already aborted: repeating it is harmless.</summary>
    AlreadyAborted,

    /// <summary>Already committed, or never begun: nothing left to abort.</summary>
    Conflict
}

/// <summary>
/// The bookkeeping row for a document's content (ADR-0036, decision 5): which upload is in progress, which one
/// finished and with what header, which one was given up on. The bytes themselves are never here — only
/// <see cref="Vault.IVaultDocumentContentStore"/>, on disk, holds those.
/// </summary>
public interface IDocumentContentsStore
{
    Task<DocumentContentRow?> GetAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);

    Task<DocumentContentBeginOutcome> BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken);

    Task<DocumentContentCommitOutcome> CommitAsync(Guid vaultId, Guid contentId, byte[] header, long ciphertextBytes, CancellationToken cancellationToken);

    Task<DocumentContentAbortOutcome> AbortAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);

    /// <summary>Aborta um commit antigo sem referência, apenas se continuar sem referência no instante da transição.</summary>
    Task<bool> AbortOrphanAsync(Guid vaultId, Guid contentId, DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    Task TouchAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);

    /// <summary>Uploads expirados e linhas abortadas cujo último ensaio de limpeza já pode ser repetido.</summary>
    Task<IReadOnlyList<DocumentContentRow>> ListStaleUploadsAsync(DateTimeOffset olderThan, DateTimeOffset retryBefore, CancellationToken cancellationToken);

    Task MarkCleanupAttemptedAsync(Guid vaultId, Guid contentId, DateTimeOffset attemptedUtc, CancellationToken cancellationToken);

    /// <summary>Executa a remoção de um órfão enquanto uma transação serializable protege a ausência da row.</summary>
    Task<bool> DeleteIfMissingAsync(Guid vaultId, Guid contentId,
        Func<CancellationToken, Task<bool>> delete, CancellationToken cancellationToken);
}
