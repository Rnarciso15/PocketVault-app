// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Documents;

/// <summary>
/// Os `.pvdoc` no dispositivo: escrita atómica, leitura em fluxo, e varrimento do que sobrou.
/// </summary>
/// <remarks>
/// <para><b>Escrita.</b> Um `.pvdoc.partial` bloco a bloco, um único <c>FlushFileBuffers</c> no fim e
/// um <c>rename</c>: a atomicidade vem do rename, não do flush.</para>
///
/// <para><b>Pasta repartida:</b> `documents/&lt;dois primeiros hex&gt;/&lt;id&gt;.pvdoc`, criada à primeira escrita.</para>
///
/// <para><b>Chave do cofre:</b> <see cref="VaultAccess.VaultKey"/> é um <c>span</c> e não atravessa
/// <c>await</c>; guarda-se uma cópia zerada no <c>finally</c>. O guarda de revogação corre antes de
/// cada leitura, limitando a janela a um bloco.</para>
/// </remarks>
public sealed class DocumentContentStore : IDocumentContentStore
{
    private const string ContentExtension = ".pvdoc";
    private const string PartialSuffix = ContentExtension + ".partial";

    private readonly string _root;
    private readonly ICryptoService _crypto;

    public DocumentContentStore(string root, ICryptoService crypto)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
    }

    public string Root => _root;

    public async Task<StoredDocumentContent> WriteAsync(VaultAccess access, Guid documentId, Stream plaintext,
        long totalPlaintextBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(plaintext);
        if (documentId == Guid.Empty) throw new ArgumentException("O documento tem de estar identificado.", nameof(documentId));
        if (totalPlaintextBytes < 0) throw new ArgumentOutOfRangeException(nameof(totalPlaintextBytes));
        if (totalPlaintextBytes > DocumentPolicy.MaximumBytes)
            throw new ArgumentOutOfRangeException(nameof(totalPlaintextBytes),
                $"O documento tem {totalPlaintextBytes} bytes e o limite é {DocumentPolicy.MaximumBytes}.");

        // O tamanho entra nos dados autenticados de todos os blocos: confere-se já, antes de cifrar.
        if (plaintext.CanSeek && plaintext.Length - plaintext.Position != totalPlaintextBytes)
            throw new ArgumentException("O tamanho anunciado não é o do fluxo de origem.", nameof(totalPlaintextBytes));

        access.ThrowIfRevoked();
        var identity = VaultDocumentIdentity.ForNewContent(access.Header.VaultId, documentId, DocumentPolicy.ContentSchemaVersion);
        var final = PathFor(identity.ContentId);
        var partial = final + ".partial";
        Directory.CreateDirectory(Path.GetDirectoryName(final)!);

        var vaultKey = access.VaultKey.ToArray();
        try
        {
            DocumentContentHeader header;
            long ciphertextBytes;

            // CreateNew: um temporário já existente é sinal de erro e não se escreve por cima.
            var destination = new FileStream(partial, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.None, bufferSize: 64 * 1024, FileOptions.Asynchronous);
            await using (destination.ConfigureAwait(false))
            {
                var guarded = new RevocationGuardStream(plaintext, access);
                header = await PvDocFormat.WriteAsync(guarded, destination, vaultKey, identity,
                    totalPlaintextBytes, _crypto, progress, cancellationToken).ConfigureAwait(false);

                ciphertextBytes = destination.Length;
                destination.Flush(flushToDisk: true);
            }

            // Barreira: não promover conteúdo cifrado sob uma chave entretanto zerada.
            access.ThrowIfRevoked();
            File.Move(partial, final);
            return new StoredDocumentContent(documentId, identity.ContentId, header, ciphertextBytes);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    public async Task<StoredDocumentContent> ReencryptAsync(VaultAccess access, DocumentMetadata document,
        Guid destinationDocumentId, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(document);
        document.Validate();
        if (destinationDocumentId == Guid.Empty || destinationDocumentId == document.DocumentId)
            throw new ArgumentException("A re-cifra exige uma nova identidade de documento.", nameof(destinationDocumentId));

        access.ThrowIfRevoked();
        var destinationIdentity = VaultDocumentIdentity.ForNewContent(access.Header.VaultId, destinationDocumentId,
            DocumentPolicy.ContentSchemaVersion);
        var final = PathFor(destinationIdentity.ContentId);
        var partial = final + ".partial";
        Directory.CreateDirectory(Path.GetDirectoryName(final)!);
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var source = OpenForReading(document.ContentId);
            await using (source.ConfigureAwait(false))
            {
                var guarded = new RevocationGuardStream(source, access);
                var sourceIdentity = Identity(access, document.DocumentId, document.ContentId);
                var sourceHeader = await PvDocFormat.ReadHeaderAsync(guarded, vaultKey, sourceIdentity, _crypto, cancellationToken)
                    .ConfigureAwait(false);
                if (sourceHeader.TotalChunks != document.TotalChunks || sourceHeader.TotalPlaintextBytes != document.SizeBytes
                    || !CryptographicOperations.FixedTimeEquals(sourceHeader.PlaintextSha256, document.ContentSha256))
                    throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                        "O ficheiro cifrado não corresponde aos metadados do documento.");

                source.Position = 0;
                DocumentContentHeader header;
                long ciphertextBytes;
                await using (var destination = new FileStream(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    bufferSize: 64 * 1024, FileOptions.Asynchronous))
                {
                    header = await PvDocFormat.ReencryptAsync(guarded, destination, vaultKey, sourceIdentity,
                        destinationIdentity, _crypto, progress, cancellationToken).ConfigureAwait(false);
                    ciphertextBytes = destination.Length;
                    destination.Flush(flushToDisk: true);
                }
                access.ThrowIfRevoked();
                File.Move(partial, final);
                return new StoredDocumentContent(destinationDocumentId, destinationIdentity.ContentId, header, ciphertextBytes);
            }
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    public async Task<DocumentContentHeader> ReadHeaderAsync(VaultAccess access, Guid documentId, Guid contentId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var source = OpenForReading(contentId);
            await using (source.ConfigureAwait(false))
            {
                var guarded = new RevocationGuardStream(source, access);
                return await PvDocFormat.ReadHeaderAsync(guarded, vaultKey,
                    Identity(access, documentId, contentId), _crypto, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    public async Task StreamEncryptedPartsAsync(VaultAccess access, DocumentMetadata document,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task> consumeHeader,
        Func<int, ReadOnlyMemory<byte>, CancellationToken, Task> consumeChunk,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(consumeHeader);
        ArgumentNullException.ThrowIfNull(consumeChunk);
        document.Validate();
        access.ThrowIfRevoked();

        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var source = OpenForReading(document.ContentId);
            await using (source.ConfigureAwait(false))
            {
                var identity = Identity(access, document.DocumentId, document.ContentId);
                var guarded = new RevocationGuardStream(source, access);
                var header = await PvDocFormat.ReadHeaderAsync(guarded, vaultKey, identity, _crypto, cancellationToken).ConfigureAwait(false);
                if (header.TotalChunks != document.TotalChunks
                    || header.TotalPlaintextBytes != document.SizeBytes
                    || !CryptographicOperations.FixedTimeEquals(header.PlaintextSha256, document.ContentSha256))
                    throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                        "O ficheiro cifrado não corresponde aos metadados do documento.");

                // Mesmo descritor (FileShare.Read) na verificação e na leitura: ninguém pode trocar o ficheiro entre ambas.
                source.Position = 0;
                await PvDocFormat.StreamEncryptedHeaderAndChunksAsync(guarded, header.TotalChunks,
                    consumeHeader, consumeChunk, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    public async Task RestoreEncryptedPartsAsync(VaultAccess access, DocumentMetadata document, ReadOnlyMemory<byte> encryptedHeader,
        Func<int, CancellationToken, Task<byte[]>> readChunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(readChunk);
        document.Validate();
        access.ThrowIfRevoked();
        var final = PathFor(document.ContentId);
        if (File.Exists(final)) throw new DocumentContentAlreadyExistsException(document.ContentId);
        Directory.CreateDirectory(Path.GetDirectoryName(final)!);
        var temporary = final + ".restore-" + new Guid(RandomNumberGenerator.GetBytes(16)).ToString("N");
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                64 * 1024, FileOptions.Asynchronous))
            {
                await PvDocFormat.WriteEncryptedHeaderAndChunksAsync(destination, encryptedHeader, document.TotalChunks,
                    readChunk, cancellationToken).ConfigureAwait(false);
                destination.Flush(flushToDisk: true);
            }

            await using (var source = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var guarded = new RevocationGuardStream(source, access);
                var identity = Identity(access, document.DocumentId, document.ContentId);
                var header = await PvDocFormat.ReadHeaderAsync(guarded, vaultKey, identity, _crypto, cancellationToken).ConfigureAwait(false);
                if (header.TotalChunks != document.TotalChunks || header.TotalPlaintextBytes != document.SizeBytes
                    || !CryptographicOperations.FixedTimeEquals(header.PlaintextSha256, document.ContentSha256))
                    throw new DocumentInconsistencyException(document.DocumentId, document.ContentId,
                        "O conteúdo remoto não corresponde aos metadados do documento.");
                await PvDocFormat.ReadContentAsync(guarded, Stream.Null, vaultKey, identity, header, _crypto,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            access.ThrowIfRevoked();
            File.Move(temporary, final);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    public async Task ReadAsync(VaultAccess access, Guid documentId, Guid contentId, Stream destination,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(destination);
        access.ThrowIfRevoked();
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var identity = Identity(access, documentId, contentId);
            var source = OpenForReading(contentId);
            await using (source.ConfigureAwait(false))
            {
                var guarded = new RevocationGuardStream(source, access);
                var header = await PvDocFormat.ReadHeaderAsync(guarded, vaultKey, identity, _crypto, cancellationToken).ConfigureAwait(false);
                await PvDocFormat.ReadContentAsync(guarded, destination, vaultKey, identity, header, _crypto, progress, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    private static VaultDocumentIdentity Identity(VaultAccess access, Guid documentId, Guid contentId) =>
        new(access.Header.VaultId, documentId, contentId, DocumentPolicy.ContentSchemaVersion);

    private FileStream OpenForReading(Guid contentId)
    {
        var path = PathFor(contentId);
        if (!File.Exists(path)) throw new DocumentContentMissingException(contentId);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
    }

    public bool Exists(Guid contentId) => File.Exists(PathFor(contentId));

    /// <summary>Apaga o ficheiro de um conteúdo. Chama-se depois de a linha ter desaparecido.</summary>
    public bool Delete(Guid contentId)
    {
        var path = PathFor(contentId);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public IReadOnlyDictionary<Guid, long> ListContent()
    {
        var present = new Dictionary<Guid, long>();
        if (!Directory.Exists(_root)) return present;

        foreach (var path in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.EndsWith(ContentExtension, StringComparison.OrdinalIgnoreCase)) continue;
            if (!Guid.TryParseExact(name[..^ContentExtension.Length], "N", out var contentId)) continue;
            present[contentId] = new FileInfo(path).Length;
        }
        return present;
    }

    /// <summary>
    /// Apaga os `.pvdoc` que nenhuma linha referencia, e mais nada.
    /// </summary>
    /// <remarks>
    /// Os `.partial` ficam: o varrimento corre com o cofre aberto e pode haver uma importação em curso.
    /// <b>Idempotente</b>; uma falha não impede as restantes e o resto é tentado na sessão seguinte.
    /// </remarks>
    /// <param name="referenced">Conteúdos que uma leitura <b>completa</b> das linhas encontrou.</param>
    /// <param name="tidyEmptyShards">
    /// Apagar as pastas de repartição vazias. Só quando não há escritas a decorrer (restauro, cofre
    /// fechado): numa sessão viva a pasta de uma escrita está vazia entre o <c>CreateDirectory</c> e o ficheiro.
    /// </param>
    public DocumentSweepReport SweepOrphans(DocumentReferenceSnapshot referenced, bool tidyEmptyShards = false)
    {
        ArgumentNullException.ThrowIfNull(referenced);
        if (!Directory.Exists(_root)) return DocumentSweepReport.Empty;

        var orphans = new List<Guid>();
        var failures = new List<string>();

        foreach (var path in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(path);
            // A exclusão dos `.partial` é explícita, não uma consequência do sufixo.
            if (name.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.EndsWith(ContentExtension, StringComparison.OrdinalIgnoreCase)) continue;

            // Um `.pvdoc` cujo nome não seja um identificador não é nosso.
            if (!Guid.TryParseExact(name[..^ContentExtension.Length], "N", out var contentId)) continue;
            if (referenced.Contains(contentId)) continue;
            if (TryDelete(path, failures)) orphans.Add(contentId);
        }

        if (tidyEmptyShards) RemoveEmptyShards(failures);
        return new DocumentSweepReport(orphans, failures);
    }

    private void RemoveEmptyShards(List<string> failures)
    {
        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            var name = Path.GetFileName(directory);
            if (name.Length != 2) continue;
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            catch (IOException) { failures.Add(name); }
            catch (UnauthorizedAccessException) { failures.Add(name); }
        }
    }

    private string PathFor(Guid contentId)
    {
        if (contentId == Guid.Empty) throw new ArgumentException("O conteúdo tem de estar identificado.", nameof(contentId));
        var name = contentId.ToString("N");
        return Path.Combine(_root, name[..2], name + ContentExtension);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool TryDelete(string path, List<string> failures)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException) { failures.Add(Path.GetFileName(path)); return false; }
        catch (UnauthorizedAccessException) { failures.Add(Path.GetFileName(path)); return false; }
    }
}

/// <summary>
/// Um fluxo que pergunta se o cofre ainda existe antes de cada leitura.
/// </summary>
/// <remarks>Vive aqui e não no formato: o formato lê um bloco por iteração, logo guardar a origem verifica a revogação antes de cada bloco sem o formato conhecer o cofre.</remarks>
internal sealed class RevocationGuardStream : Stream
{
    private readonly Stream _inner;
    private readonly VaultAccess _access;

    public RevocationGuardStream(Stream inner, VaultAccess access)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _access = access ?? throw new ArgumentNullException(nameof(access));
    }

    public override bool CanRead => _inner.CanRead;
    public override bool CanSeek => _inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => _inner.Length;

    public override long Position
    {
        get => _inner.Position;
        set => _inner.Position = value;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        _access.ThrowIfRevoked();
        return _inner.Read(buffer, offset, count);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _access.ThrowIfRevoked();
        return _inner.ReadAsync(buffer, cancellationToken);
    }

    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
    public override void Flush() => _inner.Flush();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    // Não é dono do fluxo interior: quem o abriu é que o fecha.
    protected override void Dispose(bool disposing) { }
}
