// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public interface IVaultDocumentService
{
    Task<IReadOnlyList<DocumentMetadata>> ReadAllAsync(VaultAccess access, CancellationToken cancellationToken = default);
    Task<DocumentMetadata?> ReadAsync(VaultAccess access, Guid documentId, CancellationToken cancellationToken = default);

    /// <summary>Escreve o conteúdo e só depois a linha, e limpa atrás de si se a linha falhar.</summary>
    Task<DocumentMetadata> ImportAsync(VaultAccess access, DocumentImportRequest request, Stream content,
        long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Muda nome, descrição e ligações. Não toca no conteúdo.</summary>
    Task<DocumentMetadata> UpdateAsync(VaultAccess access, DocumentMetadata document, CancellationToken cancellationToken = default);

    /// <summary>
    /// Substitui o conteúdo de um documento por outro. O `documentId` fica; o `contentId` é novo.
    /// </summary>
    /// <remarks>Nunca escreve por cima do `.pvdoc` antigo: conteúdo novo, linha atualizada, e só então o antigo fica elegível para limpeza.</remarks>
    Task<DocumentMetadata> ReplaceContentAsync(VaultAccess access, DocumentMetadata document, Stream content,
        long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>A lista, com o estado de cada ficheiro, sem abrir nenhum.</summary>
    Task<IReadOnlyList<DocumentListItem>> ListAsync(VaultAccess access, CancellationToken cancellationToken = default);

    /// <summary>
    /// Escreve o conteúdo em claro para um ficheiro fora do PocketVault.
    /// </summary>
    /// <remarks>O destino é escolhido por quem chama; o temporário fica <b>ao lado do destino</b> e o ficheiro final só existe após o rename.</remarks>
    Task ExportAsync(VaultAccess access, DocumentMetadata document, string destinationPath, bool overwrite = false,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    Task<DocumentDeletion> DeleteAsync(VaultAccess access, Guid documentId, long expectedRevision, CancellationToken cancellationToken = default);

    /// <summary>Retira uma entrada apagada das listas de quem lhe apontava. Nunca apaga conteúdo.</summary>
    Task<int> UnlinkEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default);

    Task ReadContentAsync(VaultAccess access, DocumentMetadata document, Stream destination,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    Task<DocumentLinkIndex> BuildLinkIndexAsync(VaultAccess access, CancellationToken cancellationToken = default);

    /// <summary>A lista de conteúdos referenciados, e só a partir de uma leitura completa.</summary>
    Task<DocumentReferenceSnapshot> SnapshotReferencesAsync(VaultAccess access, CancellationToken cancellationToken = default);

    /// <summary>
    /// Recupera o espaço dos `.pvdoc` que já ninguém referencia.
    /// </summary>
    /// <remarks>
    /// Rede de segurança das limpezas imediatas. Lê primeiro <b>todas</b> as linhas; se alguma não
    /// abrir, lança e não apaga nada.
    /// </remarks>
    Task<DocumentSweepReport> SweepOrphansAsync(VaultAccess access, CancellationToken cancellationToken = default);
}

/// <summary>O que é preciso saber para importar, sem o que só se sabe depois de escrever.</summary>
public sealed record DocumentImportRequest(string FileName, string MediaType, string? Description = null,
    IReadOnlyList<Guid>? LinkedEntryIds = null);

/// <summary>Onde um documento decifrado sai do cofre (a única escrita de plaintext em disco deste serviço).</summary>
public interface IDocumentExportWriter
{
    /// <summary>
    /// Entrega ao chamador um fluxo para o conteúdo e só o promove ao destino quando este acaba;
    /// se o chamador falhar, não fica nada atrás. Lança <c>DocumentExportConflictException</c> se o
    /// destino existir e <paramref name="overwrite"/> for falso.
    /// </summary>
    Task WriteAsync(string destinationPath, bool overwrite, Func<Stream, Task> write, CancellationToken cancellationToken);
}
