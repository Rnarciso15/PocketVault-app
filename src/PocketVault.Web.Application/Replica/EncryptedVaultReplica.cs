// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Replica;

/// <summary>
/// The complete, encrypted-only Web projection. Version 1 contains entries only;
/// version 2 adds encrypted note envelopes. It deliberately excludes revisions,
/// documents, security metadata and every plaintext field.
/// </summary>
public sealed record EncryptedVaultReplicaSnapshot(
    int Version,
    EncryptedVaultHeader Header,
    IReadOnlyList<EncryptedVaultEntry> Entries,
    IReadOnlyList<EncryptedVaultNote> Notes)
{
    /// <summary>When the replica file was last written. It is metadata about the file, not part of the
    /// encrypted projection, and travels as the Last-Modified header rather than in the body.</summary>
    public DateTimeOffset? LastModifiedUtc { get; init; }

    public EncryptedVaultReplicaSnapshot(
        EncryptedVaultHeader header,
        IReadOnlyList<EncryptedVaultEntry> entries)
        : this(1, header, entries, [])
    {
    }
}

public sealed record EncryptedVaultHeader(
    byte FormatVersion,
    uint SchemaVersion,
    Guid VaultId,
    byte KdfAlgorithm,
    int KdfMemoryKiB,
    int KdfIterations,
    int KdfParallelism,
    byte[] Salt,
    Guid VaultKeyId,
    byte[] WrappedVaultKey);

public sealed record EncryptedVaultEntry(Guid EntryId, byte[] Envelope);

/// <summary>
/// The read-only Web projection deliberately carries no SQLite revision. A note's
/// identity is authenticated inside its existing envelope and revision is neither
/// necessary nor sufficient for future synchronization.
/// </summary>
public sealed record EncryptedVaultNote(Guid NoteId, byte[] Envelope);

/// <summary>
/// Read-only boundary for a separately provisioned encrypted replica. This is not a
/// vault repository and has no mutation, key, password or plaintext operations.
/// </summary>
public interface IEncryptedVaultSnapshotReader
{
    Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(
        Guid vaultId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// O cofre tem mais envelopes vivos do que a réplica de leitura única admite (a resposta é construída inteira em memória).
/// O cliente deve usar o snapshot paginado e o feed de alterações, que têm memória limitada por página.
/// </summary>
public sealed class EncryptedVaultReplicaTooLargeException : Exception
{
    public EncryptedVaultReplicaTooLargeException(EncryptedVaultHeader? header = null)
        : base("The encrypted vault replica exceeds the single-response limit.")
    {
        Header = header;
    }

    /// <summary>
    /// O cabeçalho cifrado do cofre (o mesmo que a réplica devolve; sem segredos). O cliente que passa ao snapshot paginado
    /// precisa dele para abrir o cofre, e não existe rota de cabeçalho para a sessão Web (I3).
    /// </summary>
    public EncryptedVaultHeader? Header { get; }
}

public sealed class EncryptedVaultReplicaUnavailableException : Exception
{
    public EncryptedVaultReplicaUnavailableException()
        : base("The encrypted vault replica is unavailable.")
    {
    }
}
