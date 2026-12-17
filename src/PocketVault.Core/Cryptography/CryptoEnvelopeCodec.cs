// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;

namespace PocketVault.Core.Cryptography;

public static class CryptoEnvelopeCodec
{
    private static ReadOnlySpan<byte> Magic => "PVLT"u8;
    // v2 adds the authenticated VaultId after the v1 fixed header.
    private const int HeaderSize = 66;
    private const int MaximumCiphertextSize = 1024 * 1024;

    public static byte[] Serialize(CryptoEnvelope envelope)
    {
        Validate(envelope);
        var header = CreateAssociatedData(envelope.Version, envelope.Algorithm, envelope.Context, envelope.Ciphertext.Length);
        var result = new byte[header.Length + envelope.Nonce.Length + envelope.Ciphertext.Length + envelope.AuthenticationTag.Length];
        header.CopyTo(result, 0);
        envelope.Nonce.Span.CopyTo(result.AsSpan(HeaderSize));
        envelope.Ciphertext.Span.CopyTo(result.AsSpan(HeaderSize + envelope.Nonce.Length));
        envelope.AuthenticationTag.Span.CopyTo(result.AsSpan(HeaderSize + envelope.Nonce.Length + envelope.Ciphertext.Length));
        return result;
    }

    public static CryptoEnvelope Deserialize(ReadOnlySpan<byte> encoded, Guid vaultId)
    {
        if (encoded.Length < HeaderSize + CryptoSizes.NonceSize + CryptoSizes.TagSize)
            throw new VaultFormatException("The encrypted envelope is truncated.");
        if (!encoded[..4].SequenceEqual(Magic))
            throw new VaultFormatException("The encrypted envelope has an invalid signature.");

        var version = encoded[4];
        var purpose = (EnvelopePurpose)encoded[5];
        var algorithm = (EncryptionAlgorithm)encoded[6];
        if (encoded[7] != 0)
            throw new VaultFormatException("The encrypted envelope contains unsupported flags.");

        var keyId = new Guid(encoded.Slice(8, 16), bigEndian: true);
        var schemaVersion = BinaryPrimitives.ReadUInt32BigEndian(encoded.Slice(24, 4));
        var recordId = new Guid(encoded.Slice(28, 16), bigEndian: true);
        var encodedVaultId = new Guid(encoded.Slice(50, 16), bigEndian: true);
        if (encodedVaultId != vaultId)
            throw new VaultFormatException("The encrypted envelope belongs to a different vault.");
        var nonceLength = encoded[44];
        var tagLength = encoded[45];
        var encodedLength = BinaryPrimitives.ReadUInt32BigEndian(encoded.Slice(46, 4));
        if (encodedLength > int.MaxValue)
            throw new VaultFormatException("The encrypted envelope length is invalid.");
        var ciphertextLength = (int)encodedLength;

        if (ciphertextLength > MaximumCiphertextSize)
            throw new VaultFormatException("The encrypted envelope exceeds the supported size.");
        var expectedLength = checked(HeaderSize + nonceLength + ciphertextLength + tagLength);
        if (encoded.Length != expectedLength)
            throw new VaultFormatException("The encrypted envelope length is invalid.");

        var offset = HeaderSize;
        var nonce = encoded.Slice(offset, nonceLength).ToArray();
        offset += nonceLength;
        var ciphertext = encoded.Slice(offset, ciphertextLength).ToArray();
        offset += ciphertextLength;
        var tag = encoded.Slice(offset, tagLength).ToArray();
        var envelope = new CryptoEnvelope(version, algorithm, new EnvelopeContext(purpose, keyId, schemaVersion, recordId, vaultId), nonce, ciphertext, tag);
        Validate(envelope);
        return envelope;
    }

    public static byte[] CreateAssociatedData(byte version, EncryptionAlgorithm algorithm, EnvelopeContext context, int ciphertextLength, ReadOnlySpan<byte> additionalAuthenticatedData = default)
    {
        if (ciphertextLength is < 0 or > MaximumCiphertextSize)
            throw new ArgumentOutOfRangeException(nameof(ciphertextLength));
        var header = new byte[HeaderSize + additionalAuthenticatedData.Length];
        Magic.CopyTo(header);
        header[4] = version;
        header[5] = (byte)context.Purpose;
        header[6] = (byte)algorithm;
        context.KeyId.TryWriteBytes(header.AsSpan(8, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(24, 4), context.SchemaVersion);
        context.RecordId.TryWriteBytes(header.AsSpan(28, 16), bigEndian: true, out _);
        header[44] = CryptoSizes.NonceSize;
        header[45] = CryptoSizes.TagSize;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(46, 4), checked((uint)ciphertextLength));
        context.VaultId.TryWriteBytes(header.AsSpan(50, 16), bigEndian: true, out _);
        additionalAuthenticatedData.CopyTo(header.AsSpan(66));
        return header;
    }

    public static void Validate(CryptoEnvelope envelope)
    {
        if (envelope.Version != CryptoEnvelope.CurrentVersion)
            throw new VaultFormatException("The encrypted envelope version is not supported.");
        if (envelope.Algorithm != EncryptionAlgorithm.Aes256Gcm)
            throw new VaultFormatException("The encryption algorithm is not supported.");
        if (!Enum.IsDefined(envelope.Context.Purpose))
            throw new VaultFormatException("The encrypted envelope purpose is not supported.");
        if (envelope.Context.VaultId == Guid.Empty || envelope.Context.KeyId == Guid.Empty)
            throw new VaultFormatException("The encrypted envelope context is invalid.");
        if (envelope.Nonce.Length != CryptoSizes.NonceSize || envelope.AuthenticationTag.Length != CryptoSizes.TagSize)
            throw new VaultFormatException("The encrypted envelope has invalid cryptographic field sizes.");
        if (envelope.Ciphertext.Length > MaximumCiphertextSize)
            throw new VaultFormatException("The encrypted envelope exceeds the supported size limit.");
    }
}
