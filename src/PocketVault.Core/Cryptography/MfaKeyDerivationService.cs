// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Core.Cryptography;

public sealed class MfaKeyDerivationService
{
    private static ReadOnlySpan<byte> RecoveryInfo => "PocketVault/RecoveryKey/v1"u8;
    private static ReadOnlySpan<byte> RecoveryEnvelopeInfo => "PocketVault/RecoveryEnvelope/v1"u8;
    private static ReadOnlySpan<byte> FidoEnvelopeInfo => "PocketVault/FidoEnvelope/v1"u8;
    private static ReadOnlySpan<byte> DeviceEnvelopeInfo => "PocketVault/DeviceEnvelope/v1"u8;

    public byte[] DeriveRecoveryKey(ReadOnlySpan<byte> recoveryKey, ReadOnlySpan<byte> salt, Guid vaultId)
    {
        if (recoveryKey.Length < 32) throw new ArgumentException("The recovery key must contain at least 256 bits.", nameof(recoveryKey));
        if (salt.Length < 16) throw new ArgumentException("The recovery salt is too short.", nameof(salt));
        Span<byte> vaultBytes = stackalloc byte[16];
        vaultId.TryWriteBytes(vaultBytes, bigEndian: true, out _);
        byte[]? prk = null;
        byte[]? info = null;
        try
        {
            prk = HkdfExtract(HashAlgorithmName.SHA256, vaultBytes, recoveryKey);
            info = Combine(RecoveryInfo, vaultBytes);
            return HkdfExpand(HashAlgorithmName.SHA256, prk, info, CryptoSizes.KeySize);
        }
        finally
        {
            if (prk is not null) CryptographicOperations.ZeroMemory(prk);
            if (info is not null) CryptographicOperations.ZeroMemory(info);
        }
    }

    public byte[] DeriveRecoveryEnvelopeKey(ReadOnlySpan<byte> passwordKey, ReadOnlySpan<byte> recoveryDerivedKey, Guid vaultId)
        => DeriveCombined(passwordKey, recoveryDerivedKey, vaultId, RecoveryEnvelopeInfo);

    public byte[] DeriveFidoEnvelopeKey(ReadOnlySpan<byte> passwordKey, ReadOnlySpan<byte> fidoSecret, Guid vaultId)
        => DeriveCombined(passwordKey, fidoSecret, vaultId, FidoEnvelopeInfo);

    public byte[] DeriveDeviceEnvelopeKey(ReadOnlySpan<byte> passwordKey, ReadOnlySpan<byte> deviceSecret, Guid vaultId)
        => DeriveCombined(passwordKey, deviceSecret, vaultId, DeviceEnvelopeInfo);

    private static byte[] DeriveCombined(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Guid vaultId, ReadOnlySpan<byte> info)
    {
        Span<byte> vaultBytes = stackalloc byte[16];
        vaultId.TryWriteBytes(vaultBytes, bigEndian: true, out _);
        var ikm = new byte[first.Length + second.Length];
        first.CopyTo(ikm);
        second.CopyTo(ikm.AsSpan(first.Length));
        byte[]? prk = null;
        byte[]? derivedInfo = null;
        try
        {
            prk = HkdfExtract(HashAlgorithmName.SHA256, vaultBytes, ikm);
            derivedInfo = Combine(info, vaultBytes);
            return HkdfExpand(HashAlgorithmName.SHA256, prk, derivedInfo, CryptoSizes.KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
            if (prk is not null) CryptographicOperations.ZeroMemory(prk);
            if (derivedInfo is not null) CryptographicOperations.ZeroMemory(derivedInfo);
        }
    }

    private static byte[] HkdfExtract(HashAlgorithmName algorithm, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> ikm)
    {
        byte[]? saltCopy = null;
        byte[]? ikmCopy = null;
        try
        {
            saltCopy = salt.ToArray();
            ikmCopy = ikm.ToArray();
            using var hmac = new HMACSHA256(saltCopy);
            return hmac.ComputeHash(ikmCopy);
        }
        finally
        {
            if (saltCopy is not null) CryptographicOperations.ZeroMemory(saltCopy);
            if (ikmCopy is not null) CryptographicOperations.ZeroMemory(ikmCopy);
        }
    }

    private static byte[] HkdfExpand(HashAlgorithmName algorithm, ReadOnlySpan<byte> prk, ReadOnlySpan<byte> info, int length)
    {
        byte[]? prkCopy = null;
        byte[]? output = null;
        var previous = Array.Empty<byte>();
        byte[]? input = null;
        try
        {
            prkCopy = prk.ToArray();
            output = new byte[length];
            using var hmac = new HMACSHA256(prkCopy);
            var offset = 0;
            byte counter = 1;
            while (offset < length)
            {
                input = new byte[previous.Length + info.Length + 1];
                previous.CopyTo(input, 0);
                info.CopyTo(input.AsSpan(previous.Length));
                input[^1] = counter++;
                byte[] block;
                try { block = hmac.ComputeHash(input); }
                finally
                {
                    CryptographicOperations.ZeroMemory(input);
                    input = null;
                }
                CryptographicOperations.ZeroMemory(previous);
                previous = block;
                var count = Math.Min(block.Length, length - offset);
                block.AsSpan(0, count).CopyTo(output.AsSpan(offset));
                offset += count;
            }
            return output;
        }
        catch
        {
            if (output is not null) CryptographicOperations.ZeroMemory(output);
            throw;
        }
        finally
        {
            if (prkCopy is not null) CryptographicOperations.ZeroMemory(prkCopy);
            if (input is not null) CryptographicOperations.ZeroMemory(input);
            CryptographicOperations.ZeroMemory(previous);
        }
    }

    private static byte[] Combine(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var result = new byte[first.Length + second.Length];
        first.CopyTo(result);
        second.CopyTo(result.AsSpan(first.Length));
        return result;
    }
}
