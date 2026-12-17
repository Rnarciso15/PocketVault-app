// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;

namespace PocketVault.Core.Sharing;

public enum ShareItemType : byte { Credential = 1, Note = 2 }

/// <summary>Envolvente de partilha direta entre duas contas (ADR-0100). Só o destinatário abre; o servidor guarda bytes opacos.
/// Formato 2: a expiração (segundos Unix; 0 = sem expiração) e as versões de chave do remetente e do destinatário fazem parte
/// dos dados autenticados e da assinatura, por isso um servidor não as pode alterar sem invalidar a envolvente.</summary>
public sealed record ShareEnvelope(
    byte Format, Guid ShareId, Guid OwnerAccountId, Guid RecipientAccountId, ShareItemType ItemType, int ItemVersion,
    byte[] Enc, byte[] WrappedItemKey, byte[] Nonce, byte[] Payload, byte[] Signature,
    int OwnerKeyVersion = 1, int RecipientKeyVersion = 1, long ExpiresUnixSeconds = 0);

/// <summary>Selagem e abertura. A chave de elemento é aleatória por partilha; o conteúdo usa AES-256-GCM com AAD ligado
/// a todos os identificadores; a chave de elemento viaja encapsulada por HPKE; o remetente assina o conjunto (ECDSA P-256, P1363)
/// com uma etiqueta de domínio própria (distinta da auto-certificação da identidade). O formato 1 já não é aceite (sem degradação).</summary>
public static class ShareEnvelopeCodec
{
    public const byte CurrentFormat = 2;
    private const int ItemKeyLength = 32, NonceLength = 12, TagLength = 16;
    private static readonly byte[] SignatureLabel = Encoding.ASCII.GetBytes("pocketvault-share-envelope-sig-v2");

    public static ShareEnvelope Seal(Guid shareId, Guid owner, Guid recipient, ShareItemType type, int itemVersion,
        ReadOnlySpan<byte> content, ReadOnlySpan<byte> recipientEncapsulationPublicKey, ECDsa senderSigningKey,
        int ownerKeyVersion = 1, int recipientKeyVersion = 1, DateTimeOffset? expiresUtc = null)
    {
        if (shareId == Guid.Empty || owner == Guid.Empty || recipient == Guid.Empty || owner == recipient)
            throw new ArgumentException("Share identifiers are invalid.");
        if (!Enum.IsDefined(type) || itemVersion < 1 || ownerKeyVersion < 1 || recipientKeyVersion < 1) throw new ArgumentException("Share item is invalid.");
        var expires = expiresUtc?.ToUnixTimeSeconds() ?? 0;
        if (expires < 0) throw new ArgumentException("Share expiry is invalid.");
        var itemKey = RandomNumberGenerator.GetBytes(ItemKeyLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        try
        {
            var aad = Aad(CurrentFormat, shareId, owner, recipient, type, itemVersion, ownerKeyVersion, recipientKeyVersion, expires);
            var payload = new byte[content.Length + TagLength];
            using (var aead = new AesGcm(itemKey, TagLength))
                aead.Encrypt(nonce, content, payload.AsSpan(0, content.Length), payload.AsSpan(content.Length, TagLength), aad);
            var wrapped = HpkeP256.Seal(recipientEncapsulationPublicKey, Info(shareId, owner, recipient), aad, itemKey, out var enc);
            var unsigned = new ShareEnvelope(CurrentFormat, shareId, owner, recipient, type, itemVersion, enc, wrapped, nonce, payload, [], ownerKeyVersion, recipientKeyVersion, expires);
            return unsigned with { Signature = senderSigningKey.SignData(SignedBytes(unsigned), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation) };
        }
        finally { CryptographicOperations.ZeroMemory(itemKey); }
    }

    /// <summary>Verifica a assinatura do remetente (chave já verificada pelo destinatário) e abre o conteúdo.
    /// Lança <see cref="CryptographicException"/> perante qualquer falha, sem distinguir a causa. A expiração assinada é aplicada
    /// com o relógio fornecido (<paramref name="now"/>); sem relógio, só a assinatura a protege.</summary>
    public static byte[] Open(ShareEnvelope envelope, Guid expectedRecipient, ReadOnlySpan<byte> recipientPrivateKey,
        ReadOnlySpan<byte> recipientPublicKey, ECDsa senderVerificationKey, DateTimeOffset? now = null)
    {
        if (envelope.Format != CurrentFormat || envelope.RecipientAccountId != expectedRecipient || envelope.Nonce.Length != NonceLength
            || envelope.Payload.Length < TagLength || envelope.ExpiresUnixSeconds < 0
            || now is { } clock && envelope.ExpiresUnixSeconds != 0 && envelope.ExpiresUnixSeconds <= clock.ToUnixTimeSeconds())
            throw new CryptographicException("Share envelope is invalid.");
        if (!senderVerificationKey.VerifyData(SignedBytes(envelope), envelope.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new CryptographicException("Share envelope is invalid.");
        var aad = AadOf(envelope);
        var itemKey = HpkeP256.Open(recipientPrivateKey, recipientPublicKey, envelope.Enc, Info(envelope.ShareId, envelope.OwnerAccountId, envelope.RecipientAccountId), aad, envelope.WrappedItemKey);
        try
        {
            var content = new byte[envelope.Payload.Length - TagLength];
            using var aead = new AesGcm(itemKey, TagLength);
            aead.Decrypt(envelope.Nonce, envelope.Payload.AsSpan(0, content.Length), envelope.Payload.AsSpan(content.Length, TagLength), content, aad);
            return content;
        }
        finally { CryptographicOperations.ZeroMemory(itemKey); }
    }

    /// <summary>Verifica só a assinatura do remetente (sem abrir o conteúdo); usada pelo servidor, que nunca tem as chaves do destinatário.</summary>
    public static bool VerifySignature(ShareEnvelope envelope, ReadOnlySpan<byte> senderSigningPublicKey)
    {
        if (envelope.Format != CurrentFormat || senderSigningPublicKey.Length != 65 || senderSigningPublicKey[0] != 0x04 || envelope.Signature.Length != 64) return false;
        try
        {
            using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = senderSigningPublicKey.Slice(1, 32).ToArray(), Y = senderSigningPublicKey.Slice(33, 32).ToArray() } });
            return key.VerifyData(SignedBytes(envelope), envelope.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException) { return false; }
    }

    private static byte[] Info(Guid share, Guid owner, Guid recipient) =>
        [.. Encoding.ASCII.GetBytes("pocketvault-share-v1"), .. share.ToByteArray(), .. owner.ToByteArray(), .. recipient.ToByteArray()];

    private static byte[] AadOf(ShareEnvelope e) => Aad(e.Format, e.ShareId, e.OwnerAccountId, e.RecipientAccountId, e.ItemType, e.ItemVersion, e.OwnerKeyVersion, e.RecipientKeyVersion, e.ExpiresUnixSeconds);

    private static byte[] Aad(byte format, Guid share, Guid owner, Guid recipient, ShareItemType type, int version, int ownerKeyVersion, int recipientKeyVersion, long expires) =>
        [format, .. share.ToByteArray(), .. owner.ToByteArray(), .. recipient.ToByteArray(), (byte)type, .. BitConverter.GetBytes(version),
            .. BitConverter.GetBytes(ownerKeyVersion), .. BitConverter.GetBytes(recipientKeyVersion), .. BitConverter.GetBytes(expires)];

    private static byte[] SignedBytes(ShareEnvelope e)
    {
        using var stream = new MemoryStream();
        stream.Write(SignatureLabel);
        stream.Write(AadOf(e));
        foreach (var part in new[] { e.Enc, e.WrappedItemKey, e.Nonce, e.Payload })
        {
            stream.Write(BitConverter.GetBytes(part.Length));
            stream.Write(part);
        }
        return stream.ToArray();
    }
}
