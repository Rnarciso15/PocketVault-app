// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.Vault;

/// <summary>
/// O armazém de documentos de um servidor sem pasta configurada (<c>Vault:DocumentsPath</c>). Recusa tudo com a mesma
/// exceção, em vez de escrever num sítio que ninguém escolheu.
/// </summary>
public sealed class UnavailableDocumentContentStore : IVaultDocumentContentStore
{
    public Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new DocumentStoreUnavailableException();

    public Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk,
        CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null) =>
        throw new DocumentStoreUnavailableException();

    public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken) => throw new DocumentStoreUnavailableException();

    public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
        throw new DocumentStoreUnavailableException();

    public Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken) =>
        throw new DocumentStoreUnavailableException();

    public Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) => throw new DocumentStoreUnavailableException();
    public Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken) => throw new DocumentStoreUnavailableException();
}
