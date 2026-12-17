// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;
using PocketVault.Core.Recovery;

namespace PocketVault.Infrastructure.Backups;

/// <summary>A ligação ao serviço real. Não decide nada; só traduz.</summary>
public sealed class VaultRestoreCoordinator : IVaultRestoreCoordinator
{
    private readonly VaultRestoreService _restore;
    private readonly string _backupDirectory;

    public VaultRestoreCoordinator(VaultRestoreService restore, string backupDirectory)
    {
        _restore = restore ?? throw new ArgumentNullException(nameof(restore));
        _backupDirectory = backupDirectory ?? throw new ArgumentNullException(nameof(backupDirectory));
    }

    public async Task<IRestorePreparation> PrepareAsync(string fileName, string masterPassword,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(masterPassword);
        try
        {
            var session = await _restore.PrepareAsync(Path.Combine(_backupDirectory, fileName), bytes, null, progress, cancellationToken)
                .ConfigureAwait(true);
            return new Preparation(session);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    public async Task<IRestorePreparation> PrepareExternalAsync(string backupPath, string masterPassword,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(masterPassword);
        if (!Path.IsPathFullyQualified(backupPath))
            throw new ArgumentException("O caminho do backup externo tem de ser completo.", nameof(backupPath));
        var bytes = System.Text.Encoding.UTF8.GetBytes(masterPassword);
        try
        {
            var session = await _restore.PrepareExternalAsync(backupPath, bytes, progress, cancellationToken).ConfigureAwait(false);
            return new Preparation(session);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    public async Task<IRestorePreparation> PrepareForValidationAsync(string fileName, ReadOnlyMemory<byte> masterPassword,
        VaultAccess liveSession, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(liveSession);
        var session = await _restore.PrepareAsync(Path.Combine(_backupDirectory, fileName), masterPassword,
            liveSession, progress: null, cancellationToken).ConfigureAwait(false);
        return new Preparation(session);
    }

    public async Task<IRestorePreparation> PrepareForRecoveryValidationAsync(string fileName, RecoveryKitState expected,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var session = await _restore.PrepareForRecoveryValidationAsync(Path.Combine(_backupDirectory, fileName), expected,
            vaultKey, cancellationToken).ConfigureAwait(false);
        return new Preparation(session);
    }

    public async Task<IRestorePreparation> PrepareForExternalRecoveryValidationAsync(string backupPath, RecoveryKitState expected,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentNullException.ThrowIfNull(expected);
        if (!Path.IsPathFullyQualified(backupPath))
            throw new ArgumentException("O caminho do backup externo tem de ser completo.", nameof(backupPath));
        var session = await _restore.PrepareForExternalRecoveryValidationAsync(backupPath, expected, vaultKey, cancellationToken)
            .ConfigureAwait(false);
        return new Preparation(session);
    }

    private sealed class Preparation(VaultRestoreSession session) : IRestorePreparation
    {
        public RestorePlan Plan => session.Plan;
        public bool CanRecordPartialRestore => session.CanRecordPartialRestore;
        public Task<RestoreOutcome> CompleteAsync(bool allowPartial, CancellationToken cancellationToken) =>
            session.CompleteAsync(allowPartial, cancellationToken);
        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}
