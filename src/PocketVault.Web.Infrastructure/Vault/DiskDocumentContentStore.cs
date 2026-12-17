// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.Vault;

/// <summary>
/// Os blocos cifrados dos documentos em disco, um ficheiro por bloco (ADR-0036):
/// <c>{raiz}\{vaultId:N}\{contentId:N}\{índice:D6}.pvchunk</c>. Sem esquema nem base de dados; o servidor só guarda bytes
/// opacos e conta-os.
/// </summary>
/// <remarks>
/// <para>Os únicos componentes de caminho vêm de <see cref="Guid"/> e de um inteiro validado, nunca de texto do
/// cliente, por isso não há travessia de caminho a defender por filtragem.</para>
/// <para>A escrita é atómica: o bloco vai para um ficheiro temporário na mesma pasta, é forçado para o disco e só
/// então recebe o nome final. Um corte a meio deixa um <c>.tmp</c> (que <see cref="ListChunksAsync"/> ignora) e nunca um
/// bloco parcial com o nome de um verdadeiro.</para>
/// </remarks>
public sealed class DiskDocumentContentStore : IVaultDocumentContentStore
{
    private const string Extension = ".pvchunk";
    private const string LockFileName = ".pv-document-upload.lock";
    private readonly string _root;

    public DiskDocumentContentStore(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
            throw new ArgumentException("The document store needs an absolute folder.", nameof(root));
        _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
    }

    /// <summary>A pasta dos documentos tem de ficar <b>fora</b> da pasta do site: uma publicação que a substituísse levava os documentos.</summary>
    public static void RequireOutside(string documentsRoot, string siteRoot)
    {
        var documents = EndWithSeparator(Path.GetFullPath(documentsRoot));
        var site = EndWithSeparator(Path.GetFullPath(siteRoot));
        if (documents.StartsWith(site, StringComparison.OrdinalIgnoreCase) || site.StartsWith(documents, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The document folder must be outside the site folder.");
    }

    public async Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        await using var uploadLock = await AcquireVaultFilesystemLockAsync(vaultId, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(ContentDirectory(vaultId, contentId));
    }

    public async Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk,
        CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null)
    {
        RequireIndex(index);
        if (chunk.Length is < DocumentContentLimits.MinimumChunkBytes or > DocumentContentLimits.MaximumChunkBytes)
            throw new DocumentContentInvalidException("The chunk has an impossible size.");

        var directory = ContentDirectory(vaultId, contentId);
        if (!Directory.Exists(directory)) throw new DocumentContentNotFoundException();
        await using var uploadLock = await AcquireVaultFilesystemLockAsync(vaultId, cancellationToken).ConfigureAwait(false);
        if (!Directory.Exists(directory)) throw new DocumentContentNotFoundException();
        RemoveTemporaryFiles(directory, cancellationToken);
        if (isUploadActive is not null && !await isUploadActive(cancellationToken).ConfigureAwait(false))
            throw new DocumentContentNotFoundException();
        var final = ChunkPath(directory, index);

        if (File.Exists(final)) return await SameAsync(final, chunk, cancellationToken);

        var temporary = Path.Combine(directory, $"{index.ToString("D6", CultureInfo.InvariantCulture)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await output.WriteAsync(chunk, cancellationToken);
                output.Flush(flushToDisk: true);
            }

            try { File.Move(temporary, final, overwrite: false); }
            catch (IOException) when (File.Exists(final))
            {
                // Dois envios do mesmo bloco ao mesmo tempo: ganhou um, o outro só confirma que são iguais.
                return await SameAsync(final, chunk, cancellationToken);
            }
            return ChunkWriteOutcome.Created;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken)
    {
        RequireIndex(index);
        var path = ChunkPath(ContentDirectory(vaultId, contentId), index);
        if (!File.Exists(path)) throw new DocumentContentNotFoundException();
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        var directory = ContentDirectory(vaultId, contentId);
        if (!Directory.Exists(directory)) throw new DocumentContentNotFoundException();

        var chunks = new List<DocumentChunkInfo>();
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*" + Extension))
        {
            var stem = Path.GetFileNameWithoutExtension(file.Name);
            if (stem.Length == 6 && int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < DocumentContentLimits.MaximumChunks)
                chunks.Add(new DocumentChunkInfo(index, file.Length));
        }

        chunks.Sort((a, b) => a.Index.CompareTo(b.Index));
        return Task.FromResult<IReadOnlyList<DocumentChunkInfo>>(chunks);
    }

    public async Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken cancellationToken)
    {
        if (totalChunks is < 1 or > DocumentContentLimits.MaximumChunks
            || !DocumentContentLimits.HasExpectedChunkCount(totalChunks, totalPlaintextBytes))
            throw new DocumentContentInvalidException("The chunk count is out of range.");

        await using var uploadLock = await AcquireVaultFilesystemLockAsync(vaultId, cancellationToken).ConfigureAwait(false);
        var directory = ContentDirectory(vaultId, contentId);
        if (!Directory.Exists(directory)) throw new DocumentContentNotFoundException();
        RemoveTemporaryFiles(directory, cancellationToken);
        var chunks = await ListChunksAsync(vaultId, contentId, cancellationToken);
        if (chunks.Count != totalChunks || chunks.Any(chunk => chunk.Index >= totalChunks))
            throw new DocumentContentInvalidException("The chunks present are not exactly the chunks declared.");

        long total = 0;
        foreach (var chunk in chunks)
        {
            if (!DocumentContentLimits.TryGetExpectedChunkCiphertextBytes(totalPlaintextBytes, totalChunks, chunk.Index, out var expectedBytes)
                || chunk.Bytes != expectedBytes)
                throw new DocumentContentInvalidException("A chunk has an impossible size.");
            total += chunk.Bytes;
        }
        return total;
    }

    public async Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
        _ = await DeleteIfAsync(vaultId, contentId, static _ => Task.FromResult(true), cancellationToken);

    public async Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId,
        Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transition);
        var directory = ContentDirectory(vaultId, contentId);
        cancellationToken.ThrowIfCancellationRequested();
        await using var uploadLock = await AcquireVaultFilesystemLockAsync(vaultId, cancellationToken).ConfigureAwait(false);
        if (!await transition(cancellationToken).ConfigureAwait(false)) return false;
        var parent = Path.GetDirectoryName(directory)!;
        if (Directory.Exists(directory))
        {
            Directory.CreateDirectory(parent);
            var quarantine = Path.Combine(parent, $"{contentId:N}.deleting-{Guid.NewGuid():N}");
            // A directory rename is atomic. If an old writer has not reached File.Move yet, its original
            // parent path disappears and it cannot publish a chunk after this deletion has completed.
            Directory.Move(directory, quarantine);
        }

        // A process can have an open temporary file while its directory is renamed. If recursive deletion
        // then fails, the caller retains the quota reservation; a later idempotent cleanup retries it here.
        foreach (var abandoned in Directory.Exists(parent)
                     ? Directory.EnumerateDirectories(parent, $"{contentId:N}.deleting-*")
                     : Enumerable.Empty<string>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Delete(abandoned, recursive: true);
        }
        return true;
    }

    /// <summary>
    /// Remove a pasta de um cofre sem conteúdos (só o ficheiro de lock). Nunca apaga conteúdo: se aparecer algo entretanto, ou
    /// outro processo detiver o lock, a pasta fica.
    /// </summary>
    public async Task RemoveVaultDirectoryIfEmptyAsync(Guid vaultId, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("Identifiers are required.", nameof(vaultId));
        var vaultDirectory = Path.Combine(_root, vaultId.ToString("N"));
        if (!Directory.Exists(vaultDirectory)) return;
        var lockPath = Path.Combine(vaultDirectory, LockFileName);
        await using (await AcquireVaultFilesystemLockAsync(vaultId, cancellationToken).ConfigureAwait(false))
        {
            if (Directory.EnumerateFileSystemEntries(vaultDirectory).Any(entry => !string.Equals(Path.GetFileName(entry), LockFileName, StringComparison.Ordinal)))
                return;
        }
        try
        {
            File.Delete(lockPath);
            Directory.Delete(vaultDirectory, recursive: false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task<FileStream> AcquireVaultFilesystemLockAsync(Guid vaultId, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("Identifiers are required.", nameof(vaultId));
        var vaultDirectory = Path.Combine(_root, vaultId.ToString("N"));
        Directory.CreateDirectory(vaultDirectory);
        var lockPath = Path.Combine(vaultDirectory, LockFileName);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                    bufferSize: 1, FileOptions.Asynchronous);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private string ContentDirectory(Guid vaultId, Guid contentId)
    {
        if (vaultId == Guid.Empty || contentId == Guid.Empty) throw new ArgumentException("Identifiers are required.");
        return Path.Combine(_root, vaultId.ToString("N"), contentId.ToString("N"));
    }

    private static string ChunkPath(string directory, int index) =>
        Path.Combine(directory, index.ToString("D6", CultureInfo.InvariantCulture) + Extension);

    private static void RequireIndex(int index)
    {
        if (index is < 0 or >= DocumentContentLimits.MaximumChunks) throw new DocumentContentInvalidException("The chunk index is out of range.");
    }

    private static void RemoveTemporaryFiles(string directory, CancellationToken cancellationToken)
    {
        foreach (var temporary in Directory.EnumerateFiles(directory, "*.tmp", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(temporary);
        }
    }

    private static async Task<ChunkWriteOutcome> SameAsync(string path, ReadOnlyMemory<byte> chunk, CancellationToken cancellationToken)
    {
        var existing = await File.ReadAllBytesAsync(path, cancellationToken);
        if (!existing.AsSpan().SequenceEqual(chunk.Span)) throw new DocumentContentConflictException();
        return ChunkWriteOutcome.AlreadyPresent;
    }

    private static string EndWithSeparator(string path) => path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
}
