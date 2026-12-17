// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;
using PocketVault.Core.Recovery;

namespace PocketVault.Application.Backups;

/// <summary>
/// O restauro visto de cima: preparar, olhar, e só então decidir.
/// </summary>
/// <remarks>
/// Interface para testar a sequência das perguntas sem pen nem Argon2id: «Restaurar parcialmente»
/// é uma ação separada com confirmação, e desistir em qualquer ponto não promove nada.
/// </remarks>
public interface IVaultRestoreCoordinator
{
    Task<IRestorePreparation> PrepareAsync(string fileName, string masterPassword,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken);

    /// <summary>Prepara um backup completo externo cujo caminho foi escolhido pelo utilizador.</summary>
    Task<IRestorePreparation> PrepareExternalAsync(string backupPath, string masterPassword,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
        => throw new NotSupportedException("This restore coordinator cannot prepare an external backup.");

    /// <summary>Valida profundamente uma cópia com o material da sessão ainda viva.</summary>
    Task<IRestorePreparation> PrepareForValidationAsync(string fileName, ReadOnlyMemory<byte> masterPassword,
        VaultAccess liveSession, CancellationToken cancellationToken);

    /// <summary>Valida a cópia anterior à recuperação com a VEK já autenticada pelo kit.</summary>
    Task<IRestorePreparation> PrepareForRecoveryValidationAsync(string fileName, RecoveryKitState expected,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
        => throw new NotSupportedException("This restore coordinator cannot validate a recovered vault key.");

    /// <summary>Autentica um backup externo com a VEK validada, sem promover dados.</summary>
    Task<IRestorePreparation> PrepareForExternalRecoveryValidationAsync(string backupPath, RecoveryKitState expected,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
        => throw new NotSupportedException("This restore coordinator cannot validate an external backup with a recovered vault key.");
}

/// <summary>Um restauro preparado e validado, ainda sem nada promovido.</summary>
public interface IRestorePreparation : IAsyncDisposable
{
    RestorePlan Plan { get; }
    bool CanRecordPartialRestore { get; }
    Task<RestoreOutcome> CompleteAsync(bool allowPartial, CancellationToken cancellationToken);
}
