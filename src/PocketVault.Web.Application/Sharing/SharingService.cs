// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Sharing;
using PocketVault.Web.Application.Quotas;

namespace PocketVault.Web.Application.Sharing;

public sealed record CreateShareRequest(Guid ShareId, Guid RecipientAccountId, byte ItemType, int ItemVersion, int OwnerKeyVersion, int RecipientKeyVersion,
    byte[] Enc, byte[] WrappedItemKey, byte[] Nonce, byte[] Payload, byte[] Signature, DateTimeOffset? ExpiresUtc);

/// <summary>Autorização e quotas da partilha direta. O servidor só valida forma, identidade e limites: nunca abre envolventes.</summary>
public sealed class SharingService(ISharingStore store, CloudTechnicalQuotas quotas, TimeProvider time)
{
    public static readonly TimeSpan MaximumLifetime = TimeSpan.FromDays(365);
    private const int WrappedKeyLength = 32 + HpkeLengths.Tag, NonceLength = 12, SignatureLength = 64;
    /// <summary>Tamanho do blob opaco das privadas: nonce 12 + duas chaves privadas 64 + etiqueta 16. O servidor nunca confere o conteúdo.</summary>
    public const int WrappedPrivateLength = 12 + 64 + 16;

    private SharingLimits Limits => new(quotas.MaxActiveSharesSent, quotas.MaxActiveSharesReceived, quotas.MaxSharePayloadBytes, quotas.StorageBytesPerAccount, quotas.MaxPendingSharesPerPair);

    /// <summary>Verifica a auto-certificação (a chave de assinatura assina a si e à chave de encapsulamento) antes de guardar.</summary>
    public async Task<RegisterIdentityOutcome> RegisterIdentityAsync(Guid accountId, byte[] signingPublicKey, byte[] encapsulationPublicKey, int keyVersion,
        byte[] selfSignature, byte[]? wrappedPrivate, CancellationToken cancellationToken)
    {
        if (wrappedPrivate is not null && wrappedPrivate.Length != WrappedPrivateLength) throw new SharingRejectedException("invalid-identity");
        if (accountId == Guid.Empty || keyVersion < 1 || selfSignature is not { Length: SignatureLength } || !IsPoint(signingPublicKey) || !IsPoint(encapsulationPublicKey))
            throw new SharingRejectedException("invalid-identity");
        if (!VerifySelfSignature(accountId, signingPublicKey, encapsulationPublicKey, keyVersion, selfSignature))
            throw new SharingRejectedException("invalid-identity");
        return await store.RegisterIdentityAsync(new SharingIdentity(accountId, signingPublicKey, encapsulationPublicKey, keyVersion, selfSignature, time.GetUtcNow(), wrappedPrivate), cancellationToken).ConfigureAwait(false);
    }

    public Task<SharingIdentity?> FindIdentityAsync(Guid accountId, CancellationToken cancellationToken) => store.FindIdentityAsync(accountId, cancellationToken);
    public Task<SharingIdentity?> FindOwnIdentityAsync(Guid accountId, CancellationToken cancellationToken) => store.FindOwnIdentityAsync(accountId, cancellationToken);

    public async Task<CreateShareOutcome> CreateAsync(Guid ownerAccountId, CreateShareRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (ownerAccountId == Guid.Empty || request.ShareId == Guid.Empty || request.RecipientAccountId == Guid.Empty || request.RecipientAccountId == ownerAccountId
            || !Enum.IsDefined((ShareItemType)request.ItemType) || request.ItemVersion < 1 || request.OwnerKeyVersion < 1 || request.RecipientKeyVersion < 1
            || !IsPoint(request.Enc) || request.WrappedItemKey is not { Length: WrappedKeyLength } || request.Nonce is not { Length: NonceLength }
            || request.Signature is not { Length: SignatureLength } || request.Payload is not { Length: >= HpkeLengths.Tag } || request.Payload.Length > quotas.MaxSharePayloadBytes
            || request.ExpiresUtc is { } expires && (expires <= now || expires > now + MaximumLifetime))
            throw new SharingRejectedException("invalid-share");

        // O remetente só pode partilhar com as chaves públicas atuais do destinatário e assinar com a sua versão atual.
        var owner = await store.FindIdentityAsync(ownerAccountId, cancellationToken).ConfigureAwait(false);
        var recipient = await store.FindIdentityAsync(request.RecipientAccountId, cancellationToken).ConfigureAwait(false);
        if (owner is null || owner.KeyVersion != request.OwnerKeyVersion) return CreateShareOutcome.RecipientUnavailable;
        // A assinatura da envolvente é verificada com a chave pública do remetente (impede lixo assinado por outrem) ANTES de
        // olhar para o destinatário: o custo criptográfico é o mesmo exista a conta ou não, para não criar um oráculo de tempo
        // sobre a existência de contas. O resultado só depende de dados do próprio remetente.
        // Formato 2: a expiração assinada está em segundos Unix; o que se guarda é exatamente o que foi assinado.
        var expiresUnix = request.ExpiresUtc?.ToUnixTimeSeconds() ?? 0;
        DateTimeOffset? signedExpiry = request.ExpiresUtc is null ? null : DateTimeOffset.FromUnixTimeSeconds(expiresUnix);
        var envelope = new ShareEnvelope(ShareEnvelopeCodec.CurrentFormat, request.ShareId, ownerAccountId, request.RecipientAccountId, (ShareItemType)request.ItemType,
            request.ItemVersion, request.Enc, request.WrappedItemKey, request.Nonce, request.Payload, request.Signature,
            request.OwnerKeyVersion, request.RecipientKeyVersion, expiresUnix);
        if (!ShareEnvelopeCodec.VerifySignature(envelope, owner.SigningPublicKey)) throw new SharingRejectedException("invalid-share");
        if (recipient is null || recipient.KeyVersion != request.RecipientKeyVersion) return CreateShareOutcome.RecipientUnavailable;

        var share = new StoredShare(request.ShareId, ownerAccountId, request.RecipientAccountId, request.ItemType, request.ItemVersion, ShareEnvelopeCodec.CurrentFormat,
            request.OwnerKeyVersion, request.RecipientKeyVersion, request.Enc, request.WrappedItemKey, request.Nonce, request.Payload, request.Signature, now,
            signedExpiry, StoredShareState.Active, null);
        return await store.CreateShareAsync(share, Limits, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<StoredShare>> ListSentAsync(Guid ownerAccountId, CancellationToken cancellationToken) => store.ListSentAsync(ownerAccountId, time.GetUtcNow(), cancellationToken);
    public Task<IReadOnlyList<StoredShare>> ListReceivedAsync(Guid recipientAccountId, CancellationToken cancellationToken) => store.ListReceivedAsync(recipientAccountId, time.GetUtcNow(), cancellationToken);
    public Task<bool> RevokeAsync(Guid ownerAccountId, Guid shareId, CancellationToken cancellationToken) => store.RevokeAsync(ownerAccountId, shareId, time.GetUtcNow(), cancellationToken);
    public Task<bool> DeclineAsync(Guid recipientAccountId, Guid shareId, CancellationToken cancellationToken) => store.DeclineAsync(recipientAccountId, shareId, cancellationToken);
    public Task<bool> BlockSenderAsync(Guid blockerAccountId, Guid senderAccountId, CancellationToken cancellationToken) =>
        blockerAccountId == Guid.Empty || senderAccountId == Guid.Empty || blockerAccountId == senderAccountId ? Task.FromResult(false) : store.BlockSenderAsync(blockerAccountId, senderAccountId, time.GetUtcNow(), cancellationToken);
    public Task<bool> UnblockSenderAsync(Guid blockerAccountId, Guid senderAccountId, CancellationToken cancellationToken) => store.UnblockSenderAsync(blockerAccountId, senderAccountId, cancellationToken);
    public Task<IReadOnlyList<Guid>> ListBlockedSendersAsync(Guid blockerAccountId, CancellationToken cancellationToken) => store.ListBlockedSendersAsync(blockerAccountId, cancellationToken);
    public Task<int> PurgeExpiredAsync(int maxOwners, CancellationToken cancellationToken) => store.PurgeExpiredAsync(time.GetUtcNow(), maxOwners, cancellationToken);
    public Task<bool> AcceptAsync(Guid recipientAccountId, Guid shareId, CancellationToken cancellationToken) => store.AcceptAsync(recipientAccountId, shareId, time.GetUtcNow(), cancellationToken);

    /// <summary>Bytes assinados pela auto-certificação: identificador da conta, versão e as duas chaves públicas.</summary>
    public static byte[] SelfSignedBytes(Guid accountId, byte[] signingPublicKey, byte[] encapsulationPublicKey, int keyVersion) =>
        [.. "pocketvault-sharing-identity-v1"u8, .. accountId.ToByteArray(), .. BitConverter.GetBytes(keyVersion), .. signingPublicKey, .. encapsulationPublicKey];

    private static bool IsPoint(byte[]? key) => key is { Length: 65 } && key[0] == 0x04 && IsOnCurve(key);

    /// <summary>Confirma que o ponto está na curva P-256 (revisão B3): uma chave inválida só prejudicaria quem partilhasse com ela.</summary>
    private static bool IsOnCurve(byte[] key)
    {
        try
        {
            using var imported = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key[1..33], Y = key[33..65] } });
            return imported.KeySize == 256;
        }
        catch (Exception error) when (error is CryptographicException or PlatformNotSupportedException or ArgumentException) { return false; }
    }

    private static bool VerifySelfSignature(Guid accountId, byte[] signing, byte[] encapsulation, int version, byte[] signature)
    {
        try
        {
            using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = signing[1..33], Y = signing[33..65] } });
            return key.VerifyData(SelfSignedBytes(accountId, signing, encapsulation, version), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException) { return false; }
    }
}

internal static class HpkeLengths { public const int Tag = 16; }

public sealed class SharingRejectedException(string code) : Exception(code);
