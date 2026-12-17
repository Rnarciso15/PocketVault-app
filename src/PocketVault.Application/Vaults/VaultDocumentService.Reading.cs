// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public sealed partial class VaultDocumentService
{
    public async Task<IReadOnlyList<DocumentMetadata>> ReadAllAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        var stored = await _repository.ReadDocumentsAsync(cancellationToken).ConfigureAwait(false);
        var documents = new List<DocumentMetadata>(stored.Count);
        foreach (var encrypted in stored) documents.Add(Decrypt(header, access.VaultKey, encrypted));
        return documents;
    }

    public async Task<DocumentMetadata?> ReadAsync(VaultAccess access, Guid documentId, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        var encrypted = await _repository.ReadDocumentAsync(documentId, cancellationToken).ConfigureAwait(false);
        return encrypted is null ? null : Decrypt(header, access.VaultKey, encrypted);
    }

    public async Task<IReadOnlyList<DocumentListItem>> ListAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        var documents = await ReadAllAsync(access, cancellationToken).ConfigureAwait(false);
        if (documents.Count == 0) return [];

        // Uma listagem de diretório para todos, e não uma verificação por documento.
        var present = _store.ListContent();
        var items = new List<DocumentListItem>(documents.Count);
        foreach (var document in documents)
        {
            var availability = !present.TryGetValue(document.ContentId, out var bytes) ? DocumentAvailability.Missing
                : document.HasKnownCiphertextSize && bytes != document.CiphertextBytes ? DocumentAvailability.Truncated
                : DocumentAvailability.Available;
            items.Add(new DocumentListItem(document, availability));
        }
        return items;
    }

    public async Task ExportAsync(VaultAccess access, DocumentMetadata document, string destinationPath, bool overwrite = false,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        _ = ValidateAccess(access);

        await _exports.WriteAsync(destinationPath, overwrite,
            output => ReadContentAsync(access, document, output, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public async Task ReadContentAsync(VaultAccess access, DocumentMetadata document, Stream destination,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = ValidateAccess(access);

        DocumentContentHeader header;
        try
        {
            header = await _store.ReadHeaderAsync(access, document.DocumentId, document.ContentId, cancellationToken).ConfigureAwait(false);
        }
        catch (DocumentContentMissingException)
        {
            // O ponto que não pode ser suavizado: isto não é um documento vazio. Devolver zero
            // bytes diria ao utilizador que o anexo está lá e é branco, e ele agiria em cima
            // disso — apagando o original, ou não indo buscar o backup.
            throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                $"O ficheiro de «{document.FileName}» não está neste dispositivo.");
        }

        // A segunda testemunha. O ficheiro autentica-se contra si próprio; isto é a base de dados
        // e o ficheiro a concordarem um com o outro.
        if (header.TotalChunks != document.TotalChunks
            || header.TotalPlaintextBytes != document.SizeBytes
            || !CryptographicOperations.FixedTimeEquals(header.PlaintextSha256, document.ContentSha256))
            throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                $"O ficheiro de «{document.FileName}» não corresponde ao que o cofre regista sobre ele.");

        await _store.ReadAsync(access, document.DocumentId, document.ContentId, destination, progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DocumentLinkIndex> BuildLinkIndexAsync(VaultAccess access, CancellationToken cancellationToken = default)
        => DocumentLinkIndex.Build(await ReadAllAsync(access, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// A lista de conteúdos referenciados, para o varrimento.
    /// </summary>
    /// <remarks>
    /// Decifra <b>todas</b> as linhas. Uma que falhe faz isto lançar em vez de devolver uma lista
    /// mais curta — e é essa a diferença que interessa: uma lista mais curta mandaria o varrimento
    /// apagar ficheiros bons cuja linha simplesmente não se conseguiu ler.
    /// </remarks>
    public async Task<DocumentReferenceSnapshot> SnapshotReferencesAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        var documents = await ReadAllAsync(access, cancellationToken).ConfigureAwait(false);
        var references = new HashSet<Guid>(documents.Select(document => document.ContentId));
        if (!await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false))
            return DocumentReferenceSnapshot.FromCompleteListing(references);

        var outbox = await _repository.ReadSyncOutboxAsync(SyncOutboxState.Pending, cancellationToken).ConfigureAwait(false);
        var conflicts = await _repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict, cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var item in outbox.Concat(conflicts).Where(item => item.RecordType == VaultRecordType.Document
                && item.OperationKind is SyncOperationKind.Create or SyncOperationKind.Update))
            {
                if (item.Envelope is null) throw new VaultFormatException("A intenção de documento não tem envelope.");
                references.Add(DecryptSyncDocument(access,
                    new EncryptedDocument(item.RecordId, item.Revision, item.Envelope)).ContentId);
            }
            return DocumentReferenceSnapshot.FromCompleteListing(references);
        }
        finally
        {
            foreach (var item in outbox.Concat(conflicts))
                if (item.Envelope is not null) CryptographicOperations.ZeroMemory(item.Envelope);
        }
    }

    private DocumentMetadata Decrypt(VaultHeader header, ReadOnlySpan<byte> vaultKey, EncryptedDocument encrypted)
    {
        byte[]? plaintext = null;
        try
        {
            var envelope = CryptoEnvelopeCodec.Deserialize(encrypted.Envelope, header.VaultId);
            var expected = new EnvelopeContext(EnvelopePurpose.VaultDocumentMetadata, header.VaultKeyId,
                VaultEnvelopeBinding.Version, encrypted.DocumentId, header.VaultId);
            if (envelope.Context != expected) throw new VaultFormatException("The encrypted document context is invalid.");
            plaintext = _crypto.Decrypt(envelope, vaultKey);
            var document = VaultDocumentPayloadCodec.Deserialize(plaintext, encrypted.Revision);
            if (document.DocumentId != encrypted.DocumentId) throw new VaultFormatException("The encrypted document identifier is invalid.");
            return document;
        }
        finally { if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext); }
    }

    /// <summary>Abre um envelope de documento da outbox enquanto a sessão ainda possui a VEK.</summary>
    internal DocumentMetadata DecryptSyncDocument(VaultAccess access, EncryptedDocument encrypted)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(encrypted);
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);
        return Decrypt(header, access.VaultKey, encrypted);
    }

    /// <summary>Recifra metadados de um conflito sem alterar nem copiar o conteúdo do documento.</summary>
    internal EncryptedDocument EncryptSyncConflictDocument(VaultAccess access, DocumentMetadata document)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(document);
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);
        return Encrypt(header, access.VaultKey, document);
    }

    /// <summary>Recifra o conteúdo e os metadados para uma identidade nova, sem ficheiro em claro.</summary>
    internal async Task<DocumentMetadata> ReencryptSyncConflictDocumentAsync(VaultAccess access, DocumentMetadata document,
        Guid destinationDocumentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(document);
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);
        access.ThrowIfRevoked();
        var stored = await _store.ReencryptAsync(access, document, destinationDocumentId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        try
        {
            access.ThrowIfRevoked();
            var now = DateTimeOffset.UtcNow;
            return document with
            {
                DocumentId = destinationDocumentId,
                ContentId = stored.ContentId,
                SizeBytes = stored.Header.TotalPlaintextBytes,
                ContentSha256 = stored.Header.PlaintextSha256,
                TotalChunks = stored.Header.TotalChunks,
                CreatedUtc = now,
                UpdatedUtc = now,
                Revision = VaultRecordRevision.Next(),
                CiphertextBytes = stored.CiphertextBytes
            };
        }
        catch
        {
            // Ainda não foi entregue ao resolvedor: esta operação continua a possuir o staging.
            TryRemoveContent(stored.ContentId);
            throw;
        }
    }

    /// <summary>Limpa um conteúdo novo cuja transação de conflito não chegou a referenciar.</summary>
    internal void DeleteUncommittedSyncConflictContent(Guid contentId) => _store.Delete(contentId);
}
