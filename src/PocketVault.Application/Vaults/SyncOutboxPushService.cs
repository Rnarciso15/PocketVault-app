// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Backups;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Envia a outbox durante uma sessão viva e revogável.</summary>
public sealed class SyncOutboxPushService
{
    private readonly IVaultRepository _repository;
    private readonly ISyncOutboxDispatcher _dispatcher;
    private readonly DocumentSyncOutboxPreflightService? _documentPreflight;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public SyncOutboxPushService(IVaultRepository repository, ISyncOutboxDispatcher dispatcher,
        IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _postCommitBackup = postCommitBackup;
    }

    /// <summary>Cria o emissor que confirma conteúdos de documentos antes de publicar envelopes.</summary>
    public SyncOutboxPushService(IVaultRepository repository, ISyncOutboxDispatcher dispatcher,
        DocumentSyncOutboxPreflightService documentPreflight,
        IPostCommitBackupScheduler? postCommitBackup = null)
        : this(repository, dispatcher, postCommitBackup)
        => _documentPreflight = documentPreflight ?? throw new ArgumentNullException(nameof(documentPreflight));

    public Task<SyncOutboxDispatchResult> PushAsync(IVaultSession session, Guid vaultId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        if (_documentPreflight is null)
            return PushAndScheduleAsync(session, null, vaultId, cancellationToken);
        if (session is not VaultSession owned)
            throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        return PushAndScheduleAsync(owned, owned, vaultId, cancellationToken);
    }

    private async Task<SyncOutboxDispatchResult> PushAndScheduleAsync(IVaultSession session, VaultSession? owned,
        Guid vaultId, CancellationToken cancellationToken)
    {
        var result = owned is null
            ? await session.RunAsync(token => PushCoreAsync(null, vaultId, token), cancellationToken).ConfigureAwait(false)
            : await owned.RunWithAccessAsync((access, token) => PushCoreAsync(access, vaultId, token), cancellationToken).ConfigureAwait(false);
        if (result.Applied + result.Conflicts > 0 && _postCommitBackup is not null)
            await _postCommitBackup.ScheduleAsync().ConfigureAwait(false);
        return result;
    }

    private async Task<SyncOutboxDispatchResult> PushCoreAsync(VaultAccess? access, Guid vaultId, CancellationToken token)
    {
        var documentContentIds = _documentPreflight is null
            ? (IReadOnlyDictionary<Guid, Guid>)new Dictionary<Guid, Guid>()
            : await _documentPreflight.PrepareAsync(access!, vaultId, token).ConfigureAwait(false);
        access?.ThrowIfRevoked();
        token.ThrowIfCancellationRequested();
        return await _dispatcher.DispatchAsync(vaultId, documentContentIds, token).ConfigureAwait(false);
    }
}
