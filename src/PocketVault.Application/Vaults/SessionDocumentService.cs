// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Documentos através de uma sessão viva, admitidos pelo coordenador de operações.
/// </summary>
/// <remarks>
/// Como <see cref="SessionNoteService"/>; as escritas são críticas (ficheiros e linhas).
/// </remarks>
public sealed class SessionDocumentService
{
    private readonly IVaultDocumentService _documents;
    private readonly IVaultDocumentActivation _activation;
    private readonly IApplicationOperationCoordinator _operations;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public SessionDocumentService(IVaultDocumentService documents, IVaultDocumentActivation activation,
        IApplicationOperationCoordinator operations, IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _activation = activation ?? throw new ArgumentNullException(nameof(activation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _postCommitBackup = postCommitBackup;
    }

    /// <summary>Se este cofre já tem o esquema dos documentos.</summary>
    /// <remarks>Passa pela sessão: o <c>VaultAccess</c> nunca sai dela, pois fora ninguém verifica a revogação.</remarks>
    public Task<bool> IsActivatedAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentRead,
            token => Require(session).RunWithAccessAsync((access, _) => Task.FromResult(_activation.IsActive(access)), token), cancellationToken);

    public async Task<DocumentActivationOutcome> ActivateAsync(IVaultSession session, ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default)
    {
        var result = await _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentWrite,
            token => Require(session).RunWithAccessAsync((access, inner) => _activation.ActivateAsync(access, masterPassword, inner), token), cancellationToken).ConfigureAwait(false);
        if (result == DocumentActivationOutcome.Activated) await ScheduleBackupAsync().ConfigureAwait(false);
        return result;
    }

    public Task<IReadOnlyList<DocumentListItem>> ListAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentRead,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.ListAsync(access, inner), token), cancellationToken);

    public Task<DocumentLinkIndex> BuildLinkIndexAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentRead,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.BuildLinkIndexAsync(access, inner), token), cancellationToken);

    public async Task<DocumentMetadata> ImportAsync(IVaultSession session, DocumentImportRequest request, Stream content,
        long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        await ExecuteMutationAsync(ApplicationOperationCatalog.DocumentWrite,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.ImportAsync(access, request, content, totalBytes, progress, inner), token), cancellationToken);

    public async Task<DocumentMetadata> ReplaceContentAsync(IVaultSession session, DocumentMetadata document, Stream content,
        long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        await ExecuteMutationAsync(ApplicationOperationCatalog.DocumentWrite,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.ReplaceContentAsync(access, document, content, totalBytes, progress, inner), token), cancellationToken);

    public async Task<DocumentMetadata> UpdateAsync(IVaultSession session, DocumentMetadata document, CancellationToken cancellationToken = default) =>
        await ExecuteMutationAsync(ApplicationOperationCatalog.DocumentWrite,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.UpdateAsync(access, document, inner), token), cancellationToken);

    public Task ExportAsync(IVaultSession session, DocumentMetadata document, string destinationPath, bool overwrite,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentRead,
            token => Require(session).RunWithAccessAsync(async (access, inner) =>
            {
                await _documents.ExportAsync(access, document, destinationPath, overwrite, progress, inner).ConfigureAwait(false);
                return true;
            }, token), cancellationToken);

    public Task ReadContentAsync(IVaultSession session, DocumentMetadata document, Stream destination,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentRead,
            token => Require(session).RunWithAccessAsync(async (access, inner) =>
            {
                await _documents.ReadContentAsync(access, document, destination, progress, inner).ConfigureAwait(false);
                return true;
            }, token), cancellationToken);

    public async Task<DocumentDeletion> DeleteAsync(IVaultSession session, Guid documentId, long expectedRevision, CancellationToken cancellationToken = default) =>
        await ExecuteMutationAsync(ApplicationOperationCatalog.DocumentWrite,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.DeleteAsync(access, documentId, expectedRevision, inner), token), cancellationToken);


    /// <summary>
    /// Recupera o espaço dos órfãos. Uma vez por sessão, em segundo plano, e nunca no caminho
    /// do desbloqueio.
    /// </summary>
    public Task<DocumentSweepReport> SweepOrphansAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.DocumentSweep,
            token => Require(session).RunWithAccessAsync((access, inner) => _documents.SweepOrphansAsync(access, inner), token), cancellationToken);

    private static VaultSession Require(IVaultSession session) =>
        session as VaultSession ?? throw new VaultLockedException();

    private async Task<T> ExecuteMutationAsync<T>(ApplicationOperationOptions options,
        Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        var result = await _operations.ExecuteAsync(options, operation, cancellationToken).ConfigureAwait(false);
        await ScheduleBackupAsync().ConfigureAwait(false);
        return result;
    }

    private Task ScheduleBackupAsync() => _postCommitBackup?.ScheduleAsync() ?? Task.CompletedTask;
}
