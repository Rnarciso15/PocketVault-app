// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Documents;

/// <summary>Limites do cofre de documentos (política, não formato).</summary>
public static class DocumentPolicy
{
    /// <summary>Tamanho do bloco em claro: 1 MiB, pela medição de escrita sequencial contra 4 KiB na pen.</summary>
    public const int ChunkSize = 1024 * 1024;

    /// <summary>Acima disto a importação deixa de ser instantânea e a interface avisa.</summary>
    public const long WarnAboveBytes = 25L * 1024 * 1024;

    /// <summary>O maior documento aceite na V1; limite de experiência, não do formato.</summary>
    public const long MaximumBytes = 250L * 1024 * 1024;

    /// <summary>
    /// Versão de esquema no contexto autenticado dos envelopes de um `.pvdoc`.
    /// </summary>
    /// <remarks>
    /// É do formato do documento, não do esquema da base de dados: o contexto é autenticado e
    /// tem de ser o mesmo para sempre, ou os documentos já escritos deixam de abrir. Só sobe se
    /// a estrutura do `.pvdoc` mudar.
    /// </remarks>
    public const uint ContentSchemaVersion = 1;

    public static int ChunkCountFor(long plaintextBytes) =>
        plaintextBytes <= 0 ? 0 : checked((int)((plaintextBytes + ChunkSize - 1) / ChunkSize));
}

/// <summary>O cabeçalho de um `.pvdoc`, cifrado com a chave do cofre (guarda o salt da chave do conteúdo).</summary>
public sealed record DocumentContentHeader(
    Guid DocumentId,
    Guid ContentId,
    int TotalChunks,
    int ChunkSize,
    long TotalPlaintextBytes,
    byte[] PlaintextSha256,
    byte[] ContentKeySalt);

/// <summary>O ficheiro não é um `.pvdoc`, ou não é um que esta versão saiba ler.</summary>
public sealed class DocumentFormatException : Exception
{
    public DocumentFormatException(string message) : base(message) { }
}

/// <summary>Quem é este documento, para efeitos de derivação e autenticação.</summary>
/// <remarks>
/// O `documentId` é estável; o `contentId` é sorteado de novo em cada escrita, pelo que versões
/// diferentes nunca partilham chave nem dados autenticados (impede trocar o conteúdo por uma versão anterior).
/// </remarks>
public sealed record VaultDocumentIdentity(Guid VaultId, Guid DocumentId, Guid ContentId, uint SchemaVersion)
{
    /// <summary>
    /// A identidade de um conteúdo novo; o único sítio onde nasce um `contentId`.
    /// </summary>
    /// <remarks>
    /// A chave do conteúdo deriva do `contentId` e de um salt também novo: duas escritas nunca
    /// cifram sob a mesma chave, o que sustenta o uso de nonce aleatório.
    /// </remarks>
    public static VaultDocumentIdentity ForNewContent(Guid vaultId, Guid documentId, uint schemaVersion)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("O cofre tem de estar identificado.", nameof(vaultId));
        if (documentId == Guid.Empty) throw new ArgumentException("O documento tem de estar identificado.", nameof(documentId));
        return new VaultDocumentIdentity(vaultId, documentId, NewContentId(), schemaVersion);
    }

    /// <summary>Um identificador de conteúdo: 128 bits inteiros do CSPRNG (sem bits de versão/variante de <c>Guid.NewGuid</c>).</summary>
    public static Guid NewContentId() => new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
}

/// <summary>Um conteúdo tal como ficou no dispositivo.</summary>
public sealed record StoredDocumentContent(Guid DocumentId, Guid ContentId, DocumentContentHeader Header, long CiphertextBytes);

/// <summary>
/// A lista completa dos conteúdos que os metadados referenciam, num instante.
/// </summary>
/// <remarks>
/// Tipo próprio porque uma lista incompleta faria o varrimento apagar documentos bons: só se
/// constrói depois de uma leitura completa e bem sucedida dos metadados. Perante erro, não se varre.
/// </remarks>
public sealed class DocumentReferenceSnapshot
{
    private readonly HashSet<Guid> _contentIds;

    private DocumentReferenceSnapshot(HashSet<Guid> contentIds) => _contentIds = contentIds;

    public int Count => _contentIds.Count;

    public bool Contains(Guid contentId) => _contentIds.Contains(contentId);

    /// <summary>Só a partir de uma leitura completa e bem sucedida dos metadados.</summary>
    public static DocumentReferenceSnapshot FromCompleteListing(IEnumerable<Guid> contentIds)
    {
        ArgumentNullException.ThrowIfNull(contentIds);
        return new DocumentReferenceSnapshot([.. contentIds]);
    }
}

/// <summary>O que o varrimento encontrou e o que fez.</summary>
/// <remarks>
/// As falhas são devolvidas em vez de lançadas (um ficheiro bloqueado não impede o desbloqueio).
/// Só `.pvdoc` órfãos: o varrimento não toca em `.partial`.
/// </remarks>
public sealed record DocumentSweepReport(
    IReadOnlyList<Guid> RemovedOrphans,
    IReadOnlyList<string> Failures)
{
    public static readonly DocumentSweepReport Empty = new([], []);
    public bool RemovedAnything => RemovedOrphans.Count > 0;
}
