// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Accounts;
using PocketVault.Core.Sharing;

namespace PocketVault.Application.Sharing;

/// <summary>Identidade da própria conta como o servidor a devolve (inclui o blob das privadas já cifrado no cliente).</summary>
public sealed record RemoteOwnIdentity(SharingPublicIdentity Identity, byte[]? WrappedPrivate);

public sealed record RemoteSentShare(Guid ShareId, Guid RecipientAccountId, byte ItemType, int ItemVersion, string State,
    DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, DateTimeOffset? RevokedUtc, DateTimeOffset? AcceptedUtc);

public sealed record RemoteReceivedShare(ShareEnvelope Envelope, DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, DateTimeOffset? AcceptedUtc);

public enum CreateShareResult { Created, RecipientUnavailable, SentLimitReached, StorageQuotaExceeded, Conflict }

/// <summary>Transporte da partilha (rotas <c>/api/account/desktop/sharing</c>, bearer da conta com o âmbito de partilha). Sem criptografia: só bytes opacos.</summary>
public interface IDesktopSharingGateway
{
    Task<Guid> GetAccountAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    /// <summary>Cofre que a Web abre para esta conta; <c>null</c> se a conta não tiver cofre na nuvem.</summary>
    Task<Guid?> GetAccountVaultAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task<RemoteOwnIdentity?> GetOwnIdentityAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    /// <summary>Publica uma identidade; <c>false</c> em conflito de versão.</summary>
    Task<bool> PutIdentityAsync(DesktopAccountCredential credential, SharingPublicIdentity identity, byte[] wrappedPrivate, CancellationToken cancellationToken);
    Task<SharingPublicIdentity?> GetContactAsync(DesktopAccountCredential credential, Guid accountId, CancellationToken cancellationToken);
    Task<CreateShareResult> CreateShareAsync(DesktopAccountCredential credential, ShareEnvelope envelope, CancellationToken cancellationToken);
    Task<IReadOnlyList<RemoteSentShare>> ListSentAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task<IReadOnlyList<RemoteReceivedShare>> ListReceivedAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(DesktopAccountCredential credential, Guid shareId, CancellationToken cancellationToken);
    Task<bool> DeclineAsync(DesktopAccountCredential credential, Guid shareId, CancellationToken cancellationToken);
    Task<bool> AcceptAsync(DesktopAccountCredential credential, Guid shareId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ListBlockedAsync(DesktopAccountCredential credential, CancellationToken cancellationToken);
    Task<bool> BlockAsync(DesktopAccountCredential credential, Guid senderAccountId, CancellationToken cancellationToken);
    Task<bool> UnblockAsync(DesktopAccountCredential credential, Guid senderAccountId, CancellationToken cancellationToken);
}

/// <summary>Impressão digital fixada de um contacto verificado fora da aplicação (só impressões digitais, nunca segredos).</summary>
public sealed record ContactPin(string FingerprintHex, int KeyVersion, DateTimeOffset VerifiedUtc);

public interface IContactTrustStore
{
    Task<ContactPin?> GetAsync(Guid ownAccountId, Guid contactAccountId, CancellationToken cancellationToken);
    Task SetAsync(Guid ownAccountId, Guid contactAccountId, ContactPin pin, CancellationToken cancellationToken);
    Task DeleteAsync(Guid ownAccountId, Guid contactAccountId, CancellationToken cancellationToken);
}

public enum ContactTrust { Unverified, Verified, Changed }

public enum SharingIdentityState { Ready, Unrecoverable }

public sealed record ContactInfo(SharingPublicIdentity Identity, ContactTrust Trust, string SafetyNumber);

/// <summary>Campos partilhados de uma credencial (as mesmas chaves JSON da Web, para as duas plataformas se abrirem entre si).</summary>
public sealed record SharedCredential(string? Name, string? Username, string? Password, string? Url, string? Notes);

/// <summary>Chave de embrulho e o cofre de onde foi derivada, obtidos no mesmo acesso à sessão.</summary>
public sealed record SharingWrapKey(Guid VaultId, byte[] Key);

public sealed class SharingException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
