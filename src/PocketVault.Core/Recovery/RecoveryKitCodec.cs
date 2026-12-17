// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;

namespace PocketVault.Core.Recovery;

/// <summary>Codec canónico PVKR v1. O envelope e todos os campos têm comprimentos fixos.</summary>
public static class RecoveryKitCodec
{
    private static ReadOnlySpan<byte> Magic => "PVKR"u8;
    public const byte CurrentVersion = 1;
    public const int AssociatedDataSize = 61;
    public const int SerializedSize = 191;
    public const int WrappedVaultKeySize = 126;
    private const int HeaderSize = SerializedSize - WrappedVaultKeySize;

    public static byte[] Serialize(RecoveryKitRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Validate(record);
        var header = CreateHeader(record);
        var wrappedVaultKey = record.WrappedVaultKey;
        var encoded = new byte[SerializedSize];
        try
        {
            header.CopyTo(encoded, 0);
            wrappedVaultKey.CopyTo(encoded, HeaderSize);
            return encoded;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(header);
            CryptographicOperations.ZeroMemory(wrappedVaultKey);
        }
    }

    public static RecoveryKitRecord Deserialize(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length != SerializedSize || !encoded[..Magic.Length].SequenceEqual(Magic))
            throw new VaultFormatException("O descriptor do kit de recuperação é inválido.");
        if (encoded[4] != CurrentVersion)
            throw new VaultFormatException("A versão do kit de recuperação não é suportada.");
        if (BinaryPrimitives.ReadUInt32BigEndian(encoded.Slice(61, 4)) != WrappedVaultKeySize)
            throw new VaultFormatException("O envelope do kit de recuperação tem tamanho inválido.");

        var record = new RecoveryKitRecord(encoded[4],
            new Guid(encoded.Slice(13, 16), bigEndian: true),
            new Guid(encoded.Slice(29, 16), bigEndian: true),
            new Guid(encoded.Slice(45, 16), bigEndian: true),
            BinaryPrimitives.ReadUInt64BigEndian(encoded.Slice(5, 8)),
            encoded[HeaderSize..].ToArray());
        Validate(record);
        return record;
    }

    public static byte[] CreateAssociatedData(RecoveryKitRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Validate(record);
        var header = CreateHeader(record);
        try { return header.AsSpan(0, AssociatedDataSize).ToArray(); }
        finally { CryptographicOperations.ZeroMemory(header); }
    }

    private static byte[] CreateHeader(RecoveryKitRecord record)
    {
        var header = new byte[HeaderSize];
        Magic.CopyTo(header);
        header[4] = record.Version;
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(5, 8), record.Generation);
        record.VaultId.TryWriteBytes(header.AsSpan(13, 16), bigEndian: true, out _);
        record.VaultKeyId.TryWriteBytes(header.AsSpan(29, 16), bigEndian: true, out _);
        record.RecoveryId.TryWriteBytes(header.AsSpan(45, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(61, 4), WrappedVaultKeySize);
        return header;
    }

    private static void Validate(RecoveryKitRecord record)
    {
        if (record.Version != CurrentVersion || record.VaultId == Guid.Empty || record.VaultKeyId == Guid.Empty ||
            record.RecoveryId == Guid.Empty || record.Generation is 0 or > long.MaxValue)
            throw new VaultFormatException("Os metadados do kit de recuperação são inválidos.");
        var wrappedVaultKey = record.WrappedVaultKey;
        try
        {
            if (wrappedVaultKey.Length != WrappedVaultKeySize)
                throw new VaultFormatException("O envelope do kit de recuperação tem tamanho inválido.");
        }
        finally { CryptographicOperations.ZeroMemory(wrappedVaultKey); }
    }
}
