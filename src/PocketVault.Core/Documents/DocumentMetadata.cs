// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Documents;

/// <summary>
/// O que se sabe sobre um documento sem abrir o ficheiro dele.
/// </summary>
/// <remarks>
/// Vive cifrado num envelope <c>VaultDocumentMetadata</c>; em claro ficam só o `documentId` (chave
/// primária) e a revisão (concorrência otimista). A lista de ligações a entradas está no envelope
/// de propósito: uma tabela de junção em claro exporia o grafo documento-entrada sem decifrar nada.
/// </remarks>
public sealed record DocumentMetadata(
    Guid DocumentId,
    Guid ContentId,
    string FileName,
    string? Description,
    string MediaType,
    long SizeBytes,
    byte[] ContentSha256,
    int TotalChunks,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    IReadOnlyList<Guid> LinkedEntryIds,
    long Revision = 0,
    long CiphertextBytes = 0)
{
    public IReadOnlyList<Guid> Links => LinkedEntryIds ?? [];

    /// <summary>O tamanho do `.pvdoc` no dispositivo é conhecido (zero = «não sei», para documentos anteriores ao campo).</summary>
    /// <remarks>Permite detetar ficheiros truncados sem decifrar; não substitui a autenticação.</remarks>
    public bool HasKnownCiphertextSize => CiphertextBytes > 0;

    public void Validate()
    {
        if (DocumentId == Guid.Empty) throw new DocumentMetadataException("O documento tem de estar identificado.");
        if (ContentId == Guid.Empty) throw new DocumentMetadataException("O conteúdo tem de estar identificado.");
        if (string.IsNullOrWhiteSpace(FileName) || FileName.Length > DocumentMetadataLimits.FileName)
            throw new DocumentMetadataException("O nome do ficheiro é inválido.");

        // Não toca no disco (os ficheiros usam o `contentId`), mas chegaria à interface e às exportações.
        if (FileName.Contains('/') || FileName.Contains('\\') || FileName.Contains(':'))
            throw new DocumentMetadataException("O nome do ficheiro não pode conter caminhos.");
        if (Description is { Length: > DocumentMetadataLimits.Description })
            throw new DocumentMetadataException("A descrição é demasiado longa.");
        if (string.IsNullOrWhiteSpace(MediaType) || MediaType.Length > DocumentMetadataLimits.MediaType)
            throw new DocumentMetadataException("O tipo de conteúdo é inválido.");
        if (SizeBytes < 0 || SizeBytes > DocumentPolicy.MaximumBytes)
            throw new DocumentMetadataException("O tamanho do documento está fora dos limites.");
        if (ContentSha256 is not { Length: 32 })
            throw new DocumentMetadataException("O resumo do conteúdo é inválido.");
        if (TotalChunks != DocumentPolicy.ChunkCountFor(SizeBytes))
            throw new DocumentMetadataException("O número de blocos não corresponde ao tamanho.");
        if (Links.Count > DocumentMetadataLimits.Links)
            throw new DocumentMetadataException("O documento tem ligações a mais.");
        if (Links.Any(id => id == Guid.Empty))
            throw new DocumentMetadataException("Uma ligação não identifica nenhuma entrada.");
        if (Links.Distinct().Count() != Links.Count)
            throw new DocumentMetadataException("A mesma entrada aparece duas vezes nas ligações.");
    }
}

public static class DocumentMetadataLimits
{
    public const int FileName = 260;
    public const int Description = 4096;
    public const int MediaType = 255;
    public const int Links = 256;
}

/// <summary>Os metadados de um documento não são utilizáveis como estão.</summary>
public sealed class DocumentMetadataException : Exception
{
    public DocumentMetadataException(string message) : base(message) { }
}

/// <summary>
/// O conteúdo a que uma linha de metadados aponta não existe.
/// </summary>
/// <remarks>Um ficheiro desaparecido <b>não é um documento vazio</b>: nunca se devolvem zero bytes em seu lugar.</remarks>
public sealed class DocumentInconsistencyException : Exception
{
    public DocumentInconsistencyException(Guid documentId, Guid contentId, string message) : base(message)
    {
        DocumentId = documentId;
        ContentId = contentId;
    }

    public Guid DocumentId { get; }
    public Guid ContentId { get; }
}

/// <summary>
/// O grafo N:N entre documentos e entradas, construído em memória ao desbloquear.
/// </summary>
/// <remarks>
/// As ligações só estão gravadas de um lado (documento para entradas); o sentido inverso constrói-se
/// aqui. Uma ligação para uma entrada apagada não é erro: resolve-se para nada e desaparece na
/// próxima escrita dos metadados desse documento.
/// </remarks>
public sealed class DocumentLinkIndex
{
    private static readonly IReadOnlyList<Guid> None = [];

    private readonly Dictionary<Guid, IReadOnlyList<Guid>> _entriesByDocument;
    private readonly Dictionary<Guid, List<Guid>> _documentsByEntry;

    private DocumentLinkIndex(Dictionary<Guid, IReadOnlyList<Guid>> entriesByDocument, Dictionary<Guid, List<Guid>> documentsByEntry)
    {
        _entriesByDocument = entriesByDocument;
        _documentsByEntry = documentsByEntry;
    }

    public static DocumentLinkIndex Empty { get; } = new([], []);

    public static DocumentLinkIndex Build(IEnumerable<DocumentMetadata> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var entriesByDocument = new Dictionary<Guid, IReadOnlyList<Guid>>();
        var documentsByEntry = new Dictionary<Guid, List<Guid>>();

        foreach (var document in documents)
        {
            entriesByDocument[document.DocumentId] = document.Links;
            foreach (var entryId in document.Links)
            {
                if (!documentsByEntry.TryGetValue(entryId, out var list))
                    documentsByEntry[entryId] = list = [];
                list.Add(document.DocumentId);
            }
        }

        return new DocumentLinkIndex(entriesByDocument, documentsByEntry);
    }

    public IReadOnlyList<Guid> EntriesFor(Guid documentId) =>
        _entriesByDocument.TryGetValue(documentId, out var entries) ? entries : None;

    public IReadOnlyList<Guid> DocumentsFor(Guid entryId) =>
        _documentsByEntry.TryGetValue(entryId, out var documents) ? documents : None;

    public int DocumentCount => _entriesByDocument.Count;
}

/// <summary>Como está o ficheiro de um documento, sabido sem o decifrar.</summary>
public enum DocumentAvailability
{
    /// <summary>Está no dispositivo e tem o tamanho que devia.</summary>
    Available = 0,

    /// <summary>Não está no dispositivo. Não é um documento vazio — é um documento perdido.</summary>
    Missing = 1,

    /// <summary>Está, mas não tem o tamanho declarado: ficou a meio, ou foi truncado.</summary>
    Truncated = 2,

    /// <summary>Falhou a autenticar quando alguém o tentou abrir nesta sessão.</summary>
    Unreadable = 3
}

/// <summary>
/// Uma linha da lista de documentos.
/// </summary>
/// <remarks>O estado vem de uma listagem de diretório cruzada com os metadados já decifrados; não abre ficheiros.</remarks>
public sealed record DocumentListItem(DocumentMetadata Document, DocumentAvailability Availability)
{
    public Guid DocumentId => Document.DocumentId;
    public string FileName => Document.FileName;
    public string MediaType => Document.MediaType;
    public long SizeBytes => Document.SizeBytes;
    public DateTimeOffset UpdatedUtc => Document.UpdatedUtc;
    public int LinkCount => Document.Links.Count;
    public bool IsUsable => Availability == DocumentAvailability.Available;
    public bool HasLinks => LinkCount > 0;
}

/// <summary>O que sobrou por fazer depois de apagar um documento.</summary>
/// <remarks>
/// Apagar a linha é o passo que conta. Se o ficheiro não puder ser apagado a seguir, o cofre já está
/// coerente (fica um órfão que o varrimento ao desbloquear apanha); reporta-se em vez de lançar.
/// </remarks>
public sealed record DocumentDeletion(Guid DocumentId, Guid ContentId, bool ContentRemoved, bool ContentStillReferenced)
{
    public bool NeedsSweep => !ContentRemoved && !ContentStillReferenced;
}
