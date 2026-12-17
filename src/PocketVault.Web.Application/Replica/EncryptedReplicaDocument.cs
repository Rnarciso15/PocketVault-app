// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Replica;

/// <summary>
/// A representação cifrada da réplica que o navegador recebe e que o importador de recuperação
/// escreve em ficheiro. Sem HTTP: o mesmo documento serve a rota e o ficheiro.
/// </summary>
public static class EncryptedReplicaDocument
{
    public static EncryptedVaultHeaderResponse ToResponse(EncryptedVaultHeader header) => new(
        header.FormatVersion,
        header.SchemaVersion,
        ToBase64Url(header.VaultId),
        header.KdfAlgorithm,
        header.KdfMemoryKiB,
        header.KdfIterations,
        header.KdfParallelism,
        ToBase64Url(header.Salt),
        ToBase64Url(header.VaultKeyId),
        ToBase64Url(header.WrappedVaultKey));

    public static EncryptedVaultEntryResponse ToResponse(EncryptedVaultEntry entry) => new(
        ToBase64Url(entry.EntryId),
        ToBase64Url(entry.Envelope));

    public static EncryptedVaultNoteResponse ToResponse(EncryptedVaultNote note) => new(
        ToBase64Url(note.NoteId),
        ToBase64Url(note.Envelope));

    public static object ToSnapshotResponse(EncryptedVaultReplicaSnapshot snapshot) => snapshot.Version switch
    {
        1 => new EncryptedVaultReplicaV1Response(
            1,
            ToResponse(snapshot.Header),
            snapshot.Entries.Select(ToResponse).ToArray()),
        2 => new EncryptedVaultReplicaV2Response(
            2,
            ToResponse(snapshot.Header),
            snapshot.Entries.Select(ToResponse).ToArray(),
            snapshot.Notes.Select(ToResponse).ToArray()),
        _ => throw new EncryptedVaultReplicaUnavailableException(),
    };

    // PVLT/PVHC encode GUIDs in big-endian network order. The browser receives those
    // bytes directly and compares them against the authenticated envelope context.
    private static string ToBase64Url(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return ToBase64Url(bytes);
    }

    private static string ToBase64Url(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');
}

public sealed record EncryptedVaultHeaderResponse(
    byte FormatVersion,
    uint SchemaVersion,
    string VaultId,
    byte KdfAlgorithm,
    int KdfMemoryKiB,
    int KdfIterations,
    int KdfParallelism,
    string Salt,
    string VaultKeyId,
    string WrappedVaultKey);

public sealed record EncryptedVaultEntryResponse(string EntryId, string Envelope);
public sealed record EncryptedVaultNoteResponse(string NoteId, string Envelope);
public sealed record EncryptedVaultReplicaV1Response(
    int Version,
    EncryptedVaultHeaderResponse Header,
    IReadOnlyList<EncryptedVaultEntryResponse> Entries);
public sealed record EncryptedVaultReplicaV2Response(
    int Version,
    EncryptedVaultHeaderResponse Header,
    IReadOnlyList<EncryptedVaultEntryResponse> Entries,
    IReadOnlyList<EncryptedVaultNoteResponse> Notes);
