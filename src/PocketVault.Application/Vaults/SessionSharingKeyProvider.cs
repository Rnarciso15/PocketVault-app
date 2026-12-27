// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Sharing;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Sharing;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Deriva, dentro da sessão viva, a chave que protege as chaves privadas de partilha (ADR-0100). A VEK nunca sai da sessão: só sai
/// a chave derivada por HKDF com rótulo e conta próprios (domínio separado das chaves de conteúdo), que quem a pede deve zerar.
/// </summary>
public sealed class SessionSharingKeyProvider(IApplicationOperationCoordinator operations, Func<IVaultSession?> session)
{
    public Task<SharingWrapKey> DeriveWrapKeyAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var current = session() as VaultSession ?? throw new VaultLockedException();
        return operations.ExecuteAsync(ApplicationOperationCatalog.VaultRead,
            token => current.RunWithAccessAsync((access, _) => Task.FromResult(new SharingWrapKey(access.Header.VaultId, SharingIdentityCodec.DeriveWrapKey(access.VaultKey, accountId))), token), cancellationToken);
    }
}
