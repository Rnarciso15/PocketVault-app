// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Security;
using PocketVault.Application.Backups;

namespace PocketVault.Application.Security;

public sealed class CoordinatedSecuritySettingsStore : ISecuritySettingsStore
{
    private readonly ISecuritySettingsStore _inner;
    private readonly IApplicationOperationCoordinator _operations;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public CoordinatedSecuritySettingsStore(ISecuritySettingsStore inner, IApplicationOperationCoordinator operations,
        IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _postCommitBackup = postCommitBackup;
    }

    public Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.SettingsLoad, _inner.LoadAsync, cancellationToken);

    public async Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default)
    {
        await _operations.ExecuteAsync(ApplicationOperationCatalog.SettingsSave,
            token => _inner.SaveAsync(settings, token), cancellationToken).ConfigureAwait(false);
        if (_postCommitBackup is not null) await _postCommitBackup.ScheduleAsync().ConfigureAwait(false);
    }
}
