// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Canonical, versioned AAD for the wrapped VEK header.</summary>
public static class VaultHeaderContextCodec
{
    private static ReadOnlySpan<byte> Magic => "PVHC"u8;

    public static byte[] Create(VaultHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        ValidateHeaderFields(header);
        var result = new byte[4 + 1 + 4 + 16 + 1 + 4 + 4 + 4 + 16 + 1];
        Magic.CopyTo(result);
        result[4] = header.FormatVersion;
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(5, 4), header.SchemaVersion);
        header.VaultId.TryWriteBytes(result.AsSpan(9, 16), bigEndian: true, out _);
        result[25] = (byte)header.KdfAlgorithm;
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(26, 4), header.KdfParameters.MemoryKiB);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(30, 4), header.KdfParameters.Iterations);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(34, 4), header.KdfParameters.Parallelism);
        header.Salt.CopyTo(result, 38);
        result[54] = (byte)EnvelopePurpose.WrappedVaultKey;
        return result;
    }

    /// <summary>O esquema com que nasce um cofre novo (1: sem tabela de documentos; a ativação explícita é o único caminho para 2).</summary>
    public const uint NewVaultSchemaVersion = 1;

    /// <summary>O esquema que traz a tabela `documents`.</summary>
    public const uint DocumentsSchemaVersion = 2;

    /// <summary>Schema que acrescenta descriptor do kit e fixa o bloqueio de sync nesta versão.</summary>
    public const uint RecoveryKitSchemaVersion = 4;

    /// <summary>O esquema de cofre mais recente que esta versão sabe ler inteiro.</summary>
    /// <remarks>
    /// Subir este número é uma decisão de formato (as versões já distribuídas têm de o recusar).
    /// É só a <b>estrutura da base de dados</b>; a ligação criptográfica é <see cref="VaultEnvelopeBinding.Version"/>.
    /// </remarks>
    public const uint SupportedSchemaVersion = RecoveryKitSchemaVersion;

    /// <summary>O esquema mais antigo que esta versão ainda abre.</summary>
    public const uint MinimumSchemaVersion = 1;

    public static void ValidateHeaderFields(VaultHeader header)
    {
        if (header.FormatVersion != CryptoEnvelope.CurrentVersion)
            throw new VaultFormatException("The vault header version is not supported.");

        // Um cofre mais recente não é inválido: erro distinto para não parecer password errada.
        if (header.SchemaVersion > SupportedSchemaVersion)
            throw new VaultSchemaTooNewException(header.SchemaVersion, SupportedSchemaVersion);

        if (header.SchemaVersion < MinimumSchemaVersion)
            throw new VaultFormatException("The vault header version is not supported.");
        if (header.SchemaVersion == 3)
            throw new VaultFormatException("The vault header schema is reserved and not supported.");
        if (header.VaultId == Guid.Empty || header.VaultKeyId == Guid.Empty)
            throw new VaultFormatException("The vault header contains an invalid identifier.");
        if (header.KdfAlgorithm != KdfAlgorithm.Argon2id)
            throw new VaultFormatException("The vault header contains an unsupported KDF algorithm.");
        if (header.Salt is null || header.Salt.Length != 16)
            throw new VaultFormatException("The vault header contains an invalid salt.");
        header.KdfParameters.Validate();
        if (header.WrappedVaultKey is null || header.WrappedVaultKey.Length == 0)
            throw new VaultFormatException("The vault header does not contain a wrapped vault key.");
    }
}
