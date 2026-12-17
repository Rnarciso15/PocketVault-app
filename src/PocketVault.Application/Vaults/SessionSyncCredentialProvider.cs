// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Expõe a credencial privada apenas durante a sessão que abriu o cofre.</summary>
/// <remarks>
/// Não retém a VEK nem o bearer: cada aquisição lê o envelope privado sob o portão da sessão e entrega os
/// bytes ao transporte. Sessão revogada: o portão recusa o resultado; credencial expirada: bytes limpos, sem pedido HTTP.
/// </remarks>
public sealed class SessionSyncCredentialProvider : ISyncCredentialProvider
{
    private readonly VaultSyncCredentialStore _credentials;
    private readonly VaultSession _session;
    private readonly TimeProvider _clock;

    public SessionSyncCredentialProvider(VaultSyncCredentialStore credentials, IVaultSession session,
        TimeProvider? clock = null)
    {
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _session = session as VaultSession
            ?? throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        _clock = clock ?? TimeProvider.System;
    }

    public ValueTask<SyncCredentialLease?> AcquireAsync(CancellationToken cancellationToken = default) =>
        new(AcquireCoreAsync(cancellationToken));

    private Task<SyncCredentialLease?> AcquireCoreAsync(CancellationToken cancellationToken) =>
        _session.RunWithAccessAsync(async (access, sessionToken) =>
        {
            var vaultKey = access.VaultKey.ToArray();
            VaultSyncCredential? credential = null;
            try
            {
                credential = await _credentials.ReadAsync(access.Header, vaultKey, sessionToken).ConfigureAwait(false);
                if (credential is null || credential.ExpiresUtc <= _clock.GetUtcNow()) return null;

                var token = credential.Token;
                credential = null; // A posse passa para o lease, que a vai limpar.
                return new SyncCredentialLease(token);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
                if (credential is not null) CryptographicOperations.ZeroMemory(credential.Token);
            }
        }, cancellationToken);
}
