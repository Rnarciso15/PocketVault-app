// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Core.Documents;

/// <summary>
/// Onde os conteúdos dos documentos vivem: ficheiros, fora da base de dados.
/// </summary>
/// <remarks>
/// Não conhece metadados: o varrimento recebe a lista de referências, para que só quem acabou de
/// os ler com sucesso possa mandar apagar ficheiros.
///
/// Invariante de ordem: <b>nunca uma linha de metadados a apontar para um ficheiro inexistente</b>.
/// Ao escrever, o ficheiro fica pronto antes da linha; ao apagar, a linha desaparece antes do
/// ficheiro. O pior caso é um ficheiro sem linha, que o varrimento resolve.
/// </remarks>
public interface IDocumentContentStore
{
    /// <summary>
    /// Escreve um conteúdo novo e devolve o que ficou guardado.
    /// </summary>
    /// <remarks>
    /// Sorteia o `contentId` (duas escritas nunca partilham chave). O tamanho tem de ser conhecido
    /// de antemão; o conteúdo só passa a existir quando o ficheiro temporário é renomeado.
    /// </remarks>
    Task<StoredDocumentContent> WriteAsync(VaultAccess access, Guid documentId, Stream plaintext,
        long totalPlaintextBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Recifra um conteúdo existente para uma nova identidade sem o materializar em claro.
    /// </summary>
    /// <remarks>
    /// O destino tem sempre um <c>documentId</c> novo: cada bloco é autenticado e recifrado, pois o
    /// AAD da moldura antiga está ligado à identidade original.
    /// </remarks>
    Task<StoredDocumentContent> ReencryptAsync(VaultAccess access, DocumentMetadata source, Guid destinationDocumentId,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Lê e autentica o cabeçalho, sem decifrar o conteúdo.</summary>
    Task<DocumentContentHeader> ReadHeaderAsync(VaultAccess access, Guid documentId, Guid contentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Entrega a moldura já cifrada de um documento para transporte, sem a decifrar.
    /// </summary>
    /// <remarks>
    /// Antes de entregar qualquer byte, autentica o cabeçalho e confirma que corresponde aos
    /// metadados. O cabeçalho cifrado é entregue antes dos blocos; quem transporta não o interpreta.
    /// </remarks>
    Task StreamEncryptedPartsAsync(VaultAccess access, DocumentMetadata document,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task> consumeHeader,
        Func<int, ReadOnlyMemory<byte>, CancellationToken, Task> consumeChunk,
        CancellationToken cancellationToken = default);

    /// <summary>Restaura uma moldura `.pvdoc` opaca, valida-a e só então a promove ao conteúdo local.</summary>
    /// <remarks>Os blocos recebidos nunca são plaintext; a implementação verifica a autenticidade antes do rename.</remarks>
    Task RestoreEncryptedPartsAsync(VaultAccess access, DocumentMetadata document, ReadOnlyMemory<byte> encryptedHeader,
        Func<int, CancellationToken, Task<byte[]>> readChunk, CancellationToken cancellationToken = default);

    /// <summary>Decifra o conteúdo para um fluxo de saída, bloco a bloco.</summary>
    Task ReadAsync(VaultAccess access, Guid documentId, Guid contentId, Stream destination,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    bool Exists(Guid contentId);

    /// <summary>Apaga o ficheiro de um conteúdo. Chama-se <b>depois</b> de a linha ter desaparecido.</summary>
    bool Delete(Guid contentId);

    /// <summary>
    /// Os conteúdos que estão no dispositivo, com o tamanho de cada um.
    /// </summary>
    /// <remarks>Uma única enumeração do diretório (traz os tamanhos), em vez de N verificações de existência.</remarks>
    IReadOnlyDictionary<Guid, long> ListContent();

    /// <summary>
    /// Remove os `.pvdoc` que nenhuma linha de metadados referencia. Mais nada.
    /// </summary>
    /// <remarks>
    /// Não toca em `.partial` (escrita possivelmente em curso), `.restore-*`, `.open/` nem em
    /// `.pvdoc` cujo nome não seja um identificador. <paramref name="referenced"/> tem de vir de
    /// uma leitura <b>completa</b> das linhas.
    /// </remarks>
    DocumentSweepReport SweepOrphans(DocumentReferenceSnapshot referenced, bool tidyEmptyShards = false);
}

/// <summary>O conteúdo pedido não está no dispositivo.</summary>
/// <remarks>Distinto de ficheiro corrompido e de documento vazio, para dizer ao utilizador o que falta.</remarks>
public sealed class DocumentContentMissingException : Exception
{
    public DocumentContentMissingException(Guid contentId)
        : base($"O conteúdo {contentId:N} não está neste dispositivo.") => ContentId = contentId;

    public Guid ContentId { get; }
}

/// <summary>O conteúdo já existe localmente; uma transferência nunca o substitui em silêncio.</summary>
public sealed class DocumentContentAlreadyExistsException : Exception
{
    public DocumentContentAlreadyExistsException(Guid contentId) : base($"O conteúdo {contentId:N} já existe neste dispositivo.") => ContentId = contentId;
    public Guid ContentId { get; }
}

/// <summary>Já existe um ficheiro com esse nome no destino da exportação.</summary>
/// <remarks>Não é um erro mas uma pergunta: nunca se substitui nem se renomeia sem o utilizador decidir.</remarks>
public sealed class DocumentExportConflictException : Exception
{
    public DocumentExportConflictException(string path)
        : base($"Já existe um ficheiro em «{path}».") => Path = path;

    public string Path { get; }
}
