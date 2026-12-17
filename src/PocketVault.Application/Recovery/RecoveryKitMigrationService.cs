// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Backups;
using PocketVault.Application.Vaults;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Recovery;

/// <summary>Guarda uma cópia restaurável e validada antes de alterar a estrutura local do cofre.</summary>
public sealed class RecoveryKitMigrationService
{
    private readonly IRecoveryKitStore _store;
    private readonly IPreMigrationBackupService _backups;
    private readonly IVaultRestoreCoordinator _restore;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public RecoveryKitMigrationService(IRecoveryKitStore store, IPreMigrationBackupService backups,
        IVaultRestoreCoordinator restore, IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _restore = restore ?? throw new ArgumentNullException(nameof(restore));
        _postCommitBackup = postCommitBackup;
    }

    public async Task<bool> CommitAsync(VaultAccess access, RecoveryKitState expected,
        RecoveryKitReplacement replacement, ReadOnlyMemory<byte> currentPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(replacement);
        if (currentPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(currentPassword));
        access.ThrowIfRevoked();
        if (!HeadersEqual(access.Header, expected.Header))
            throw new VaultFormatException("A sessão aberta já não corresponde ao estado de migração.");

        await _backups.CreateAndValidateAsync(async (backup, token) =>
        {
            if (string.IsNullOrWhiteSpace(backup.FileName)
                || !string.Equals(backup.FileName, Path.GetFileName(backup.FileName), StringComparison.Ordinal)
                || !string.Equals(Path.GetExtension(backup.FileName), ".pvbak", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O serviço de cópias não devolveu um ficheiro .pvbak válido.");
            await using var prepared = await _restore.PrepareForValidationAsync(
                backup.FileName, currentPassword, access, token).ConfigureAwait(false);
            if (!prepared.Plan.IsComplete || prepared.Plan.VaultId != expected.Header.VaultId)
                throw new InvalidDataException("A cópia pré-migração não representa integralmente este cofre.");
        }, cancellationToken).ConfigureAwait(false);

        access.ThrowIfRevoked();
        var committed = await access.CommitAsync(() =>
            _store.TryCommitAsync(expected, replacement, cancellationToken)).ConfigureAwait(false);
        if (committed) access.ReplaceHeader(replacement.Header);
        if (committed && _postCommitBackup is not null) await _postCommitBackup.ScheduleAsync().ConfigureAwait(false);
        return committed;
    }

    public async Task<bool> CommitRecoveryAsync(VaultRecoverySession session, RecoveryKitReplacement replacement,
        DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(replacement);
        var expected = session.Snapshot;
        session.ThrowIfUnavailable(now);
        byte[]? vaultKey = null;
        try
        {
            await _backups.CreateAndValidateAsync(async (backup, token) =>
            {
                if (string.IsNullOrWhiteSpace(backup.FileName)
                    || !string.Equals(backup.FileName, Path.GetFileName(backup.FileName), StringComparison.Ordinal)
                    || !string.Equals(Path.GetExtension(backup.FileName), ".pvbak", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O serviço de cópias não devolveu um ficheiro .pvbak válido.");
                vaultKey = session.CopyVaultKey(now);
                await using var prepared = await _restore.PrepareForRecoveryValidationAsync(
                    backup.FileName, expected, vaultKey, token).ConfigureAwait(false);
                if (!prepared.Plan.IsComplete || prepared.Plan.VaultId != expected.Header.VaultId)
                    throw new InvalidDataException("A cópia pré-recuperação não representa integralmente este cofre.");
            }, cancellationToken).ConfigureAwait(false);

            session.ThrowIfUnavailable(now);
            var committed = await session.CommitAsync(now, () =>
                _store.TryCommitAsync(expected, replacement, cancellationToken)).ConfigureAwait(false);
            if (committed) session.Dispose();
            if (committed && _postCommitBackup is not null) await _postCommitBackup.ScheduleAsync().ConfigureAwait(false);
            return committed;
        }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private static bool HeadersEqual(VaultHeader left, VaultHeader right) =>
        left.FormatVersion == right.FormatVersion && left.SchemaVersion == right.SchemaVersion
        && left.VaultId == right.VaultId && left.VaultKeyId == right.VaultKeyId
        && left.KdfAlgorithm == right.KdfAlgorithm && left.KdfParameters == right.KdfParameters
        && left.Salt.AsSpan().SequenceEqual(right.Salt)
        && left.WrappedVaultKey.AsSpan().SequenceEqual(right.WrappedVaultKey);
}
