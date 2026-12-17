// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

/// <summary>Tipos de registo partilhados pelo armazenamento local e pelo protocolo de sync.</summary>
public enum VaultRecordType : byte
{
    Entry = 1,
    Note = 2,
    Document = 3
}

/// <summary>A operação local que a futura outbox enviará ao servidor.</summary>
public enum SyncOperationKind : byte
{
    Create = 1,
    Update = 2,
    Delete = 3
}

/// <summary>Estado operacional de uma intenção, sem interpretar o envelope cifrado.</summary>
public enum SyncOutboxState : byte
{
    Pending = 1,
    Applied = 2,
    Conflict = 3
}

/// <summary>
/// Uma intenção durável de sync. O envelope é sempre ciphertext; <c>null</c> identifica um delete.
/// </summary>
public sealed record SyncOutboxItem(
    Guid OperationId,
    VaultRecordType RecordType,
    SyncOperationKind OperationKind,
    Guid RecordId,
    long? ExpectedRevision,
    long Revision,
    byte[]? Envelope,
    Guid IdempotencyKey,
    DateTimeOffset CreatedUtc,
    SyncOutboxState State = SyncOutboxState.Pending);

/// <summary>Descrição não sensível de uma escolha local que entrou em conflito.</summary>
/// <remarks>Não inclui envelope, revisão, idempotência nem qualquer conteúdo do cofre.</remarks>
public sealed record SyncConflict(Guid OperationId, VaultRecordType RecordType, SyncOperationKind OperationKind);

/// <summary>A posição durável do cliente na história do servidor.</summary>
public sealed record SyncCursor(long StoreVersion);

/// <summary>Eliminação remota aplicada localmente, sem conteúdo nem plaintext.</summary>
public sealed record SyncTombstone(VaultRecordType RecordType, Guid RecordId, long Revision);

/// <summary>O último estado remoto de um registo dentro de uma página já validada.</summary>
/// <remarks>
/// O envelope é sempre ciphertext e só existe para um registo ativo. Uma eliminação transporta
/// a identidade e a revisão, mas nunca o ciphertext que deixou de existir no Server.
/// </remarks>
public sealed record SyncRemoteMutation(VaultRecordType RecordType, Guid RecordId, long Revision,
    byte[]? Envelope, bool IsDeleted);

/// <summary>Alterações remotas coalescidas e a posição que só pode avançar com todas elas.</summary>
public sealed record SyncRemoteApplyBatch(long Cursor, IReadOnlyList<SyncRemoteMutation> Mutations);

/// <summary>Uma vista remota imutável e temporária, sem plaintext.</summary>
public sealed record SyncSnapshot(Guid SnapshotId, long StoreVersion, DateTimeOffset ExpiresUtc);

/// <summary>Descrição paginada de uma recuperação consistente, sem plaintext.</summary>
public sealed record SyncSnapshotPage(long StoreVersion, Guid SnapshotId,
    IReadOnlyList<SyncRemoteMutation> Mutations, bool HasMore);

/// <summary>A vista completa e as alterações posteriores, ainda sem efeitos no armazenamento local.</summary>
public sealed record SyncSnapshotRecovery(Guid SnapshotId, long SnapshotStoreVersion,
    IReadOnlyList<SyncRemoteMutation> SnapshotMutations, IReadOnlyList<SyncRemoteApplyBatch> SubsequentBatches);

/// <summary>Dados remotos inconsistentes, recusados antes de qualquer escrita local.</summary>
public sealed class SyncRecoveryDataException : Exception
{
    public SyncRecoveryDataException() : base("The sync recovery data is inconsistent.") { }
}

/// <summary>Fonte remota de uma página coerente, sem dependência de HTTP na aplicação.</summary>
public interface ISyncRemoteBatchSource
{
    Task<SyncRemoteApplyBatch> ReadAsync(Guid vaultId, long cursor, CancellationToken cancellationToken = default);
}

/// <summary>Cria e lê uma recuperação consistente sem expor HTTP à aplicação.</summary>
public interface ISyncSnapshotSource
{
    Task<SyncSnapshot> CreateAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<SyncSnapshotPage> ReadPageAsync(Guid vaultId, SyncSnapshot snapshot, int offset,
        CancellationToken cancellationToken = default);
}

/// <summary>Envia as intenções duráveis de um cofre sem expor detalhes de transporte.</summary>
public interface ISyncOutboxDispatcher
{
    Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId, IReadOnlyDictionary<Guid, Guid> documentContentIds,
        CancellationToken cancellationToken = default) => DispatchAsync(vaultId, cancellationToken);
}

/// <summary>Resultado não sensível de uma passagem da outbox.</summary>
public sealed record SyncOutboxDispatchResult(int Applied, int Conflicts);

/// <summary>O remoto tocou num registo que ainda tem uma alteração local por resolver.</summary>
public sealed class SyncLocalConflictException : Exception
{
    public SyncLocalConflictException() : base("A alteração remota entra em conflito com trabalho local pendente.") { }
}
