// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Garante que cada envelope de documento pendente tem o conteúdo já confirmado no Server.</summary>
/// <remarks>
/// A outbox guarda versões históricas (a linha atual pode apontar para outro <c>contentId</c>): cada
/// envelope é decifrado só sob o portão da sessão e a cópia é limpa no fim. Nunca há plaintext persistente nem enviado.
/// </remarks>
public sealed class DocumentSyncOutboxPreflightService(IVaultRepository repository, VaultDocumentService documents,
    DocumentContentSyncUploadService upload)
{
    private readonly IVaultRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly VaultDocumentService _documents = documents ?? throw new ArgumentNullException(nameof(documents));
    private readonly DocumentContentSyncUploadService _upload = upload ?? throw new ArgumentNullException(nameof(upload));

    public async Task<IReadOnlyDictionary<Guid, Guid>> PrepareAsync(VaultAccess access, Guid vaultId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (vaultId == Guid.Empty || vaultId != access.Header.VaultId)
            throw new ArgumentException("A vault identifier is required.", nameof(vaultId));

        var pending = await _repository.ReadSyncOutboxAsync(SyncOutboxState.Pending, cancellationToken).ConfigureAwait(false);
        var uploaded = new HashSet<Guid>();
        var contentIdsByOperation = new Dictionary<Guid, Guid>();
        try
        {
            foreach (var item in pending.Where(item => item.RecordType == VaultRecordType.Document
                && item.OperationKind is SyncOperationKind.Create or SyncOperationKind.Update))
            {
                if (item.Envelope is null) throw new VaultFormatException("A fila local de documentos não é válida.");
                var document = _documents.DecryptSyncDocument(access,
                    new EncryptedDocument(item.RecordId, item.Revision, item.Envelope));
                contentIdsByOperation.Add(item.OperationId, document.ContentId);
                if (!uploaded.Add(document.ContentId)) continue;
                await _upload.UploadAsync(access, document, cancellationToken).ConfigureAwait(false);
            }
            return contentIdsByOperation;
        }
        finally
        {
            foreach (var item in pending)
                if (item.Envelope is not null) CryptographicOperations.ZeroMemory(item.Envelope);
        }
    }
}
