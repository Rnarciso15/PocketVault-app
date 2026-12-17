// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Backups;

/// <param name="FirstPendingUtc">Instante da primeira alteração ainda sem backup; fixa o prazo máximo de espera.</param>
public sealed record AutomaticBackupState(bool HasPendingBackup, DateTimeOffset? RunAfterUtc,
    DateTimeOffset? FirstPendingUtc = null)
{
    public static AutomaticBackupState Empty { get; } = new(false, null);
}

public interface IAutomaticBackupStateStore
{
    Task<AutomaticBackupState> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AutomaticBackupState state, CancellationToken cancellationToken = default);
}
