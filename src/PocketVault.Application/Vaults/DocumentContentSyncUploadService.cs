// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Publica no Server o conteúdo cifrado a que um metadado de documento aponta.
/// </summary>
/// <remarks>
/// O Server confirma primeiro os blocos e o cabeçalho cifrados; só depois o sincronizador publica
/// o envelope dos metadados que lhes aponta. Não interpreta nem persiste o conteúdo.
/// </remarks>
public sealed class DocumentContentSyncUploadService(IDocumentContentStore contents, IDocumentContentSyncGateway gateway)
{
    private readonly IDocumentContentStore _contents = contents ?? throw new ArgumentNullException(nameof(contents));
    private readonly IDocumentContentSyncGateway _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));

    public Task UploadAsync(IVaultSession session, DocumentMetadata document, CancellationToken cancellationToken = default)
    {
        if (session is not VaultSession owned)
            throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        ArgumentNullException.ThrowIfNull(document);
        return owned.RunWithAccessAsync(async (access, token) =>
        {
            await UploadAsync(access, document, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    internal async Task UploadAsync(VaultAccess access, DocumentMetadata document, CancellationToken cancellationToken)
    {
        document.Validate();
        access.ThrowIfRevoked();
        try
        {
            var committed = await _gateway.ReadMetadataAsync(access.Header.VaultId, document.ContentId, cancellationToken)
                .ConfigureAwait(false);
            if (committed.TotalChunks != document.TotalChunks || committed.TotalContentBytes != document.SizeBytes)
                throw new DocumentContentSyncConflictException();

            await _contents.StreamEncryptedPartsAsync(access, document,
                (header, _) =>
                {
                    if (!CryptographicOperations.FixedTimeEquals(header.Span, committed.EncryptedHeader))
                        throw new DocumentContentSyncConflictException();
                    return Task.CompletedTask;
                },
                static (_, _, _) => Task.CompletedTask,
                cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (DocumentContentRemoteMissingException)
        {
            // Só um conteúdo inexistente abre um upload. Um conteúdo confirmado não é reescrito.
        }
        catch (DocumentContentRemoteUploadPendingException)
        {
            // O Begin idempotente retoma a sessão incompleta, e cada bloco pode ser reenviado.
        }

        await _gateway.BeginAsync(access.Header.VaultId, document.ContentId, document.TotalChunks, document.SizeBytes,
            NewIdempotencyKey(), cancellationToken).ConfigureAwait(false);

        byte[]? encryptedHeader = null;
        try
        {
            await _contents.StreamEncryptedPartsAsync(access, document,
                (header, _) =>
                {
                    encryptedHeader = header.ToArray();
                    return Task.CompletedTask;
                },
                (index, chunk, token) => _gateway.UploadChunkAsync(access.Header.VaultId, document.ContentId, index, chunk, token),
                cancellationToken).ConfigureAwait(false);

            if (encryptedHeader is null) throw new InvalidOperationException("O conteúdo cifrado não tem cabeçalho.");
            access.ThrowIfRevoked();
            await _gateway.CommitAsync(access.Header.VaultId, document.ContentId, encryptedHeader, NewIdempotencyKey(), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (encryptedHeader is not null) CryptographicOperations.ZeroMemory(encryptedHeader);
        }
    }

    private static Guid NewIdempotencyKey() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);
}

/// <summary>Porta de saída para o armazenamento remoto opaco de conteúdos de documentos.</summary>
public interface IDocumentContentSyncGateway
{
    Task<DocumentContentSyncMetadata> ReadMetadataAsync(Guid vaultId, Guid contentId,
        CancellationToken cancellationToken = default);

    Task BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalContentBytes, Guid idempotencyKey,
        CancellationToken cancellationToken = default);

    Task UploadChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> ciphertext,
        CancellationToken cancellationToken = default);

    Task<byte[]> DownloadChunkAsync(Guid vaultId, Guid contentId, int index,
        CancellationToken cancellationToken = default);

    Task CommitAsync(Guid vaultId, Guid contentId, ReadOnlyMemory<byte> encryptedHeader, Guid idempotencyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Descrição opaca de conteúdo já confirmado no Server.</summary>
public sealed record DocumentContentSyncMetadata(int TotalChunks, long TotalContentBytes, byte[] EncryptedHeader);

/// <summary>O conteúdo ainda não existe no Server.</summary>
public sealed class DocumentContentRemoteMissingException : Exception
{
    public DocumentContentRemoteMissingException() : base("O conteúdo do documento ainda não existe no Server.") { }
}

/// <summary>O Server conhece o conteúdo, mas o upload anterior ainda não foi confirmado.</summary>
public sealed class DocumentContentRemoteUploadPendingException : Exception
{
    public DocumentContentRemoteUploadPendingException() : base("O conteúdo do documento aguarda confirmação no Server.") { }
}

/// <summary>O mesmo identificador de conteúdo já existe com bytes incompatíveis.</summary>
public sealed class DocumentContentSyncConflictException : Exception
{
    public DocumentContentSyncConflictException() : base("O conteúdo do documento entra em conflito com o Server.") { }
}
