// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

/// <summary>Sessões de conta e a pertença ao cofre.</summary>
public interface IAuthStore
{
    Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(false);
    Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken cancellationToken);
    Task<(string Token, AuthSession Session)?> CreateLegacySessionAsync(Guid accountId, CancellationToken cancellationToken) =>
        Task.FromResult<(string Token, AuthSession Session)?>(null);
    Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken);
    Task RevokeSessionAsync(string token, CancellationToken cancellationToken);
    Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken cancellationToken);
    Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken);
    Task<bool> HasAnyOwnerAccessAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>O cofre de que a conta é dona: o preferido se for um deles, senão o de menor identificador; <c>null</c> sem cofre.</summary>
    Task<Guid?> FindOwnedVaultIdAsync(Guid accountId, Guid preferredVaultId, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
}

public static class AuthSessionPolicy
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
}

/// <summary>Credenciais revogáveis das instalações Desktop, sempre ligadas a um só cofre.</summary>
public interface IDesktopClientStore
{
    /// <exception cref="DesktopClientLimitReachedException">A conta já tem o máximo de clientes Desktop ativos.</exception>
    Task<(string Token, DesktopClientSession Session)?> CreateAsync(Guid accountId, Guid vaultId, Guid clientId,
        string displayName, CancellationToken cancellationToken, Guid? accountDeviceId = null);
    Task<DesktopClientSession?> ResolveAsync(string token, CancellationToken cancellationToken);
    Task<IReadOnlyList<DesktopClientSummary>> ListAsync(Guid accountId, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(Guid accountId, Guid clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Retira um cliente com o token de dispositivo da mesma conta (limpeza do registo deixado a meio pelo Desktop, M4). O cliente
    /// tem de pertencer à conta E ao dispositivo do token; qualquer outro caso devolve <c>false</c>. Por omissão recusa (fail-closed).
    /// </summary>
    Task<bool> RevokeForDeviceAsync(Guid accountId, Guid accountDeviceId, Guid clientId, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

/// <summary>Credencial própria de conta/dispositivo, sem VaultId e sem autorização de sync.</summary>
public interface IDesktopAccountAuthStore
{
    Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request, byte[] codeHash, TimeSpan lifetime,
        CancellationToken cancellationToken);
    Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId, string redirectUri,
        string state, string challenge, Guid deviceId, byte[] tokenHash, TimeSpan lifetime, CancellationToken cancellationToken, string scope);
    Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken);
    Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken);
}

public sealed class DesktopClientLimitReachedException : Exception
{
    public DesktopClientLimitReachedException() : base("The account reached its maximum number of active Desktop clients.") { }
}

public static class DesktopClientPolicy
{
    public static readonly TimeSpan CredentialLifetime = TimeSpan.FromDays(90);
    public const int MaximumDisplayNameLength = 128;
}

public static class EncryptedVaultRecordLimits
{
    /// <summary>O maior de todos, e o que a base aceita em qualquer tipo: uma entrada.</summary>
    public const int MaximumEnvelopeBytes = 1024 * 1024 + 128;

    /// <summary>ADR-0029: uma nota tem no máximo 256 KiB de texto, e com o enchimento do envelope cabem 512 KiB.</summary>
    public const int MaximumNoteEnvelopeBytes = 512 * 1024 + 128;

    /// <summary>Metadados de um documento: nome, tipo, hashes e até 256 ligações a entradas. O conteúdo não passa por aqui.</summary>
    public const int MaximumDocumentMetadataEnvelopeBytes = 64 * 1024 + 128;

    /// <summary>O limite de cada tipo, para que um tipo pequeno não use o espaço de um grande.</summary>
    public static int For(EncryptedVaultRecordType type) => type switch
    {
        EncryptedVaultRecordType.VaultEntry => MaximumEnvelopeBytes,
        EncryptedVaultRecordType.VaultNote => MaximumNoteEnvelopeBytes,
        EncryptedVaultRecordType.VaultDocument => MaximumDocumentMetadataEnvelopeBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}

/// <summary>Os registos cifrados do cofre no servidor, com controlo de concorrência por revisão.</summary>
public interface IEncryptedVaultRecordStore
{
    Task<EncryptedVaultRecord?> GetAsync(Guid vaultId, EncryptedVaultRecordType type, Guid recordId, CancellationToken ct);
    Task<bool> CursorExistsAsync(Guid vaultId, EncryptedVaultRecordType type, Guid recordId, CancellationToken ct);
    Task<EncryptedVaultRecordPage> ListPageAsync(Guid vaultId, EncryptedVaultRecordType type, Guid? afterRecordId, int limit, CancellationToken ct);
    Task<EncryptedVaultRecordMutationResult> CreateAsync(Guid accountId, Guid vaultId, EncryptedVaultRecordType type, Guid recordId, long revision,
        byte[] envelope, long quotaBytes, CancellationToken ct);
    Task<EncryptedVaultRecordMutationResult> CreateDocumentAsync(Guid accountId, Guid vaultId, Guid recordId, long revision,
        byte[] envelope, long quotaBytes, Guid contentId, CancellationToken ct) =>
        CreateAsync(accountId, vaultId, EncryptedVaultRecordType.VaultDocument, recordId, revision, envelope, quotaBytes, ct);
    Task<EncryptedVaultRecordMutationResult> UpdateAsync(Guid accountId, Guid v, EncryptedVaultRecordType t, Guid id, long expected, long revision,
        byte[] e, long quotaBytes, CancellationToken ct);
    Task<EncryptedVaultRecordMutationResult> UpdateDocumentAsync(Guid accountId, Guid vaultId, Guid recordId, long expected, long revision,
        byte[] envelope, long quotaBytes, Guid? previousContentId, Guid contentId, CancellationToken ct) =>
        UpdateAsync(accountId, vaultId, EncryptedVaultRecordType.VaultDocument, recordId, expected, revision, envelope, quotaBytes, ct);
    Task<bool> DeleteAsync(Guid v, EncryptedVaultRecordType t, Guid id, long expected, long tombstoneRevision, CancellationToken ct);
    Task<bool> DeleteDocumentAsync(Guid vaultId, Guid recordId, long expected, long tombstoneRevision, Guid? contentId, CancellationToken ct) =>
        DeleteAsync(vaultId, EncryptedVaultRecordType.VaultDocument, recordId, expected, tombstoneRevision, ct);
    /// <exception cref="VaultChangeHistoryExpiredException">O cursor é anterior ao horizonte do feed: o cliente tem de ressincronizar por snapshot.</exception>
    Task<(long StoreVersion, IReadOnlyList<VaultChange> Changes)> ReadChangesAsync(Guid vaultId, long since, int limit, CancellationToken ct);
    /// <summary>Retenção do feed (R4-A1): remove tombstones expirados. Devolve as linhas removidas.</summary>
    Task<int> PurgeExpiredTombstonesAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken ct) => Task.FromResult(0);
    Task<VaultSyncSnapshot> CreateSnapshotAsync(Guid vaultId, DateTimeOffset expiresUtc, CancellationToken ct);
    Task<VaultSyncSnapshotPage?> ReadSnapshotAsync(Guid snapshotId, Guid vaultId, int offset, int limit, CancellationToken ct);
}

public enum EncryptedVaultRecordMutationResult
{
    Applied,
    Conflict,
    QuotaExceeded
}

/// <summary>Uma página ordenada de registos vivos e a posição para continuar, quando existir.</summary>
public sealed record EncryptedVaultRecordPage(IReadOnlyList<EncryptedVaultRecord> Records, Guid? NextAfter);

/// <summary>Cria e atualiza o esquema da base de contas, só para a frente e de forma idempotente.</summary>
public interface IAuthSchemaMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken = default);
}

/// <summary>O histórico do feed de alterações já não cobre o cursor pedido (retenção de tombstones).</summary>
public sealed class VaultChangeHistoryExpiredException : Exception
{
    public VaultChangeHistoryExpiredException() : base("The change history no longer covers the requested cursor.") { }
}
