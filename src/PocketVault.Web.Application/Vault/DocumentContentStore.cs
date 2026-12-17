// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;

namespace PocketVault.Web.Application.Vault;

/// <summary>
/// Os limites do conteúdo de um documento no servidor. Vêm do formato `.pvdoc` do Desktop (<see cref="DocumentPolicy"/>),
/// sem inventar nenhum: o que muda é só o que o servidor consegue verificar sem nunca decifrar.
/// </summary>
public static class DocumentContentLimits
{
    /// <summary>A parte do envelope que não é texto cifrado: cabeçalho de 66 bytes, nonce de 12 e tag de 16.</summary>
    public const int EnvelopeOverheadBytes = 66 + 12 + 16;

    public const int MaximumChunks = (int)(DocumentPolicy.MaximumBytes / DocumentPolicy.ChunkSize);

    /// <summary>Um bloco cifrado: até 1 MiB de conteúdo mais a sobrecarga do envelope. Nem um byte a mais.</summary>
    public const int MaximumChunkBytes = DocumentPolicy.ChunkSize + EnvelopeOverheadBytes;

    /// <summary>Um bloco com pelo menos um byte de conteúdo.</summary>
    public const int MinimumChunkBytes = 1 + EnvelopeOverheadBytes;

    /// <summary>O cabeçalho cifrado do documento (identificadores, tamanhos, hash e salt) cabe folgadamente em 1 KiB.</summary>
    public const int MaximumHeaderBytes = 1024;

    public static bool HasExpectedChunkCount(int totalChunks, long totalContentBytes) =>
        totalChunks == DocumentPolicy.ChunkCountFor(totalContentBytes);

    public static long ExpectedCiphertextBytes(long totalContentBytes, int totalChunks) =>
        checked(totalContentBytes + (long)totalChunks * EnvelopeOverheadBytes);

    public static bool TryGetExpectedChunkCiphertextBytes(long totalContentBytes, int totalChunks, int index, out long expectedBytes)
    {
        expectedBytes = 0;
        if (totalContentBytes is < 1 or > DocumentPolicy.MaximumBytes
            || totalChunks is < 1 or > MaximumChunks
            || !HasExpectedChunkCount(totalChunks, totalContentBytes)
            || index < 0 || index >= totalChunks)
            return false;

        var consumedPlaintext = (long)index * DocumentPolicy.ChunkSize;
        var plaintextBytes = Math.Min(DocumentPolicy.ChunkSize, totalContentBytes - consumedPlaintext);
        if (plaintextBytes <= 0) return false;
        expectedBytes = checked(plaintextBytes + EnvelopeOverheadBytes);
        return true;
    }
}

public enum ChunkWriteOutcome
{
    Created,

    /// <summary>O bloco já existia com exatamente estes bytes: repetir um envio é inofensivo.</summary>
    AlreadyPresent
}

public sealed record DocumentChunkInfo(int Index, long Bytes);

/// <summary>O bloco já existe com outros bytes. Um bloco só se escreve uma vez.</summary>
public sealed class DocumentContentConflictException() : Exception("The chunk already exists with different content.");

public sealed class DocumentContentNotFoundException() : Exception("The document content was not found.");

/// <summary>Faltam blocos, sobram blocos ou um tem um tamanho impossível.</summary>
public sealed class DocumentContentInvalidException(string message) : Exception(message);

/// <summary>Não há pasta de documentos configurada neste servidor.</summary>
public sealed class DocumentStoreUnavailableException() : Exception("The document store is not configured.");

/// <summary>
/// Onde ficam os blocos cifrados dos documentos (ADR-0036): em disco, fora da pasta do site.
/// </summary>
/// <remarks>
/// O servidor guarda bytes opacos e só sabe contá-los. Os identificadores são GUIDs validados, nunca texto do cliente,
/// por isso nenhum caminho é construído a partir de algo que o cliente escolha.
/// </remarks>
public interface IVaultDocumentContentStore
{
    /// <summary>Prepara o espaço de um conteúdo. Idempotente: chamar de novo depois de um corte retoma o envio.</summary>
    Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);

    Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk,
        CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null);

    Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);

    /// <summary>
    /// Confirma que existem exatamente os blocos <c>0..totalChunks-1</c>, todos com um tamanho possível, e devolve o total
    /// de bytes cifrados. Lança <see cref="DocumentContentInvalidException"/> se não.
    /// </summary>
    Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken);

    Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);

    /// <summary>Executa a transição condicional com o lock exclusivo do filesystem mantido até à remoção.</summary>
    Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId,
        Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken);

    /// <summary>Remove a pasta do cofre se já não tiver conteúdos (só o ficheiro de lock). Idempotente.</summary>
    Task RemoveVaultDirectoryIfEmptyAsync(Guid vaultId, CancellationToken cancellationToken) => Task.CompletedTask;
}
