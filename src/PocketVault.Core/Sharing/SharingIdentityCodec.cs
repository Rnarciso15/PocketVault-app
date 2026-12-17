// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;

namespace PocketVault.Core.Sharing;

/// <summary>Chaves públicas de uma conta para a partilha direta (ADR-0100): assinatura ECDSA P-256, encapsulamento HPKE P-256 e auto-certificação.</summary>
public sealed record SharingPublicIdentity(Guid AccountId, int KeyVersion, byte[] SigningPublicKey, byte[] EncapsulationPublicKey, byte[] SelfSignature);

/// <summary>Identidade completa em memória. As chaves privadas são zeradas em <see cref="Dispose"/>; nunca são registadas nem persistidas em claro.</summary>
public sealed class SharingIdentityKeys(Guid accountId, int keyVersion, byte[] signingPrivate, byte[] signingPublic, byte[] encapsulationPrivate, byte[] encapsulationPublic, byte[] selfSignature) : IDisposable
{
    public Guid AccountId { get; } = accountId;
    public int KeyVersion { get; } = keyVersion;
    public byte[] SigningPrivateKey { get; } = signingPrivate;
    public byte[] SigningPublicKey { get; } = signingPublic;
    public byte[] EncapsulationPrivateKey { get; } = encapsulationPrivate;
    public byte[] EncapsulationPublicKey { get; } = encapsulationPublic;
    public byte[] SelfSignature { get; } = selfSignature;

    public SharingPublicIdentity ToPublic() => new(AccountId, KeyVersion, SigningPublicKey, EncapsulationPublicKey, SelfSignature);

    public ECDsa CreateSigningKey() => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256, D = SigningPrivateKey, Q = new ECPoint { X = SigningPublicKey[1..33], Y = SigningPublicKey[33..65] }
    });

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(SigningPrivateKey);
        CryptographicOperations.ZeroMemory(EncapsulationPrivateKey);
    }
}

public sealed class SharingIdentityException() : Exception("Sharing identity is unavailable.");

/// <summary>
/// Porta C# da identidade de partilha (espelho de <c>sharing-identity.js</c>; os mesmos bytes, validados por vetores de
/// interoperabilidade). Inclui auto-certificação, impressão digital, número de segurança, código de contacto e a proteção das
/// chaves privadas com uma chave de embrulho derivada por HKDF do cofre (rótulo próprio, separada das chaves de conteúdo).
/// </summary>
public static class SharingIdentityCodec
{
    public const int WrappedIdentityLength = NonceLength + 64 + TagLength;
    private const int NonceLength = 12, TagLength = 16;
    private static readonly byte[] SelfLabel = Encoding.ASCII.GetBytes("pocketvault-sharing-identity-v1");
    private static readonly byte[] FingerprintLabel = Encoding.ASCII.GetBytes("pocketvault-identity-fingerprint-v1");
    private static readonly byte[] WrapLabel = Encoding.ASCII.GetBytes("pocketvault-sharing-identity-wrap-v1");
    private static readonly byte[] WrapKeyInfoLabel = Encoding.ASCII.GetBytes("pocketvault-sharing-identity-wrapkey-v1");

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts) { part.CopyTo(result, offset); offset += part.Length; }
        return result;
    }

    private static byte[] Int32Le(int value) => BitConverter.GetBytes(BitConverter.IsLittleEndian ? value : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value));

    public static byte[] SelfSignedBytes(Guid accountId, ReadOnlySpan<byte> signingPublic, ReadOnlySpan<byte> encapsulationPublic, int keyVersion) =>
        Concat(SelfLabel, accountId.ToByteArray(), Int32Le(keyVersion), signingPublic.ToArray(), encapsulationPublic.ToArray());

    public static SharingIdentityKeys Generate(Guid accountId, int keyVersion = 1)
    {
        if (accountId == Guid.Empty || keyVersion < 1) throw new ArgumentException("Identity parameters are invalid.");
        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = signing.ExportParameters(includePrivateParameters: true);
        var signingPublic = Concat([0x04], parameters.Q.X!, parameters.Q.Y!);
        var (encapsulationPrivate, encapsulationPublic) = HpkeP256.GenerateKeyPair();
        var signature = signing.SignData(SelfSignedBytes(accountId, signingPublic, encapsulationPublic, keyVersion), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new SharingIdentityKeys(accountId, keyVersion, parameters.D!, signingPublic, encapsulationPrivate, encapsulationPublic, signature);
    }

    private static ECDsa PublicSigningKey(ReadOnlySpan<byte> publicKey) =>
        ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = publicKey[1..33].ToArray(), Y = publicKey[33..65].ToArray() } });

    /// <summary>Verifica a auto-certificação. NÃO prova que a identidade pertence à pessoa certa: isso exige o número de segurança.</summary>
    public static bool VerifySelfCertification(SharingPublicIdentity identity)
    {
        try
        {
            if (identity.SigningPublicKey.Length != 65 || identity.EncapsulationPublicKey.Length != 65 || identity.SelfSignature.Length != 64) return false;
            using var key = PublicSigningKey(identity.SigningPublicKey);
            return key.VerifyData(SelfSignedBytes(identity.AccountId, identity.SigningPublicKey, identity.EncapsulationPublicKey, identity.KeyVersion), identity.SelfSignature,
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException) { return false; }
    }

    public static byte[] Fingerprint(SharingPublicIdentity identity) =>
        SHA256.HashData(Concat(FingerprintLabel, identity.AccountId.ToByteArray(), Int32Le(identity.KeyVersion), identity.SigningPublicKey, identity.EncapsulationPublicKey));

    private static IEnumerable<string> Digits(byte[] fingerprint)
    {
        for (var group = 0; group < 6; group++)
        {
            var value = BigInteger.Zero;
            for (var index = 0; index < 5; index++) value = (value << 8) | fingerprint[group * 5 + index];
            yield return (value % 100000).ToString(CultureInfo.InvariantCulture).PadLeft(5, '0');
        }
    }

    /// <summary>Número de segurança do par: 60 dígitos (12 grupos), iguais nas duas contas, ordenados pelos bytes do identificador.</summary>
    public static string SafetyNumber(SharingPublicIdentity own, SharingPublicIdentity other)
    {
        var ordered = own.AccountId.ToByteArray().AsSpan().SequenceCompareTo(other.AccountId.ToByteArray()) <= 0 ? new[] { own, other } : [other, own];
        return string.Join(' ', ordered.SelectMany(identity => Digits(Fingerprint(identity))));
    }

    public static string ContactCode(SharingPublicIdentity identity) =>
        $"pv1.{identity.AccountId.ToString().ToLowerInvariant()}.{Convert.ToHexStringLower(Fingerprint(identity).AsSpan(0, 16))}";

    public static bool TryParseContactCode(string? text, out Guid accountId, out string fingerprintPrefix)
    {
        accountId = Guid.Empty; fingerprintPrefix = string.Empty;
        var parts = (text ?? string.Empty).Trim().ToLowerInvariant().Split('.');
        if (parts.Length != 3 || parts[0] != "pv1" || parts[2].Length != 32 || !parts[2].All(Uri.IsHexDigit) || parts[1].Length != 36
            || !Guid.TryParseExact(parts[1], "D", out accountId)) return false;
        fingerprintPrefix = parts[2];
        return true;
    }

    public static bool ContactCodeMatches(string? code, SharingPublicIdentity identity)
    {
        if (!TryParseContactCode(code, out var account, out var prefix) || account != identity.AccountId) return false;
        var actual = Convert.ToHexStringLower(Fingerprint(identity).AsSpan(0, 16));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(prefix));
    }

    /// <summary>Chave de embrulho (32 bytes) derivada do VEK por HKDF-SHA256, com rótulo próprio e conta, distinta das chaves de conteúdo. Zerar depois de usar.</summary>
    public static byte[] DeriveWrapKey(ReadOnlySpan<byte> vaultKey, Guid accountId) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey.ToArray(), 32, new byte[32], Concat(WrapKeyInfoLabel, accountId.ToByteArray()));

    private static byte[] WrapAad(Guid accountId, int keyVersion) => Concat(WrapLabel, accountId.ToByteArray(), Int32Le(keyVersion));

    /// <summary>Cifra as duas chaves privadas (64 bytes) com AES-256-GCM: <c>nonce12 ‖ cifra64 ‖ etiqueta16</c> = 92 bytes.</summary>
    public static byte[] Wrap(SharingIdentityKeys identity, ReadOnlySpan<byte> wrapKey)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var plaintext = Concat(identity.SigningPrivateKey, identity.EncapsulationPrivateKey);
        try
        {
            var blob = new byte[WrappedIdentityLength];
            nonce.CopyTo(blob, 0);
            using var aead = new AesGcm(wrapKey, TagLength);
            aead.Encrypt(nonce, plaintext, blob.AsSpan(NonceLength, 64), blob.AsSpan(NonceLength + 64, TagLength), WrapAad(identity.AccountId, identity.KeyVersion));
            return blob;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    /// <summary>Recupera as privadas e confirma que produzem as públicas publicadas; <see cref="SharingIdentityException"/> perante qualquer divergência.</summary>
    public static SharingIdentityKeys Unwrap(ReadOnlySpan<byte> blob, ReadOnlySpan<byte> wrapKey, SharingPublicIdentity published)
    {
        var plaintext = new byte[64];
        try
        {
            if (blob.Length != WrappedIdentityLength) throw new SharingIdentityException();
            using (var aead = new AesGcm(wrapKey, TagLength))
                aead.Decrypt(blob[..NonceLength], blob.Slice(NonceLength, 64), blob.Slice(NonceLength + 64, TagLength), plaintext, WrapAad(published.AccountId, published.KeyVersion));
            var identity = new SharingIdentityKeys(published.AccountId, published.KeyVersion, plaintext[..32], published.SigningPublicKey, plaintext[32..], published.EncapsulationPublicKey, published.SelfSignature);
            try
            {
                var challenge = RandomNumberGenerator.GetBytes(16);
                using (var signing = identity.CreateSigningKey())
                {
                    var signature = signing.SignData(challenge, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                    using var verifier = PublicSigningKey(published.SigningPublicKey);
                    if (!verifier.VerifyData(challenge, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) throw new SharingIdentityException();
                }
                var sealedProbe = HpkeP256.Seal(published.EncapsulationPublicKey, [], [], challenge, out var enc);
                var opened = HpkeP256.Open(identity.EncapsulationPrivateKey, published.EncapsulationPublicKey, enc, [], [], sealedProbe);
                if (!CryptographicOperations.FixedTimeEquals(opened, challenge)) throw new SharingIdentityException();
                return identity;
            }
            catch { identity.Dispose(); throw; }
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException or SharingIdentityException) { throw new SharingIdentityException(); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }
}
