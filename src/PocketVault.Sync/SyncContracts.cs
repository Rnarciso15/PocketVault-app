// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Sync;

/// <summary>O tipo de registo, no vocabulário fechado da rota.</summary>
public enum SyncRecordType
{
    Entry = 1,
    Note = 2,
    Document = 3
}

/// <summary>O maior envelope aceite para cada tipo pelo contrato HTTP.</summary>
public static class SyncEnvelopeLimits
{
    public const int EntryBytes = 1024 * 1024 + 128;
    public const int NoteBytes = 512 * 1024 + 128;
    public const int DocumentBytes = 64 * 1024 + 128;

    public static int For(SyncRecordType type) => type switch
    {
        SyncRecordType.Entry => EntryBytes,
        SyncRecordType.Note => NoteBytes,
        SyncRecordType.Document => DocumentBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}

/// <summary>Um envelope cifrado ativo devolvido pelo servidor; nunca contém plaintext.</summary>
public sealed record SyncRecord(Guid RecordId, long Revision, byte[] Envelope);

/// <summary>Resultado de uma mutação: aplicada uma vez, ou recusada por concorrência/idempotência.</summary>
public enum SyncWriteOutcome
{
    Applied = 1,
    Conflict = 2
}

/// <summary>
/// Uma posição na história de um cofre, como o servidor a descreve.
/// </summary>
/// <remarks>
/// Carrega identidade, revisão e se foi eliminação — nunca ciphertext. Um tombstone aparece aqui e
/// em mais lado nenhum, que é como um cliente que esteve offline descobre uma eliminação.
/// </remarks>
public sealed record SyncChange(long StoreVersion, SyncRecordType RecordType, Guid RecordId, long Revision,
    bool IsDeleted, byte[]? Envelope = null);

/// <summary>
/// Uma página da história, com a posição atual do cofre.
/// </summary>
/// <remarks>
/// O cliente terminou de reconciliar quando <see cref="StoreVersion"/> é igual ao da última
/// alteração recebida, ou quando não vêm alterações nenhumas.
/// </remarks>
public sealed record SyncChangePage(long StoreVersion, IReadOnlyList<SyncChange> Changes)
{
    /// <summary>A posição a pedir a seguir: a última recebida, ou a que já se tinha.</summary>
    public long NextCursor(long current) => Changes.Count == 0 ? current : Changes[^1].StoreVersion;

    /// <summary>Verdadeiro enquanto houver história por ler depois de <paramref name="cursor"/>.</summary>
    public bool HasMore(long cursor) => NextCursor(cursor) < StoreVersion;
}

/// <summary>
/// O servidor respondeu, mas não de uma forma que este cliente aceite.
/// </summary>
/// <remarks>
/// A mensagem é genérica de propósito. Não carrega corpo da resposta, caminho, identificador nem
/// conteúdo de exceção: <c>AGENTS.md</c> proíbe-os em erros, e aqui não acrescentariam nada que o
/// utilizador possa usar.
/// </remarks>
public sealed class SyncTransportException(string message) : Exception(message);
