// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.Infrastructure.Documents;

/// <summary>
/// O ficheiro `.pvdoc`: um cabeçalho cifrado e uma sequência de blocos cifrados.
/// </summary>
/// <remarks>
/// Tudo em fluxo: um documento nunca existe inteiro em memória, nem em claro nem cifrado.
///
/// A chave do conteúdo deriva do VEK por HKDF com um salt aleatório guardado no cabeçalho, que por
/// sua vez é cifrado com o VEK (tem de ser legível antes de existir chave de conteúdo).
///
/// O AAD de cada bloco inclui cofre, documento, conteúdo, índice, total de blocos e tamanho total:
/// é isso que impede reordenar, truncar e transplantar.
/// </remarks>
public static class PvDocFormat
{
    private static readonly byte[] Magic = "PVDOC\0"u8.ToArray();
    public const byte FormatVersion = 1;
    private const int LengthPrefixSize = 4;

    /// <summary>Contexto do HKDF. Muda se o esquema de derivação mudar, e nunca de outra forma.</summary>
    private static readonly byte[] DerivationLabel = "pocketvault/document/v1"u8.ToArray();

    /// <summary>
    /// Deriva a chave de um conteúdo.
    /// </summary>
    /// <remarks>O `contentId` entra na derivação e não só no AAD: um `.pvdoc` transplantado falha por duas razões independentes (chave e AAD).</remarks>
    public static byte[] DeriveContentKey(ReadOnlySpan<byte> vaultKey, Guid vaultId, Guid documentId, Guid contentId, ReadOnlySpan<byte> salt)
    {
        if (vaultKey.Length != AesGcmCryptoService.KeySize)
            throw new ArgumentException("A chave do cofre tem de ter 32 bytes.", nameof(vaultKey));

        Span<byte> info = stackalloc byte[DerivationLabel.Length + 48];
        DerivationLabel.CopyTo(info);
        vaultId.TryWriteBytes(info[DerivationLabel.Length..], bigEndian: true, out _);
        documentId.TryWriteBytes(info[(DerivationLabel.Length + 16)..], bigEndian: true, out _);
        contentId.TryWriteBytes(info[(DerivationLabel.Length + 32)..], bigEndian: true, out _);

        var key = new byte[AesGcmCryptoService.KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, key, salt, info);
        return key;
    }

    /// <summary>
    /// Os dados autenticados de um bloco.
    /// </summary>
    /// <remarks>
    /// Cada campo fecha uma porta: cofre (transplante entre cofres), documento e conteúdo (trocar um
    /// pelo outro), índice (reordenar), total de blocos e tamanho (cortar o fim).
    /// </remarks>
    public static byte[] ChunkAssociatedData(Guid vaultId, Guid documentId, Guid contentId, int chunkIndex, int totalChunks, long totalPlaintextBytes)
    {
        var aad = new byte[16 + 16 + 16 + 4 + 4 + 8];
        vaultId.TryWriteBytes(aad.AsSpan(0, 16), bigEndian: true, out _);
        documentId.TryWriteBytes(aad.AsSpan(16, 16), bigEndian: true, out _);
        contentId.TryWriteBytes(aad.AsSpan(32, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteInt32BigEndian(aad.AsSpan(48, 4), chunkIndex);
        BinaryPrimitives.WriteInt32BigEndian(aad.AsSpan(52, 4), totalChunks);
        BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(56, 8), totalPlaintextBytes);
        return aad;
    }

    /// <summary>Os dados autenticados do cabeçalho: o cofre, o documento e o conteúdo.</summary>
    public static byte[] HeaderAssociatedData(Guid vaultId, Guid documentId, Guid contentId)
    {
        var aad = new byte[48];
        vaultId.TryWriteBytes(aad.AsSpan(0, 16), bigEndian: true, out _);
        documentId.TryWriteBytes(aad.AsSpan(16, 16), bigEndian: true, out _);
        contentId.TryWriteBytes(aad.AsSpan(32, 16), bigEndian: true, out _);
        return aad;
    }

    /// <summary>
    /// Escreve um `.pvdoc` a partir de um fluxo em claro.
    /// </summary>
    /// <remarks>O tamanho total tem de ser conhecido antes do primeiro bloco (entra no AAD de todos); o SHA-256 calcula-se à passagem.</remarks>
    public static async Task<DocumentContentHeader> WriteAsync(
        Stream plaintext, Stream destination, ReadOnlyMemory<byte> vaultKey, VaultDocumentIdentity identity,
        long totalPlaintextBytes, ICryptoService crypto, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(crypto);
        if (totalPlaintextBytes < 0) throw new ArgumentOutOfRangeException(nameof(totalPlaintextBytes));
        if (totalPlaintextBytes > DocumentPolicy.MaximumBytes)
            throw new ArgumentOutOfRangeException(nameof(totalPlaintextBytes),
                $"O documento tem {totalPlaintextBytes} bytes e o limite é {DocumentPolicy.MaximumBytes}.");

        var totalChunks = DocumentPolicy.ChunkCountFor(totalPlaintextBytes);
        var salt = RandomNumberGenerator.GetBytes(32);
        byte[]? contentKey = null;
        var buffer = new byte[DocumentPolicy.ChunkSize];
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        try
        {
            contentKey = DeriveContentKey(vaultKey.Span, identity.VaultId, identity.DocumentId, identity.ContentId, salt);

            // O cabeçalho é escrito com o hash por calcular e reescrito no fim (o destino tem de permitir procurar).
            if (!destination.CanSeek)
                throw new ArgumentException("A escrita de um .pvdoc precisa de um destino que permita procurar.", nameof(destination));

            var placeholder = new DocumentContentHeader(identity.DocumentId, identity.ContentId, totalChunks,
                DocumentPolicy.ChunkSize, totalPlaintextBytes, new byte[32], salt);
            var headerStart = destination.Position;
            await WriteHeaderAsync(destination, placeholder, vaultKey, identity, crypto, cancellationToken).ConfigureAwait(false);
            var headerLength = destination.Position - headerStart;

            long written = 0;
            for (var index = 0; index < totalChunks; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var wanted = (int)Math.Min(DocumentPolicy.ChunkSize, totalPlaintextBytes - written);
                await ReadExactlyAsync(plaintext, buffer.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
                digest.AppendData(buffer.AsSpan(0, wanted));

                var aad = ChunkAssociatedData(identity.VaultId, identity.DocumentId, identity.ContentId, index, totalChunks, totalPlaintextBytes);
                var context = new EnvelopeContext(EnvelopePurpose.VaultDocumentChunk, identity.ContentId,
                    identity.SchemaVersion, identity.ContentId, identity.VaultId);
                var encoded = CryptoEnvelopeCodec.Serialize(crypto.Encrypt(buffer.AsSpan(0, wanted), contentKey, context, aad));
                await WriteLengthPrefixedAsync(destination, encoded, cancellationToken).ConfigureAwait(false);

                written += wanted;
                progress?.Report(written);
            }

            var header = placeholder with { PlaintextSha256 = digest.GetHashAndReset() };
            var end = destination.Position;
            destination.Position = headerStart;
            var rewrittenLength = await WriteHeaderAsync(destination, header, vaultKey, identity, crypto, cancellationToken).ConfigureAwait(false);
            if (rewrittenLength != headerLength)
                throw new DocumentFormatException("O cabeçalho mudou de tamanho ao ser reescrito.");
            destination.Position = end;

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            return header;
        }
        finally
        {
            if (contentKey is not null) CryptographicOperations.ZeroMemory(contentKey);
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>Autentica e recifra cada bloco de uma moldura para uma identidade nova.</summary>
    /// <remarks>O plaintext vive apenas no buffer de um bloco e é limpo antes de avançar.</remarks>
    public static async Task<DocumentContentHeader> ReencryptAsync(Stream source, Stream destination,
        ReadOnlyMemory<byte> vaultKey, VaultDocumentIdentity sourceIdentity, VaultDocumentIdentity destinationIdentity,
        ICryptoService crypto, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(crypto);
        if (!destination.CanSeek)
            throw new ArgumentException("A escrita de um .pvdoc precisa de um destino que permita procurar.", nameof(destination));

        var sourceHeader = await ReadHeaderAsync(source, vaultKey, sourceIdentity, crypto, cancellationToken).ConfigureAwait(false);
        var salt = RandomNumberGenerator.GetBytes(32);
        var destinationHeader = new DocumentContentHeader(destinationIdentity.DocumentId, destinationIdentity.ContentId,
            sourceHeader.TotalChunks, sourceHeader.ChunkSize, sourceHeader.TotalPlaintextBytes,
            sourceHeader.PlaintextSha256.ToArray(), salt);
        byte[]? sourceKey = null;
        byte[]? destinationKey = null;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            sourceKey = DeriveContentKey(vaultKey.Span, sourceIdentity.VaultId, sourceIdentity.DocumentId,
                sourceIdentity.ContentId, sourceHeader.ContentKeySalt);
            destinationKey = DeriveContentKey(vaultKey.Span, destinationIdentity.VaultId, destinationIdentity.DocumentId,
                destinationIdentity.ContentId, destinationHeader.ContentKeySalt);
            await WriteHeaderAsync(destination, destinationHeader, vaultKey, destinationIdentity, crypto, cancellationToken).ConfigureAwait(false);

            long produced = 0;
            for (var index = 0; index < sourceHeader.TotalChunks; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var encoded = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
                byte[]? plaintext = null;
                try
                {
                    var envelope = CryptoEnvelopeCodec.Deserialize(encoded, sourceIdentity.VaultId);
                    var sourceContext = new EnvelopeContext(EnvelopePurpose.VaultDocumentChunk, sourceIdentity.ContentId,
                        sourceIdentity.SchemaVersion, sourceIdentity.ContentId, sourceIdentity.VaultId);
                    if (envelope.Context != sourceContext) throw new DocumentFormatException($"O bloco {index} não é deste documento.");
                    var sourceAad = ChunkAssociatedData(sourceIdentity.VaultId, sourceIdentity.DocumentId, sourceIdentity.ContentId,
                        index, sourceHeader.TotalChunks, sourceHeader.TotalPlaintextBytes);
                    plaintext = crypto.Decrypt(envelope, sourceKey, sourceAad);
                    digest.AppendData(plaintext);
                    var destinationAad = ChunkAssociatedData(destinationIdentity.VaultId, destinationIdentity.DocumentId,
                        destinationIdentity.ContentId, index, destinationHeader.TotalChunks, destinationHeader.TotalPlaintextBytes);
                    var destinationContext = new EnvelopeContext(EnvelopePurpose.VaultDocumentChunk, destinationIdentity.ContentId,
                        destinationIdentity.SchemaVersion, destinationIdentity.ContentId, destinationIdentity.VaultId);
                    var reencrypted = CryptoEnvelopeCodec.Serialize(crypto.Encrypt(plaintext, destinationKey, destinationContext, destinationAad));
                    await WriteLengthPrefixedAsync(destination, reencrypted, cancellationToken).ConfigureAwait(false);
                    produced += plaintext.Length;
                    progress?.Report(produced);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(encoded);
                    if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
                }
            }

            if (produced != sourceHeader.TotalPlaintextBytes
                || !CryptographicOperations.FixedTimeEquals(digest.GetHashAndReset(), sourceHeader.PlaintextSha256))
                throw new DocumentFormatException("O conteúdo re-cifrado não corresponde ao resumo declarado.");
            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            return destinationHeader;
        }
        finally
        {
            if (sourceKey is not null) CryptographicOperations.ZeroMemory(sourceKey);
            if (destinationKey is not null) CryptographicOperations.ZeroMemory(destinationKey);
        }
    }

    private static async Task<long> WriteHeaderAsync(Stream destination, DocumentContentHeader header,
        ReadOnlyMemory<byte> vaultKey, VaultDocumentIdentity identity, ICryptoService crypto, CancellationToken cancellationToken)
    {
        var start = destination.Position;
        await destination.WriteAsync(Magic, cancellationToken).ConfigureAwait(false);
        await destination.WriteAsync(new byte[] { FormatVersion, 0 }, cancellationToken).ConfigureAwait(false);

        var context = new EnvelopeContext(EnvelopePurpose.VaultDocumentHeader, identity.ContentId,
            identity.SchemaVersion, identity.ContentId, identity.VaultId);
        var aad = HeaderAssociatedData(identity.VaultId, identity.DocumentId, identity.ContentId);
        var encoded = CryptoEnvelopeCodec.Serialize(crypto.Encrypt(SerializeHeader(header), vaultKey.Span, context, aad));
        await WriteLengthPrefixedAsync(destination, encoded, cancellationToken).ConfigureAwait(false);
        return destination.Position - start;
    }

    /// <summary>Lê e autentica o cabeçalho, sem tocar nos blocos.</summary>
    public static async Task<DocumentContentHeader> ReadHeaderAsync(
        Stream source, ReadOnlyMemory<byte> vaultKey, VaultDocumentIdentity identity, ICryptoService crypto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(crypto);

        var preamble = new byte[Magic.Length + 2];
        await ReadExactlyAsync(source, preamble, cancellationToken).ConfigureAwait(false);
        if (!preamble.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new DocumentFormatException("Isto não é um ficheiro .pvdoc.");
        if (preamble[Magic.Length] != FormatVersion)
            throw new DocumentFormatException($"Formato .pvdoc versão {preamble[Magic.Length]}, e esta versão lê a {FormatVersion}.");

        // O byte reservado tem de ser zero: um byte não verificado serve de canal a quem escreva o ficheiro.
        if (preamble[Magic.Length + 1] != 0)
            throw new DocumentFormatException("O byte reservado do cabeçalho não é zero.");

        var encoded = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
        var envelope = CryptoEnvelopeCodec.Deserialize(encoded, identity.VaultId);
        var expected = new EnvelopeContext(EnvelopePurpose.VaultDocumentHeader, identity.ContentId,
            identity.SchemaVersion, identity.ContentId, identity.VaultId);
        if (envelope.Context != expected) throw new DocumentFormatException("O cabeçalho não é deste documento.");

        var aad = HeaderAssociatedData(identity.VaultId, identity.DocumentId, identity.ContentId);
        var header = DeserializeHeader(crypto.Decrypt(envelope, vaultKey.Span, aad));

        if (header.DocumentId != identity.DocumentId || header.ContentId != identity.ContentId)
            throw new DocumentFormatException("O cabeçalho identifica outro documento.");
        if (header.ChunkSize <= 0 || header.TotalChunks < 0 || header.TotalPlaintextBytes < 0)
            throw new DocumentFormatException("O cabeçalho tem valores impossíveis.");
        if (header.TotalChunks != DocumentPolicy.ChunkCountFor(header.TotalPlaintextBytes))
            throw new DocumentFormatException("O número de blocos não corresponde ao tamanho declarado.");
        return header;
    }

    /// <summary>
    /// Lê a moldura cifrada para a transportar sem decifrar nenhum bloco.
    /// </summary>
    /// <remarks>
    /// <paramref name="expectedChunks"/> vem de um cabeçalho já autenticado; esta rotina só preserva o
    /// enquadramento, limita alocações e recusa truncados ou com dados a mais.
    /// </remarks>
    public static async Task<byte[]> ReadEncryptedHeaderAndChunksAsync(Stream source, int expectedChunks,
        Func<int, ReadOnlyMemory<byte>, CancellationToken, Task> consumeChunk,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(consumeChunk);
        if (expectedChunks is < 0 or > 250) throw new ArgumentOutOfRangeException(nameof(expectedChunks));

        var preamble = new byte[Magic.Length + 2];
        await ReadExactlyAsync(source, preamble, cancellationToken).ConfigureAwait(false);
        if (!preamble.AsSpan(0, Magic.Length).SequenceEqual(Magic) || preamble[Magic.Length] != FormatVersion
            || preamble[Magic.Length + 1] != 0)
            throw new DocumentFormatException("A moldura .pvdoc não é reconhecida.");

        var header = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
        try
        {
            for (var index = 0; index < expectedChunks; index++)
            {
                var chunk = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
                try { await consumeChunk(index, chunk, cancellationToken).ConfigureAwait(false); }
                finally { CryptographicOperations.ZeroMemory(chunk); }
            }
            var extra = new byte[1];
            if (await source.ReadAsync(extra, cancellationToken).ConfigureAwait(false) != 0)
                throw new DocumentFormatException("O ficheiro tem blocos a mais.");
            return header;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(header);
            throw;
        }
    }

    /// <summary>
    /// Entrega primeiro o cabeçalho cifrado e depois cada bloco, mantendo a moldura original.
    /// </summary>
    /// <remarks>
    /// <paramref name="expectedChunks"/> tem de vir de uma leitura autenticada. Os buffers são zerados
    /// quando o consumidor termina, que não deve guardar os <see cref="ReadOnlyMemory{T}"/>.
    /// </remarks>
    public static async Task StreamEncryptedHeaderAndChunksAsync(Stream source, int expectedChunks,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task> consumeHeader,
        Func<int, ReadOnlyMemory<byte>, CancellationToken, Task> consumeChunk,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(consumeHeader);
        ArgumentNullException.ThrowIfNull(consumeChunk);
        if (expectedChunks is < 0 or > 250) throw new ArgumentOutOfRangeException(nameof(expectedChunks));

        var preamble = new byte[Magic.Length + 2];
        await ReadExactlyAsync(source, preamble, cancellationToken).ConfigureAwait(false);
        if (!preamble.AsSpan(0, Magic.Length).SequenceEqual(Magic) || preamble[Magic.Length] != FormatVersion
            || preamble[Magic.Length + 1] != 0)
            throw new DocumentFormatException("A moldura .pvdoc não é reconhecida.");

        var header = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
        try
        {
            await consumeHeader(header, cancellationToken).ConfigureAwait(false);
            for (var index = 0; index < expectedChunks; index++)
            {
                var chunk = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
                try { await consumeChunk(index, chunk, cancellationToken).ConfigureAwait(false); }
                finally { CryptographicOperations.ZeroMemory(chunk); }
            }
            var extra = new byte[1];
            if (await source.ReadAsync(extra, cancellationToken).ConfigureAwait(false) != 0)
                throw new DocumentFormatException("O ficheiro tem blocos a mais.");
        }
        finally { CryptographicOperations.ZeroMemory(header); }
    }

    /// <summary>Escreve uma moldura cifrada recebida por blocos, sem a decifrar.</summary>
    public static async Task WriteEncryptedHeaderAndChunksAsync(Stream destination, ReadOnlyMemory<byte> encryptedHeader,
        int expectedChunks, Func<int, CancellationToken, Task<byte[]>> readChunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(readChunk);
        if (expectedChunks is < 1 or > 250) throw new ArgumentOutOfRangeException(nameof(expectedChunks));
        if (encryptedHeader.Length is < 1 or > 1024) throw new DocumentFormatException("O cabeçalho cifrado tem tamanho impossível.");

        await destination.WriteAsync(Magic, cancellationToken).ConfigureAwait(false);
        await destination.WriteAsync(new byte[] { FormatVersion, 0 }, cancellationToken).ConfigureAwait(false);
        await WriteLengthPrefixedAsync(destination, encryptedHeader.ToArray(), cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < expectedChunks; index++)
        {
            var chunk = await readChunk(index, cancellationToken).ConfigureAwait(false);
            try
            {
                if (chunk.Length is < 1 or > DocumentPolicy.ChunkSize + 4096)
                    throw new DocumentFormatException("Um bloco recebido tem tamanho impossível.");
                await WriteLengthPrefixedAsync(destination, chunk, cancellationToken).ConfigureAwait(false);
            }
            finally { CryptographicOperations.ZeroMemory(chunk); }
        }
    }

    /// <summary>
    /// Lê o conteúdo, bloco a bloco, para um fluxo de saída.
    /// </summary>
    /// <remarks>Conta os blocos e confere o SHA-256 no fim: a autenticação por bloco não vê a falta de blocos no fim.</remarks>
    public static async Task ReadContentAsync(
        Stream source, Stream destination, ReadOnlyMemory<byte> vaultKey, VaultDocumentIdentity identity,
        DocumentContentHeader header, ICryptoService crypto, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(header);
        byte[]? contentKey = null;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            contentKey = DeriveContentKey(vaultKey.Span, identity.VaultId, identity.DocumentId, identity.ContentId, header.ContentKeySalt);
            long produced = 0;

            for (var index = 0; index < header.TotalChunks; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] encoded;
                try
                {
                    encoded = await ReadLengthPrefixedAsync(source, cancellationToken).ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    throw new DocumentFormatException($"O ficheiro acaba no bloco {index} de {header.TotalChunks}.");
                }

                var envelope = CryptoEnvelopeCodec.Deserialize(encoded, identity.VaultId);
                var expected = new EnvelopeContext(EnvelopePurpose.VaultDocumentChunk, identity.ContentId,
                    identity.SchemaVersion, identity.ContentId, identity.VaultId);
                if (envelope.Context != expected) throw new DocumentFormatException($"O bloco {index} não é deste documento.");

                var aad = ChunkAssociatedData(identity.VaultId, identity.DocumentId, identity.ContentId, index, header.TotalChunks, header.TotalPlaintextBytes);
                var plaintext = crypto.Decrypt(envelope, contentKey, aad);
                try
                {
                    digest.AppendData(plaintext);
                    await destination.WriteAsync(plaintext, cancellationToken).ConfigureAwait(false);
                    produced += plaintext.Length;
                    progress?.Report(produced);
                }
                finally { CryptographicOperations.ZeroMemory(plaintext); }
            }

            if (produced != header.TotalPlaintextBytes)
                throw new DocumentFormatException("O conteúdo lido não tem o tamanho declarado.");
            if (!CryptographicOperations.FixedTimeEquals(digest.GetHashAndReset(), header.PlaintextSha256))
                throw new DocumentFormatException("O conteúdo não corresponde ao resumo declarado.");

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (contentKey is not null) CryptographicOperations.ZeroMemory(contentKey);
        }
    }

    private static byte[] SerializeHeader(DocumentContentHeader header)
    {
        var bytes = new byte[16 + 16 + 4 + 4 + 8 + 32 + 32];
        header.DocumentId.TryWriteBytes(bytes.AsSpan(0, 16), bigEndian: true, out _);
        header.ContentId.TryWriteBytes(bytes.AsSpan(16, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(32, 4), header.TotalChunks);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(36, 4), header.ChunkSize);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(40, 8), header.TotalPlaintextBytes);
        header.PlaintextSha256.CopyTo(bytes, 48);
        header.ContentKeySalt.CopyTo(bytes, 80);
        return bytes;
    }

    private static DocumentContentHeader DeserializeHeader(byte[] bytes)
    {
        if (bytes.Length != 112) throw new DocumentFormatException("O cabeçalho não tem o tamanho esperado.");
        return new DocumentContentHeader(
            new Guid(bytes.AsSpan(0, 16), bigEndian: true),
            new Guid(bytes.AsSpan(16, 16), bigEndian: true),
            BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(32, 4)),
            BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(36, 4)),
            BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(40, 8)),
            bytes.AsSpan(48, 32).ToArray(),
            bytes.AsSpan(80, 32).ToArray());
    }

    private static async Task WriteLengthPrefixedAsync(Stream destination, byte[] payload, CancellationToken cancellationToken)
    {
        var prefix = new byte[LengthPrefixSize];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, payload.Length);
        await destination.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);
        await destination.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadLengthPrefixedAsync(Stream source, CancellationToken cancellationToken)
    {
        var prefix = new byte[LengthPrefixSize];
        await ReadExactlyAsync(source, prefix, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);

        // Não alocar por um comprimento absurdo (quem escreveu o ficheiro decidiria a memória).
        if (length <= 0 || length > DocumentPolicy.ChunkSize + 4096)
            throw new DocumentFormatException("O ficheiro declara um bloco de tamanho impossível.");

        var payload = new byte[length];
        await ReadExactlyAsync(source, payload, cancellationToken).ConfigureAwait(false);
        return payload;
    }

    private static async Task ReadExactlyAsync(Stream source, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var got = await source.ReadAsync(buffer[read..], cancellationToken).ConfigureAwait(false);
            if (got == 0) throw new EndOfStreamException();
            read += got;
        }
    }
}
