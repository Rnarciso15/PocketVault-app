// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

public enum AccountStatus : short { Active = 1, Disabled = 2 }
public enum VaultRole : short { Owner = 1, Member = 2 }
public enum EncryptedVaultRecordType : short { VaultEntry = 1, VaultNote = 2, VaultDocument = 3 }

public sealed record AuthSession(Guid AccountId, DateTimeOffset ExpiresUtc, DateTimeOffset? CreatedUtc = null);
public sealed record DesktopClientSession(Guid ClientId, Guid AccountId, Guid VaultId, DateTimeOffset ExpiresUtc);
public sealed record DesktopClientSummary(Guid ClientId, Guid VaultId, string DisplayName, DateTimeOffset CreatedUtc,
    DateTimeOffset ExpiresUtc, DateTimeOffset? RevokedUtc);
/// <summary>
/// A row of the encrypted record store. <paramref name="Envelope"/> is null exactly when the
/// record is a tombstone: a deleted record keeps its identity and revision, never its ciphertext
/// (ADR-0030). Reads that serve clients filter tombstones out, so they never observe the null.
/// </summary>
public sealed record EncryptedVaultRecord(Guid VaultId, EncryptedVaultRecordType RecordType, Guid RecordId, long Revision, byte[]? Envelope, bool IsDeleted, DateTimeOffset UpdatedUtc);

/// <summary>Uma posição imutável na história de um cofre: alterações ativas trazem o seu envelope, tombstones trazem <c>null</c>.</summary>
public sealed record VaultChange(long StoreVersion, EncryptedVaultRecordType RecordType, Guid RecordId, long Revision,
    bool IsDeleted, byte[]? Envelope);
public sealed record VaultSyncSnapshot(Guid SnapshotId, Guid VaultId, long StoreVersion, DateTimeOffset ExpiresUtc);
public sealed record VaultSyncSnapshotPage(VaultSyncSnapshot Snapshot, IReadOnlyList<EncryptedVaultRecord> Records, bool HasMore);
