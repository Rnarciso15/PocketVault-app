// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Persiste a credencial opaca do Desktop no envelope privado do cofre.</summary>
/// <remarks>
/// Cada leitura devolve uma cópia do chamador, que a limpa quando o pedido HTTP termina; o objeto lido
/// do disco também é limpo aqui. Assim o bloqueio revoga o único segredo de longa duração (a VEK).
/// </remarks>
public sealed class VaultSyncCredentialStore
{
    private readonly VaultSecurityService _security;

    public VaultSyncCredentialStore(VaultSecurityService security)
        => _security = security ?? throw new ArgumentNullException(nameof(security));

    public async Task SaveAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, string token,
        Guid clientId, DateTimeOffset expiresUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        var tokenBytes = Encoding.UTF8.GetBytes(token);
        try { await SaveAsync(header, vaultKey, tokenBytes, clientId, expiresUtc, cancellationToken).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(tokenBytes); }
    }

    /// <summary>Guarda bytes efémeros recebidos pelo transporte, sem os transformar em texto durável.</summary>
    public async Task SaveAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey, ReadOnlyMemory<byte> token,
        Guid clientId, DateTimeOffset expiresUtc, CancellationToken cancellationToken = default)
    {
        var tokenBytes = token.ToArray();
        try
        {
            var credential = new VaultSyncCredential(tokenBytes, clientId, expiresUtc);
            credential.Validate();
            var existing = await _security.ReadPrivateAsync(header, vaultKey, cancellationToken).ConfigureAwait(false);
            await _security.WritePrivateAsync(header, vaultKey,
                existing with { DesktopSyncCredential = credential }, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(tokenBytes); }
    }

    public async Task<VaultSyncCredential?> ReadAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey,
        CancellationToken cancellationToken = default)
    {
        var metadata = await _security.ReadPrivateAsync(header, vaultKey, cancellationToken).ConfigureAwait(false);
        var stored = metadata.DesktopSyncCredential;
        if (stored is null) return null;
        try
        {
            stored.Validate();
            return new VaultSyncCredential(stored.Token.ToArray(), stored.ClientId, stored.ExpiresUtc);
        }
        finally { CryptographicOperations.ZeroMemory(stored.Token); }
    }

    public async Task ClearAsync(VaultHeader header, ReadOnlyMemory<byte> vaultKey,
        CancellationToken cancellationToken = default)
    {
        var existing = await _security.ReadPrivateAsync(header, vaultKey, cancellationToken).ConfigureAwait(false);
        if (existing.DesktopSyncCredential is null) return;
        try
        {
            await _security.WritePrivateAsync(header, vaultKey,
                existing with { DesktopSyncCredential = null }, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(existing.DesktopSyncCredential.Token); }
    }
}
