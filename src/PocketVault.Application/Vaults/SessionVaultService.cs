// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Backups;

namespace PocketVault.Application.Vaults;

/// <summary>CRUD facade that only runs through a live session.</summary>
public sealed class SessionVaultService
{
    private readonly IVaultService _vaultService;
    private readonly IApplicationOperationCoordinator _operations;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;
    private readonly SemaphoreSlim _projectionGate = new(1, 1);
    private readonly object _projectionSync = new();
    private IVaultSession? _projectionSession;
    private IReadOnlyList<SessionEntryProjection>? _projection;

    public SessionVaultService(IVaultService vaultService, IApplicationOperationCoordinator operations,
        IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _vaultService = vaultService ?? throw new ArgumentNullException(nameof(vaultService));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _postCommitBackup = postCommitBackup;
    }

    public Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.VaultRead,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => _vaultService.ReadEntriesAsync(access, sessionToken), token), cancellationToken);

    /// <summary>
    /// Sensitive process-local projection for the active session only: no password, notes or tags,
    /// and of the URL only its host. Discarded on lock, invalidation and shutdown.
    /// </summary>
    public async Task<IReadOnlyList<SessionEntryProjection>> ReadSessionProjectionsAsync(IVaultSession session, CancellationToken cancellationToken = default)
    {
        // Never serve a session that is no longer unlocked, even if the cache was not cleared yet.
        lock (_projectionSync)
            if (ReferenceEquals(_projectionSession, session) && _projection is not null)
            {
                if (session.IsUnlocked) return _projection;
                _projection = null; _projectionSession = null;
            }
        await _projectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_projectionSync)
                if (ReferenceEquals(_projectionSession, session) && _projection is not null)
                {
                    if (session.IsUnlocked) return _projection;
                    _projection = null; _projectionSession = null;
                    throw new VaultLockedException();
                }
            var values = await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultRead,
                token => RequireSession(session).RunWithAccessAsync(async (access, sessionToken) =>
                {
                    var entries = await _vaultService.ReadEntriesAsync(access, sessionToken).ConfigureAwait(false);
                    return (IReadOnlyList<SessionEntryProjection>)entries.Select(entry => new SessionEntryProjection(entry.Id, entry.Revision, entry.Name, entry.Username, entry.Category, entry.IsFavorite, WebsiteAddress.Host(entry.Url))).ToArray();
                }, token), cancellationToken).ConfigureAwait(false);
            lock (_projectionSync)
            {
                if (!session.IsUnlocked) return [];
                _projectionSession = session; _projection = values;
                return values;
            }
        }
        finally { _projectionGate.Release(); }
    }

    public void ClearSessionProjection(IVaultSession? session)
    {
        lock (_projectionSync)
            if (session is null || ReferenceEquals(_projectionSession, session)) { _projection = null; _projectionSession = null; }
    }

    /// <summary>Projects decrypted entries inside the session boundary so callers retain only the fields they need.</summary>
    public Task<IReadOnlyList<TProjection>> ReadEntryProjectionsAsync<TProjection>(IVaultSession session, Func<LoginEntry, TProjection> projector, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projector);
        return _operations.ExecuteAsync(ApplicationOperationCatalog.VaultRead,
            token => RequireSession(session).RunWithAccessAsync(async (access, sessionToken) =>
            {
                var entries = await _vaultService.ReadEntriesAsync(access, sessionToken);
                return (IReadOnlyList<TProjection>)entries.Select(projector).ToArray();
            }, token), cancellationToken);
    }

    public Task<LoginEntry?> ReadEntryAsync(IVaultSession session, Guid entryId, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.VaultRead,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => _vaultService.ReadEntryAsync(access, entryId, sessionToken), token), cancellationToken);

    public Task<LoginEntry> CreateEntryAsync(IVaultSession session, LoginEntry entry, CancellationToken cancellationToken = default) =>
        ExecuteWriteAsync(session, (access, token) => _vaultService.CreateEntryAsync(access, entry, token), cancellationToken);

    /// <summary>One coordinator admission and one session-gate acquisition for the whole import.</summary>
    /// <remarks>
    /// Build any index (e.g. the duplicate index) before calling: <see cref="VaultSession.RunWithAccessAsync"/>
    /// takes a non-reentrant gate, so reading through this service from inside the enumerated sequence deadlocks silently.
    /// </remarks>
    public async Task<int> ImportEntriesAsync(IVaultSession session, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default)
    {
        var count = await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultImport,
            token => RequireSession(session).RunWithAccessAsync(
                (access, sessionToken) => _vaultService.ImportEntriesAsync(access, entries, batchSize, written, sessionToken), token),
            cancellationToken).ConfigureAwait(false);
        ClearSessionProjection(session);
        if (count > 0) await ScheduleBackupAsync().ConfigureAwait(false);
        return count;
    }

    public async Task ChangeMasterPasswordAsync(IVaultSession session, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default)
    {
        await _operations.ExecuteAsync(ApplicationOperationCatalog.MasterPasswordChange, token =>
            RequireSession(session).RunWithAccessAsync(async (access, sessionToken) =>
            {
                await _vaultService.ChangeMasterPasswordAsync(access, currentMasterPassword, newMasterPassword, sessionToken);
                return true;
            }, token), cancellationToken);
        await ScheduleBackupAsync().ConfigureAwait(false);
    }

    public Task<LoginEntry> UpdateEntryAsync(IVaultSession session, LoginEntry entry, CancellationToken cancellationToken = default) =>
        ExecuteWriteAsync(session, (access, token) => _vaultService.UpdateEntryAsync(access, entry, token), cancellationToken);

    /// <summary>Atualiza um lote sob a mesma admissão de escrita e o mesmo portão de sessão.</summary>
    public async Task<IReadOnlyList<LoginEntry>> UpdateEntriesAsync(IVaultSession session,
        IReadOnlyList<LoginEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var requested = entries.ToArray();
        var updated = await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultWrite, token =>
            RequireSession(session).RunWithAccessAsync(
                (access, sessionToken) => _vaultService.UpdateEntriesAsync(access, requested, sessionToken), token),
            cancellationToken).ConfigureAwait(false);
        foreach (var entry in updated) ApplyToSessionProjection(session, entry);
        if (updated.Count > 0) await ScheduleBackupAsync().ConfigureAwait(false);
        return updated;
    }

    public async Task DeleteEntryAsync(IVaultSession session, Guid entryId, long revision, CancellationToken cancellationToken = default)
    {
        await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultWrite, token =>
            RequireSession(session).RunWithAccessAsync(async (access, sessionToken) =>
            {
                await _vaultService.DeleteEntryAsync(access, entryId, revision, sessionToken);
                return true;
            }, token), cancellationToken);
        RemoveFromSessionProjection(session, entryId);
        await ScheduleBackupAsync().ConfigureAwait(false);
    }

    private static VaultSession RequireSession(IVaultSession session) => session as VaultSession ?? throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));

    private async Task<LoginEntry> ExecuteWriteAsync(IVaultSession session, Func<VaultAccess, CancellationToken, Task<LoginEntry>> action, CancellationToken cancellationToken)
    {
        var result = await _operations.ExecuteAsync(ApplicationOperationCatalog.VaultWrite,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => action(access, sessionToken), token), cancellationToken).ConfigureAwait(false);
        ApplyToSessionProjection(session, result);
        await ScheduleBackupAsync().ConfigureAwait(false);
        return result;
    }

    private Task ScheduleBackupAsync() => _postCommitBackup?.ScheduleAsync() ?? Task.CompletedTask;

    /// <summary>Folds one written entry into the cached projection (O(1)) instead of discarding the cache.</summary>
    /// <remarks>Only touches the cache of the owning session; a locked session drops it; an uncached projection stays uncached.</remarks>
    private void ApplyToSessionProjection(IVaultSession session, LoginEntry entry)
    {
        lock (_projectionSync)
        {
            if (!ReferenceEquals(_projectionSession, session) || _projection is null) return;
            if (!session.IsUnlocked) { _projection = null; _projectionSession = null; return; }

            var written = new SessionEntryProjection(entry.Id, entry.Revision, entry.Name, entry.Username, entry.Category, entry.IsFavorite, WebsiteAddress.Host(entry.Url));
            var next = new List<SessionEntryProjection>(_projection.Count + 1);
            var placed = false;
            // Keeps storage order (an update keeps its row; a new entry is appended), as a fresh read would.
            foreach (var existing in _projection)
            {
                if (existing.Id == entry.Id) { next.Add(written); placed = true; continue; }
                next.Add(existing);
            }
            if (!placed) next.Add(written);
            _projection = next;
        }
    }

    private void RemoveFromSessionProjection(IVaultSession session, Guid entryId)
    {
        lock (_projectionSync)
        {
            if (!ReferenceEquals(_projectionSession, session) || _projection is null) return;
            if (!session.IsUnlocked) { _projection = null; _projectionSession = null; return; }
            _projection = _projection.Where(existing => existing.Id != entryId).ToArray();
        }
    }
}

/// <summary>These fields are sensitive session memory and are never persisted or logged.</summary>
public sealed record SessionEntryProjection(Guid Id, long Revision, string Name, string Username, string? Category, bool IsFavorite, string? Host)
{
    public bool HasWebsite => Host is not null;
}
