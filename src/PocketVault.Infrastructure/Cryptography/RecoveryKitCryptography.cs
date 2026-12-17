// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Cryptography;

public sealed class RecoveryKitCryptography(ICryptoService crypto) : IRecoveryKitCryptography
{
    private readonly ICryptoService _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));

    public RecoveryKitRecord Wrap(VaultHeader header, Guid recoveryId, ulong generation,
        ReadOnlySpan<byte> recoveryKey, ReadOnlySpan<byte> vaultKey)
    {
        ArgumentNullException.ThrowIfNull(header);
        VaultHeaderContextCodec.ValidateHeaderFields(header);
        if (recoveryKey.Length != CryptoSizes.KeySize)
            throw new ArgumentException("A chave do kit tem tamanho inválido.", nameof(recoveryKey));
        if (vaultKey.Length != CryptoSizes.KeySize)
            throw new ArgumentException("A chave do cofre tem tamanho inválido.", nameof(vaultKey));
        if (recoveryId == Guid.Empty) throw new ArgumentException("O identificador do kit é inválido.", nameof(recoveryId));
        if (generation is 0 or > long.MaxValue) throw new ArgumentOutOfRangeException(nameof(generation));

        var placeholder = new byte[RecoveryKitCodec.WrappedVaultKeySize];
        byte[]? aad = null;
        byte[]? encodedEnvelope = null;
        try
        {
            var contextRecord = new RecoveryKitRecord(RecoveryKitCodec.CurrentVersion, header.VaultId,
                header.VaultKeyId, recoveryId, generation, placeholder);
            aad = RecoveryKitCodec.CreateAssociatedData(contextRecord);
            var context = CreateEnvelopeContext(header, recoveryId);
            encodedEnvelope = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(vaultKey, recoveryKey, context, aad));
            if (encodedEnvelope.Length != RecoveryKitCodec.WrappedVaultKeySize)
                throw new VaultFormatException("O envelope do kit de recuperação tem tamanho inválido.");
            return contextRecord with { WrappedVaultKey = encodedEnvelope };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(placeholder);
            if (aad is not null) CryptographicOperations.ZeroMemory(aad);
            if (encodedEnvelope is not null) CryptographicOperations.ZeroMemory(encodedEnvelope);
        }
    }

    public SensitiveBuffer Unwrap(VaultHeader header, RecoveryKitRecord record, ReadOnlySpan<byte> recoveryKey)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(record);
        VaultHeaderContextCodec.ValidateHeaderFields(header);
        if (recoveryKey.Length != CryptoSizes.KeySize)
            throw new ArgumentException("A chave do kit tem tamanho inválido.", nameof(recoveryKey));
        if (record.VaultId != header.VaultId || record.VaultKeyId != header.VaultKeyId)
            throw new VaultFormatException("O kit pertence a outro cofre.");

        var envelope = CryptoEnvelopeCodec.Deserialize(record.WrappedVaultKey, header.VaultId);
        if (envelope.Context != CreateEnvelopeContext(header, record.RecoveryId))
            throw new VaultFormatException("O contexto do kit de recuperação é inválido.");

        byte[]? aad = null;
        byte[]? vaultKey = null;
        try
        {
            aad = RecoveryKitCodec.CreateAssociatedData(record);
            vaultKey = _crypto.Decrypt(envelope, recoveryKey, aad);
            if (vaultKey.Length != CryptoSizes.KeySize)
                throw new VaultFormatException("O envelope do kit de recuperação contém uma chave inválida.");
            var result = new SensitiveBuffer(vaultKey);
            vaultKey = null;
            return result;
        }
        finally
        {
            if (aad is not null) CryptographicOperations.ZeroMemory(aad);
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private static EnvelopeContext CreateEnvelopeContext(VaultHeader header, Guid recoveryId)
        => new(EnvelopePurpose.VaultRecoveryKitWrappedKey, header.VaultKeyId,
            VaultEnvelopeBinding.Version, recoveryId, header.VaultId);
}
