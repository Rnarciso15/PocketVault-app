// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Descarrega para o armazenamento portátil um conteúdo já confirmado no Server.</summary>
/// <remarks>O Server só entrega uma moldura opaca; o próprio armazenamento local autentica-a antes do rename.</remarks>
public sealed class DocumentContentSyncDownloadService(IDocumentContentStore contents, IDocumentContentSyncGateway gateway)
{
    private readonly IDocumentContentStore _contents = contents ?? throw new ArgumentNullException(nameof(contents));
    private readonly IDocumentContentSyncGateway _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));

    public Task<bool> DownloadAsync(IVaultSession session, DocumentMetadata document, CancellationToken cancellationToken = default)
    {
        if (session is not VaultSession owned)
            throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        ArgumentNullException.ThrowIfNull(document);
        return owned.RunWithAccessAsync(async (access, token) =>
        {
            return await DownloadAsync(access, document, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <returns><c>true</c> quando criou um conteúdo novo; <c>false</c> se já existia localmente.</returns>
    internal async Task<bool> DownloadAsync(VaultAccess access, DocumentMetadata document, CancellationToken cancellationToken)
    {
        document.Validate();
        access.ThrowIfRevoked();
        if (_contents.Exists(document.ContentId))
        {
            // Um ficheiro já presente não é uma razão para avançar o cursor às cegas. Confirma-se
            // tanto a identidade autenticada como todos os blocos antes de aceitar o batch remoto.
            var header = await _contents.ReadHeaderAsync(access, document.DocumentId, document.ContentId, cancellationToken)
                .ConfigureAwait(false);
            if (header.TotalChunks != document.TotalChunks || header.TotalPlaintextBytes != document.SizeBytes
                || !CryptographicOperations.FixedTimeEquals(header.PlaintextSha256, document.ContentSha256))
                throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                    $"O ficheiro de «{document.FileName}» não corresponde ao documento remoto.");
            await _contents.ReadAsync(access, document.DocumentId, document.ContentId, Stream.Null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return false;
        }
        var metadata = await _gateway.ReadMetadataAsync(access.Header.VaultId, document.ContentId, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            if (metadata.TotalChunks != document.TotalChunks || metadata.TotalContentBytes != document.SizeBytes)
                throw new DocumentContentSyncConflictException();
            await _contents.RestoreEncryptedPartsAsync(access, document, metadata.EncryptedHeader,
                (index, token) => _gateway.DownloadChunkAsync(access.Header.VaultId, document.ContentId, index, token),
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally { CryptographicOperations.ZeroMemory(metadata.EncryptedHeader); }
    }
}
