// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Core.Cryptography;

/// <summary>
/// HPKE (RFC 9180), modo base, DHKEM(P-256, HKDF-SHA256) + HKDF-SHA256 + AES-GCM (ADR-0100).
/// Composição das primitivas da plataforma (ECDH, HKDF, AES-GCM) com a <i>key schedule</i> da RFC; validada contra o
/// vetor de teste do Apêndice A.3. Só cifra de uma mensagem por contexto (sequência 0): cada partilha usa um contexto novo,
/// logo nunca há reutilização de nonce. Não implementa os modos PSK/auth nem exportadores.
/// </summary>
public static class HpkeP256
{
    public const int PublicKeyLength = 65, PrivateKeyLength = 32, TagLength = 16, NonceLength = 12;
    private const ushort KemId = 0x0010, KdfId = 0x0001;
    private static readonly byte[] Version = Encoding.ASCII.GetBytes("HPKE-v1");

    /// <param name="aes256">AES-256-GCM (0x0002) se verdadeiro; senão AES-128-GCM (0x0001, usado no vetor da RFC).</param>
    public static byte[] Seal(ReadOnlySpan<byte> recipientPublicKey, ReadOnlySpan<byte> info, ReadOnlySpan<byte> aad,
        ReadOnlySpan<byte> plaintext, out byte[] enc, bool aes256 = true)
    {
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var parameters = ephemeral.ExportParameters(true);
        return SealWithEphemeral(parameters.D!, Uncompressed(parameters.Q), recipientPublicKey, info, aad, plaintext, out enc, aes256);
    }

    /// <summary>Uso interno e de teste: chave efémera fixada para reproduzir o vetor da RFC.</summary>
    internal static byte[] SealWithEphemeral(byte[] ephemeralPrivate, byte[] ephemeralPublic, ReadOnlySpan<byte> recipientPublicKey,
        ReadOnlySpan<byte> info, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext, out byte[] enc, bool aes256)
    {
        enc = ephemeralPublic;
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = ephemeralPrivate, Q = ToPoint(ephemeralPublic) });
        var dh = Agree(sender, recipientPublicKey);
        var sharedSecret = ExtractAndExpand(dh, enc, recipientPublicKey);
        var (key, nonce) = KeySchedule(sharedSecret, info, aes256);
        try
        {
            var output = new byte[plaintext.Length + TagLength];
            using var aead = new AesGcm(key, TagLength);
            aead.Encrypt(nonce, plaintext, output.AsSpan(0, plaintext.Length), output.AsSpan(plaintext.Length, TagLength), aad);
            return output;
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(sharedSecret); CryptographicOperations.ZeroMemory(dh); }
    }

    /// <summary>Abre uma mensagem; <see cref="CryptographicException"/> se a chave, a etiqueta, o <paramref name="info"/> ou os dados associados não coincidirem.</summary>
    public static byte[] Open(ReadOnlySpan<byte> recipientPrivateKey, ReadOnlySpan<byte> recipientPublicKey, ReadOnlySpan<byte> enc,
        ReadOnlySpan<byte> info, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> ciphertext, bool aes256 = true)
    {
        if (ciphertext.Length < TagLength) throw new CryptographicException("HPKE ciphertext too short.");
        using var recipient = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = recipientPrivateKey.ToArray(), Q = ToPoint(recipientPublicKey) });
        var dh = Agree(recipient, enc);
        var sharedSecret = ExtractAndExpand(dh, enc, recipientPublicKey);
        var (key, nonce) = KeySchedule(sharedSecret, info, aes256);
        try
        {
            var plaintext = new byte[ciphertext.Length - TagLength];
            using var aead = new AesGcm(key, TagLength);
            aead.Decrypt(nonce, ciphertext[..^TagLength], ciphertext[^TagLength..], plaintext, aad);
            return plaintext;
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(sharedSecret); CryptographicOperations.ZeroMemory(dh); }
    }

    /// <summary>Gera um par de chaves de encapsulamento (privada 32 bytes, pública 65 bytes não comprimida).</summary>
    public static (byte[] PrivateKey, byte[] PublicKey) GenerateKeyPair()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(true);
        return (parameters.D!, Uncompressed(parameters.Q));
    }

    private static byte[] Agree(ECDiffieHellman own, ReadOnlySpan<byte> otherPublic)
    {
        using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = ToPoint(otherPublic) });
        return own.DeriveRawSecretAgreement(other.PublicKey);
    }

    private static ECPoint ToPoint(ReadOnlySpan<byte> uncompressed)
    {
        if (uncompressed.Length != PublicKeyLength || uncompressed[0] != 0x04) throw new CryptographicException("HPKE public key must be an uncompressed P-256 point.");
        return new ECPoint { X = uncompressed.Slice(1, 32).ToArray(), Y = uncompressed.Slice(33, 32).ToArray() };
    }

    private static byte[] Uncompressed(ECPoint point)
    {
        var result = new byte[PublicKeyLength];
        result[0] = 0x04;
        point.X!.CopyTo(result, 1 + 32 - point.X.Length);
        point.Y!.CopyTo(result, 33 + 32 - point.Y.Length);
        return result;
    }

    private static byte[] KemSuite() => [.. "KEM"u8, (byte)(KemId >> 8), (byte)KemId];

    private static byte[] HpkeSuite(bool aes256) => [.. "HPKE"u8, (byte)(KemId >> 8), (byte)KemId, (byte)(KdfId >> 8), (byte)KdfId, 0x00, aes256 ? (byte)2 : (byte)1];

    private static byte[] LabeledExtract(byte[] suite, ReadOnlySpan<byte> salt, string label, ReadOnlySpan<byte> ikm) =>
        HKDF.Extract(HashAlgorithmName.SHA256, [.. Version, .. suite, .. Encoding.ASCII.GetBytes(label), .. ikm.ToArray()], salt.ToArray());

    private static byte[] LabeledExpand(byte[] suite, byte[] prk, string label, ReadOnlySpan<byte> info, int length)
    {
        var lengthBytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(lengthBytes, (ushort)length);
        return HKDF.Expand(HashAlgorithmName.SHA256, prk, length, [.. lengthBytes, .. Version, .. suite, .. Encoding.ASCII.GetBytes(label), .. info.ToArray()]);
    }

    private static byte[] ExtractAndExpand(byte[] dh, ReadOnlySpan<byte> enc, ReadOnlySpan<byte> recipientPublic)
    {
        var suite = KemSuite();
        var prk = LabeledExtract(suite, [], "eae_prk", dh);
        return LabeledExpand(suite, prk, "shared_secret", [.. enc.ToArray(), .. recipientPublic.ToArray()], 32);
    }

    private static (byte[] Key, byte[] Nonce) KeySchedule(byte[] sharedSecret, ReadOnlySpan<byte> info, bool aes256)
    {
        var suite = HpkeSuite(aes256);
        var pskIdHash = LabeledExtract(suite, [], "psk_id_hash", []);
        var infoHash = LabeledExtract(suite, [], "info_hash", info);
        byte[] context = [0x00, .. pskIdHash, .. infoHash];
        var secret = LabeledExtract(suite, sharedSecret, "secret", []);
        return (LabeledExpand(suite, secret, "key", context, aes256 ? 32 : 16), LabeledExpand(suite, secret, "base_nonce", context, NonceLength));
    }
}
