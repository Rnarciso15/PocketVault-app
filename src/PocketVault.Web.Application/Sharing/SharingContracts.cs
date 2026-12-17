// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Sharing;

/// <summary>Chaves públicas de uma conta para a partilha direta (ADR-0100). As privadas nunca chegam ao servidor.</summary>
public sealed record SharingIdentity(Guid AccountId, byte[] SigningPublicKey, byte[] EncapsulationPublicKey, int KeyVersion, byte[] SelfSignature, DateTimeOffset CreatedUtc, byte[]? WrappedPrivate = null);

public enum StoredShareState : byte { Active = 1, Revoked = 2 }

/// <summary>Linha opaca: o servidor guarda a envolvente cifrada e os identificadores, nunca o conteúdo nem a chave de elemento.</summary>
public sealed record StoredShare(
    Guid ShareId, Guid OwnerAccountId, Guid RecipientAccountId, byte ItemType, int ItemVersion, byte Format,
    int OwnerKeyVersion, int RecipientKeyVersion, byte[] Enc, byte[] WrappedItemKey, byte[] Nonce, byte[] Payload, byte[] Signature,
    DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, StoredShareState State, DateTimeOffset? RevokedUtc, DateTimeOffset? AcceptedUtc = null);

public enum CreateShareOutcome { Created, RecipientUnavailable, SentLimitReached, ReceivedLimitReached, Conflict, StorageQuotaExceeded }

public enum RegisterIdentityOutcome { Registered, Conflict, Unavailable }

public sealed record SharingLimits(int MaxActiveSent, int MaxActiveReceived, int MaxPayloadBytes, long AccountQuotaBytes, int MaxPendingPerPair = 3);

/// <summary>
/// Contabilização das partilhas na quota de armazenamento do <b>remetente</b> (ADR-0100 §9). Cada linha ocupa o payload
/// cifrado, os campos fixos da envolvente e uma estimativa de metadados; uma partilha revogada mantém só o resíduo (o
/// payload é substituído por zeros), e uma partilha expirada continua a contar até ser purgada. Usa a mesma conta e o mesmo
/// contador global dos registos e documentos, por isso a partilha não contorna a quota.
/// </summary>
public static class ShareStorage
{
    /// <summary>enc (65) + chave embrulhada (48) + nonce (12) + assinatura (64).</summary>
    public const int FixedEnvelopeBytes = 65 + 48 + 12 + 64;
    /// <summary>Estimativa de identificadores, datas e índices por linha.</summary>
    public const int RowMetadataBytes = 256;
    /// <summary>Tamanho a que o payload é reduzido na revogação (mínimo aceite pela restrição de esquema).</summary>
    public const int RevokedPayloadBytes = 16;

    public static long RowBytes(long payloadBytes) => payloadBytes + FixedEnvelopeBytes + RowMetadataBytes;
    public static long RevokedRowBytes => RowBytes(RevokedPayloadBytes);

    /// <summary>Fragmento SQL equivalente a <see cref="RowBytes"/> sobre as colunas de <c>account_shares</c>.</summary>
    public const string RowBytesSql = "(CONVERT(bigint,DATALENGTH(payload))+DATALENGTH(enc)+DATALENGTH(wrapped_item_key)+DATALENGTH(nonce)+DATALENGTH(signature)+256)";
}

public interface ISharingStore
{
    /// <summary>Regista a identidade da conta; só aceita a primeira (versão 1) ou uma versão estritamente superior.</summary>
    Task<RegisterIdentityOutcome> RegisterIdentityAsync(SharingIdentity identity, CancellationToken cancellationToken);
    /// <summary>Identidade de uma conta ativa com email confirmado; <c>null</c> se não existir ou não estiver disponível (sem distinguir).</summary>
    Task<SharingIdentity?> FindIdentityAsync(Guid accountId, CancellationToken cancellationToken);
    /// <summary>Só a própria conta: inclui o blob das chaves privadas já cifrado no cliente (nunca devolvido a outras contas).</summary>
    Task<SharingIdentity?> FindOwnIdentityAsync(Guid accountId, CancellationToken cancellationToken);
    Task<CreateShareOutcome> CreateShareAsync(StoredShare share, SharingLimits limits, CancellationToken cancellationToken);
    Task<IReadOnlyList<StoredShare>> ListSentAsync(Guid ownerAccountId, DateTimeOffset now, CancellationToken cancellationToken);
    Task<IReadOnlyList<StoredShare>> ListReceivedAsync(Guid recipientAccountId, DateTimeOffset now, CancellationToken cancellationToken);
    /// <summary>Só o titular revoga; <c>false</c> se a partilha não existir, for de outra conta ou já estiver revogada (sem distinguir).</summary>
    Task<bool> RevokeAsync(Guid ownerAccountId, Guid shareId, DateTimeOffset now, CancellationToken cancellationToken);
    /// <summary>O destinatário abandona uma partilha recebida (apaga a linha); sem distinguir inexistente de alheia.</summary>
    Task<bool> DeclineAsync(Guid recipientAccountId, Guid shareId, CancellationToken cancellationToken);
    /// <summary>O destinatário aceita uma partilha ativa e não expirada (idempotente); sem distinguir inexistente, alheia, revogada ou expirada.</summary>
    Task<bool> AcceptAsync(Guid recipientAccountId, Guid shareId, DateTimeOffset now, CancellationToken cancellationToken);
    /// <summary>O destinatário bloqueia um remetente: novas partilhas são recusadas (resposta neutra) e as pendentes dele são apagadas, libertando a quota do remetente. Idempotente.</summary>
    Task<bool> BlockSenderAsync(Guid blockerAccountId, Guid senderAccountId, DateTimeOffset now, CancellationToken cancellationToken);
    Task<bool> UnblockSenderAsync(Guid blockerAccountId, Guid senderAccountId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ListBlockedSendersAsync(Guid blockerAccountId, CancellationToken cancellationToken);
    /// <summary>Purga as partilhas expiradas de até <paramref name="maxOwners"/> remetentes, uma transação por remetente, libertando a quota de forma atómica. Devolve as linhas apagadas.</summary>
    Task<int> PurgeExpiredAsync(DateTimeOffset now, int maxOwners, CancellationToken cancellationToken);
}
