// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Os metadados dos documentos, e a ordem em que tudo acontece.</summary>
/// <remarks>
/// Garante <b>nunca uma linha a apontar para um ficheiro inexistente</b>: ao importar, o conteúdo
/// é promovido antes da linha (e apagado se a linha falhar); ao apagar, a linha sai primeiro.
/// O ficheiro só é apagado depois de confirmar que <b>nenhuma outra linha o referencia</b>.
/// </remarks>
public sealed partial class VaultDocumentService : IVaultDocumentService
{
    private readonly IVaultRepository _repository;
    private readonly IDocumentContentStore _store;
    private readonly ICryptoService _crypto;
    private readonly IDocumentExportWriter _exports;

    public VaultDocumentService(IVaultRepository repository, IDocumentContentStore store, ICryptoService crypto, IDocumentExportWriter exports)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _exports = exports ?? throw new ArgumentNullException(nameof(exports));
    }

    public async Task<DocumentMetadata> ImportAsync(VaultAccess access, DocumentImportRequest request, Stream content,
        long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);

        access.ThrowIfRevoked();
        var documentId = VaultDocumentIdentity.NewContentId();
        var stored = await _store.WriteAsync(access, documentId, content, totalBytes, progress, cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var document = new DocumentMetadata(documentId, stored.ContentId, request.FileName, request.Description,
            request.MediaType, stored.Header.TotalPlaintextBytes, stored.Header.PlaintextSha256,
            stored.Header.TotalChunks, now, now, request.LinkedEntryIds ?? [], NextRevision(), stored.CiphertextBytes);

        try
        {
            await WriteRowAsync(access, header, document, expectedRevision: null, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A linha não existe: o ficheiro é lixo. Se apagá-lo falhar, o varrimento apanha-o.
            try { _store.Delete(stored.ContentId); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }

        return document;
    }

    public async Task<DocumentMetadata> UpdateAsync(VaultAccess access, DocumentMetadata document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);
        if (document.DocumentId == Guid.Empty || document.Revision < 1)
            throw new VaultFormatException("The document revision is invalid.");

        var updated = document with { Revision = NextRevision(document.Revision), UpdatedUtc = DateTimeOffset.UtcNow };
        await WriteRowAsync(access, header, updated, document.Revision, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<DocumentDeletion> DeleteAsync(VaultAccess access, Guid documentId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);
        if (documentId == Guid.Empty || expectedRevision < 1) throw new VaultFormatException("The document revision is invalid.");

        var all = await ReadAllAsync(access, cancellationToken).ConfigureAwait(false);
        var target = all.FirstOrDefault(candidate => candidate.DocumentId == documentId)
            ?? throw new VaultConcurrencyException();

        access.ThrowIfRevoked();
        var tombstoneRevision = NextRevision(expectedRevision);
        var deleted = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false)
            ? await _repository.DeleteDocumentWithSyncIntentAsync(documentId, expectedRevision,
                SyncIntentFactory.Create(VaultRecordType.Document, SyncOperationKind.Delete, documentId, expectedRevision,
                    tombstoneRevision, null), cancellationToken).ConfigureAwait(false)
            : await _repository.DeleteDocumentAsync(documentId, expectedRevision, cancellationToken).ConfigureAwait(false);
        if (!deleted)
            throw new VaultConcurrencyException();

        // A outbox pode ainda precisar deste conteúdo; o snapshot completo inclui ambos.
        var stillReferenced = (await SnapshotReferencesAsync(access, cancellationToken).ConfigureAwait(false))
            .Contains(target.ContentId);
        if (stillReferenced) return new DocumentDeletion(documentId, target.ContentId, false, true);

        // Se o ficheiro não sair, o cofre já está coerente; o varrimento ao desbloquear apanha o órfão.
        var removed = TryRemoveContent(target.ContentId);
        return new DocumentDeletion(documentId, target.ContentId, removed, false);
    }

    public async Task<DocumentMetadata> ReplaceContentAsync(VaultAccess access, DocumentMetadata document, Stream content,
        long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var header = ValidateAccess(access);
        RequireDocumentsSchema(header);
        if (document.DocumentId == Guid.Empty || document.Revision < 1)
            throw new VaultFormatException("The document revision is invalid.");

        var previousContentId = document.ContentId;

        access.ThrowIfRevoked();
        // 1. Conteúdo novo (identificador e salt novos); o antigo fica onde está.
        var stored = await _store.WriteAsync(access, document.DocumentId, content, totalBytes, progress, cancellationToken).ConfigureAwait(false);

        var updated = document with
        {
            ContentId = stored.ContentId,
            SizeBytes = stored.Header.TotalPlaintextBytes,
            ContentSha256 = stored.Header.PlaintextSha256,
            TotalChunks = stored.Header.TotalChunks,
            CiphertextBytes = stored.CiphertextBytes,
            UpdatedUtc = DateTimeOffset.UtcNow,
            Revision = NextRevision(document.Revision)
        };

        try
        {
            // 2. A linha passa a apontar para o novo.
            await WriteRowAsync(access, header, updated, document.Revision, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A referência não mudou, portanto o conteúdo novo é que é o lixo.
            TryRemoveContent(stored.ContentId);
            throw;
        }

        // 3. Só agora o antigo é elegível para limpeza (um envelope pendente ainda pode apontar para ele).
        var stillReferenced = (await SnapshotReferencesAsync(access, cancellationToken).ConfigureAwait(false))
            .Contains(previousContentId);
        if (!stillReferenced) TryRemoveContent(previousContentId);

        return updated;
    }

    private async Task WriteRowAsync(VaultAccess access, VaultHeader header, DocumentMetadata document,
        long? expectedRevision, CancellationToken cancellationToken)
    {
        document.Validate();

        // Invariante: uma linha nunca aponta para conteúdo não promovido (`.partial` não conta).
        if (!_store.Exists(document.ContentId))
            throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                "Não se grava uma linha de metadados para um conteúdo que não está no dispositivo.");

        var encrypted = Encrypt(header, access.VaultKey, document);
        try
        {
            access.ThrowIfRevoked();
            var hasSync = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false);
            // A licença pode mudar durante staging, cifra ou a consulta ao esquema.
            access.ThrowIfRevoked();
            if (expectedRevision is null)
            {
                if (hasSync)
                {
                    var intent = SyncIntentFactory.Create(VaultRecordType.Document, SyncOperationKind.Create,
                        encrypted.DocumentId, null, encrypted.Revision, encrypted.Envelope);
                    await _repository.CreateDocumentWithSyncIntentAsync(encrypted, intent, cancellationToken).ConfigureAwait(false);
                }
                else await _repository.CreateDocumentAsync(encrypted, cancellationToken).ConfigureAwait(false);
                return;
            }
            var updatedWithIntent = hasSync
                ? await _repository.UpdateDocumentWithSyncIntentAsync(encrypted, expectedRevision.Value,
                    SyncIntentFactory.Create(VaultRecordType.Document, SyncOperationKind.Update, encrypted.DocumentId,
                        expectedRevision.Value, encrypted.Revision, encrypted.Envelope), cancellationToken).ConfigureAwait(false)
                : await _repository.UpdateDocumentAsync(encrypted, expectedRevision.Value, cancellationToken).ConfigureAwait(false);
            if (!updatedWithIntent)
                throw new VaultConcurrencyException();
        }
        finally { CryptographicOperations.ZeroMemory(encrypted.Envelope); }
    }

    private EncryptedDocument Encrypt(VaultHeader header, ReadOnlySpan<byte> vaultKey, DocumentMetadata document)
    {
        byte[]? plaintext = null;
        try
        {
            plaintext = VaultDocumentPayloadCodec.Serialize(document);
            var context = new EnvelopeContext(EnvelopePurpose.VaultDocumentMetadata, header.VaultKeyId,
                VaultEnvelopeBinding.Version, document.DocumentId, header.VaultId);
            return new EncryptedDocument(document.DocumentId, document.Revision,
                CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, vaultKey, context)));
        }
        finally { if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static VaultHeader ValidateAccess(VaultAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        VaultHeaderContextCodec.ValidateHeaderFields(access.Header);
        if (access.VaultKey.Length != CryptoSizes.KeySize) throw new VaultFormatException("The vault key is invalid.");
        return access.Header;
    }

    private static void RequireDocumentsSchema(VaultHeader header)
    {
        if (header.SchemaVersion < VaultHeaderContextCodec.DocumentsSchemaVersion)
            throw new VaultFormatException("Este cofre ainda não tem o cofre de documentos ativado.");
    }

    private static long NextRevision(long current = 0)
    {
        var candidate = VaultRecordRevision.Next(current);
        // A UI vê a progressão: mantém-se estritamente crescente.
        return candidate > current ? candidate : checked(current + 1);
    }
}
