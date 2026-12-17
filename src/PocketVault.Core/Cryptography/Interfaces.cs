// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Cryptography;

public interface IKeyDerivationService
{
    byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength);
}

public interface ICryptoService
{
    CryptoEnvelope Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, EnvelopeContext context, ReadOnlySpan<byte> additionalAuthenticatedData = default);
    byte[] Decrypt(CryptoEnvelope envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> additionalAuthenticatedData = default);
}

public sealed class VaultAuthenticationException : Exception
{
    public VaultAuthenticationException() : base("The encrypted value could not be authenticated.") { }
}

public sealed class VaultFormatException : Exception
{
    public VaultFormatException(string message) : base(message) { }
}

/// <summary>
/// O cofre foi escrito por uma versão mais recente do PocketVault.
/// </summary>
/// <remarks>
/// Distinta de <see cref="VaultFormatException"/>: o cofre é válido mas esta versão não o sabe ler
/// inteiro («atualiza» e não «corrompido»). A recusa é obrigatória: apagar uma entrada num cofre
/// com documentos, a partir de uma versão que os desconhece, deixaria ficheiros órfãos.
/// </remarks>
public sealed class VaultSchemaTooNewException : Exception
{
    public VaultSchemaTooNewException(uint vaultSchemaVersion, uint supportedSchemaVersion)
        : base("Este cofre foi criado por uma versão mais recente do PocketVault. "
             + "Atualiza o PocketVault para o abrir. "
             + $"(cofre: versão {vaultSchemaVersion}; esta versão suporta até {supportedSchemaVersion})")
    {
        VaultSchemaVersion = vaultSchemaVersion;
        SupportedSchemaVersion = supportedSchemaVersion;
    }

    public uint VaultSchemaVersion { get; }
    public uint SupportedSchemaVersion { get; }
}
