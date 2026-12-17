// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public sealed class MfaVaultService : IMfaVaultService
{
    private readonly VaultService _vault;
    private readonly IVaultRepository _repository;
    private readonly IKeyDerivationService _keyDerivation;
    private readonly VaultSecurityService _security;
    private readonly IRecoveryKeyService _recovery;
    private readonly SemaphoreSlim _creationGate = new(1, 1);
    private readonly object _creationSync = new();
    private Guid? _incompleteCreationVaultId;

    public MfaVaultService(VaultService vault, IVaultRepository repository, IKeyDerivationService keyDerivation, VaultSecurityService security, IRecoveryKeyService recovery)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _keyDerivation = keyDerivation ?? throw new ArgumentNullException(nameof(keyDerivation));
        _security = security ?? throw new ArgumentNullException(nameof(security));
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
    }

    public async Task<string> CreateWithRecoveryAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default)
    {
        await _creationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await CreateWithRecoveryCoreAsync(masterPassword, cancellationToken).ConfigureAwait(false); }
        finally { _creationGate.Release(); }
    }

    private async Task<string> CreateWithRecoveryCoreAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken)
    {
        Guid? incompleteCreationVaultId;
        lock (_creationSync) incompleteCreationVaultId = _incompleteCreationVaultId;

        VaultHeader header;
        try
        {
            await _vault.CreateAsync(masterPassword, cancellationToken).ConfigureAwait(false);
            header = await _repository.ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
            lock (_creationSync) _incompleteCreationVaultId = header.VaultId;
        }
        catch (InvalidOperationException) when (incompleteCreationVaultId is not null)
        {
            // Resume only the vault this instance just created and only while its recovery metadata is
            // absent; never turn an existing/legacy vault into a creation flow or replace recovery metadata.
            header = await _repository.ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
            if (header.VaultId != incompleteCreationVaultId.Value
                || await _repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false) is not null)
                throw;
        }

        var access = await _vault.OpenAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        byte[]? passwordKey = null;
        // A copy of the vault key is a copy revocation cannot reach: zeroing the session's
        // buffer does nothing to an array carved out of it. It is cleared here, on every path.
        byte[]? vaultKey = null;
        try
        {
            passwordKey = await DerivePasswordKeyAsync(masterPassword, header, cancellationToken).ConfigureAwait(false);
            vaultKey = access.VaultKey.ToArray();
            var result = await _security.CreateAsync(header, passwordKey, vaultKey, cancellationToken).ConfigureAwait(false);
            try
            {
                var formatted = _recovery.Format(result.RecoveryKey);
                lock (_creationSync) _incompleteCreationVaultId = null;
                return formatted;
            }
            finally { CryptographicOperations.ZeroMemory(result.RecoveryKey); }
        }
        finally
        {
            access.Dispose();
            if (passwordKey is not null) CryptographicOperations.ZeroMemory(passwordKey);
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private Task<byte[]> DerivePasswordKeyAsync(ReadOnlyMemory<byte> password, VaultHeader header, CancellationToken cancellationToken)
        => Task.Run(() => _keyDerivation.DeriveKey(password.Span, header.Salt, header.KdfParameters, CryptoSizes.KeySize), cancellationToken);
}
