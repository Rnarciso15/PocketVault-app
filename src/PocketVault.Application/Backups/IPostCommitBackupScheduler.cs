// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Backups;

/// <summary>Agenda cópias externas depois de alterações confirmadas no cofre.</summary>
public interface IPostCommitBackupScheduler
{
    event Action<AutomaticBackupState>? StateChanged;
    Task ScheduleAsync(CancellationToken cancellationToken = default);
    Task RetryPendingAsync(CancellationToken cancellationToken = default);
    Task RetryNowAsync(CancellationToken cancellationToken = default);
    Task<AutomaticBackupState> GetStateAsync(CancellationToken cancellationToken = default);
    Task MarkExternalBackupCompletedAsync(AutomaticBackupState observedState, CancellationToken cancellationToken = default);
}
