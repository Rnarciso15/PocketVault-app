// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Cryptography;

public enum EnvelopePurpose : byte
{
    WrappedVaultKey = 1,
    VaultEntry = 2,
    BackupMetadata = 3,
    FidoWrappedVaultKey = 4,
    DeviceWrappedVaultKey = 5,
    RecoveryWrappedVaultKey = 6,
    // Cada propósito é distinto para que um envelope não possa ser lido como outro.
    // Segredo TOTP, cifrado com a chave do cofre (não embrulha chave nenhuma).
    TotpSecret = 7,
    // Metadados lidos só depois do desbloqueio: forma do TOTP, nomes de fatores e definições.
    PrivateMetadata = 8,
    VaultNote = 9,

    // Cabeçalho de um documento (blocos, tamanho, salt), cifrado com a chave do cofre porque é lido antes da chave de conteúdo.
    VaultDocumentHeader = 10,

    // Bloco de conteúdo, cifrado com a chave do conteúdo.
    VaultDocumentChunk = 11,

    // Nome, tipo, tamanho e ligações de um documento; vive na base de dados, não no .pvdoc.
    VaultDocumentMetadata = 12,
    VaultRecoveryKitWrappedKey = 13
}

public enum EncryptionAlgorithm : byte
{
    Aes256Gcm = 1
}

public sealed record EnvelopeContext(
    EnvelopePurpose Purpose,
    Guid KeyId,
    uint SchemaVersion,
    Guid RecordId,
    Guid VaultId);

public sealed class CryptoEnvelope
{
    // Version 2 binds every envelope to its vault through authenticated data.
    // Version 1 was never persisted in a released vault format.
    public const byte CurrentVersion = 2;

    public CryptoEnvelope(
        byte version,
        EncryptionAlgorithm algorithm,
        EnvelopeContext context,
        byte[] nonce,
        byte[] ciphertext,
        byte[] authenticationTag)
    {
        Version = version;
        Algorithm = algorithm;
        Context = context;
        Nonce = (nonce ?? throw new ArgumentNullException(nameof(nonce))).ToArray();
        Ciphertext = (ciphertext ?? throw new ArgumentNullException(nameof(ciphertext))).ToArray();
        AuthenticationTag = (authenticationTag ?? throw new ArgumentNullException(nameof(authenticationTag))).ToArray();
    }

    public byte Version { get; }
    public EncryptionAlgorithm Algorithm { get; }
    public EnvelopeContext Context { get; }
    public ReadOnlyMemory<byte> Nonce { get; }
    public ReadOnlyMemory<byte> Ciphertext { get; }
    public ReadOnlyMemory<byte> AuthenticationTag { get; }
}
