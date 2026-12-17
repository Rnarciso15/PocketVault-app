// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;

namespace PocketVault.UnitTests;

/// <summary>
/// O que um `.pvdoc` recusa, e porquê.
/// </summary>
/// <remarks>
/// Cada teste corresponde a uma linha da tabela de ataques do desenho: se deixar de falhar, a linha deixou de
/// ser verdade. Bytes sintéticos, chaves geradas na hora, nada em disco.
/// </remarks>
public sealed class PvDocFormatTests
{
    private static readonly ICryptoService Crypto = new AesGcmCryptoService();
    private const uint Schema = 1;

    private static byte[] VaultKey() => RandomNumberGenerator.GetBytes(AesGcmCryptoService.KeySize);

    private static VaultDocumentIdentity Identity(Guid? vault = null, Guid? document = null, Guid? content = null) =>
        new(vault ?? Guid.NewGuid(), document ?? Guid.NewGuid(), content ?? Guid.NewGuid(), Schema);

    /// <summary>Conteúdo previsível e comprimível não esconderia um erro de índice; ruído esconde menos ainda.</summary>
    private static byte[] Content(int bytes)
    {
        var content = new byte[bytes];
        for (var index = 0; index < bytes; index++) content[index] = (byte)(index * 31 + 7);
        return content;
    }

    private static async Task<(byte[] File, DocumentContentHeader Header)> WriteAsync(byte[] plaintext, byte[] vaultKey, VaultDocumentIdentity identity)
    {
        using var source = new MemoryStream(plaintext);
        using var destination = new MemoryStream();
        var header = await PvDocFormat.WriteAsync(source, destination, vaultKey, identity, plaintext.Length, Crypto);
        return (destination.ToArray(), header);
    }

    private static async Task<byte[]> ReadAsync(byte[] file, byte[] vaultKey, VaultDocumentIdentity identity)
    {
        using var source = new MemoryStream(file);
        var header = await PvDocFormat.ReadHeaderAsync(source, vaultKey, identity, Crypto);
        using var destination = new MemoryStream();
        await PvDocFormat.ReadContentAsync(source, destination, vaultKey, identity, header, Crypto);
        return destination.ToArray();
    }

    [Theory]
    [InlineData(0)]                                    // documento vazio
    [InlineData(1)]                                    // um byte
    [InlineData(DocumentPolicy.ChunkSize - 1)]         // um bloco a menos um
    [InlineData(DocumentPolicy.ChunkSize)]             // exatamente um bloco
    [InlineData(DocumentPolicy.ChunkSize + 1)]         // dois blocos, o segundo com um byte
    [InlineData(DocumentPolicy.ChunkSize * 3 + 512)]   // vários blocos e um resto
    public async Task WhatIsWrittenIsWhatComesBack(int size)
    {
        var key = VaultKey();
        var identity = Identity();
        var plaintext = Content(size);

        var (file, header) = await WriteAsync(plaintext, key, identity);

        Assert.Equal(DocumentPolicy.ChunkCountFor(size), header.TotalChunks);
        Assert.Equal(size, header.TotalPlaintextBytes);
        Assert.Equal(plaintext, await ReadAsync(file, key, identity));
    }

    [Fact]
    public async Task EncryptedPartsCanBeStreamedOnlyAfterTheAuthenticatedChunkCountIsKnown()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, header) = await WriteAsync(Content(73), key, identity);
        var chunks = new List<byte[]>();
        using var source = new MemoryStream(file);

        var encryptedHeader = await PvDocFormat.ReadEncryptedHeaderAndChunksAsync(source, header.TotalChunks,
            (index, chunk, _) =>
            {
                Assert.Equal(chunks.Count, index);
                chunks.Add(chunk.ToArray());
                return Task.CompletedTask;
            });

        Assert.NotEmpty(encryptedHeader);
        Assert.Equal(header.TotalChunks, chunks.Count);
        Assert.All(chunks, chunk => Assert.NotEmpty(chunk));
    }

    [Fact]
    public async Task StreamingCallbackReceivesHeaderBeforeEncryptedChunks()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, header) = await WriteAsync(Content(DocumentPolicy.ChunkSize + 1), key, identity);
        var order = new List<string>();

        using var source = new MemoryStream(file);
        await PvDocFormat.StreamEncryptedHeaderAndChunksAsync(source, header.TotalChunks,
            (encryptedHeader, _) =>
            {
                Assert.NotEmpty(encryptedHeader.ToArray());
                order.Add("header");
                return Task.CompletedTask;
            },
            (index, encryptedChunk, _) =>
            {
                Assert.NotEmpty(encryptedChunk.ToArray());
                order.Add($"chunk-{index}");
                return Task.CompletedTask;
            });

        Assert.Equal(["header", "chunk-0", "chunk-1"], order);
    }

    /// <summary>
    /// O transporte não conhece o formato interno: ao receber os mesmos cabeçalho e blocos opacos,
    /// a moldura reconstruída tem de ser exatamente a que saiu do armazenamento local.
    /// </summary>
    [Fact]
    public async Task OpaquePartsRoundTripByteForByte()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, header) = await WriteAsync(Content(DocumentPolicy.ChunkSize + 1), key, identity);
        byte[]? encryptedHeader = null;
        var chunks = new List<byte[]>();
        try
        {
            await using (var source = new MemoryStream(file))
            {
                await PvDocFormat.StreamEncryptedHeaderAndChunksAsync(source, header.TotalChunks,
                    (value, _) => { encryptedHeader = value.ToArray(); return Task.CompletedTask; },
                    (index, value, _) => { Assert.Equal(chunks.Count, index); chunks.Add(value.ToArray()); return Task.CompletedTask; });
            }

            await using var rebuilt = new MemoryStream();
            await PvDocFormat.WriteEncryptedHeaderAndChunksAsync(rebuilt, encryptedHeader!, header.TotalChunks,
                (index, _) => Task.FromResult(chunks[index].ToArray()));
            Assert.Equal(file, rebuilt.ToArray());
        }
        finally
        {
            if (encryptedHeader is not null) CryptographicOperations.ZeroMemory(encryptedHeader);
            foreach (var chunk in chunks) CryptographicOperations.ZeroMemory(chunk);
            CryptographicOperations.ZeroMemory(file);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    [Fact]
    public async Task TheCipherTextNeverContainsThePlainText()
    {
        // Um bloco escrito sem cifrar passaria despercebido nos outros testes.
        var key = VaultKey();
        var marker = "SEGREDO-SINTETICO-RECONHECIVEL"u8.ToArray();
        var plaintext = new byte[4096];
        marker.CopyTo(plaintext, 1000);

        var (file, _) = await WriteAsync(plaintext, key, Identity());

        Assert.DoesNotContain(marker, Windows(file, marker.Length));
    }

    private static IEnumerable<byte[]> Windows(byte[] data, int size)
    {
        for (var offset = 0; offset + size <= data.Length; offset++) yield return data.AsSpan(offset, size).ToArray();
    }

    [Fact]
    public async Task TwoWritesOfTheSameBytesProduceDifferentFiles()
    {
        // Salt novo a cada escrita, chave nova: ficheiros iguais revelariam conteúdo igual.
        var key = VaultKey();
        var plaintext = Content(2048);

        var (first, _) = await WriteAsync(plaintext, key, Identity());
        var (second, _) = await WriteAsync(plaintext, key, Identity());

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task SwappingTwoChunksIsRefused()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize * 3), key, identity);

        var swapped = SwapFirstTwoChunks(file);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(swapped, key, identity));
    }

    [Fact]
    public async Task RepeatingAChunkIsRefused()
    {
        // Um bloco válido, autenticado, do mesmo documento — só que no lugar errado. É o caso que
        // o índice no AAD existe para apanhar.
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize * 2), key, identity);
        var (header, chunks) = Split(file);

        var duplicated = Join(header, [chunks[0], chunks[0]]);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(duplicated, key, identity));
    }

    [Fact]
    public async Task RemovingTheLastChunkIsRefused()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize * 3), key, identity);
        var (header, chunks) = Split(file);

        var truncated = Join(header, chunks[..^1]);

        var refusal = await Assert.ThrowsAsync<DocumentFormatException>(() => ReadAsync(truncated, key, identity));
        Assert.Contains("acaba no bloco", refusal.Message);
    }

    [Fact]
    public async Task CuttingTheFileMidChunkIsRefused()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize * 2), key, identity);

        var cut = file[..(file.Length - 1024)];

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(cut, key, identity));
    }

    [Fact]
    public async Task AFileWithNothingButAHeaderIsRefused()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize), key, identity);
        var (header, _) = Split(file);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(header, key, identity));
    }

    [Fact]
    public async Task ADocumentFromAnotherVaultIsRefused()
    {
        var key = VaultKey();
        var origin = Identity();
        var (file, _) = await WriteAsync(Content(4096), key, origin);

        // Mesmo cofre no papel, mas o identificador é outro: a chave que se derivaria é outra.
        var elsewhere = origin with { VaultId = Guid.NewGuid() };

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(file, key, elsewhere));
    }

    [Fact]
    public async Task ADocumentPresentedAsAnotherDocumentIsRefused()
    {
        var key = VaultKey();
        var origin = Identity();
        var (file, _) = await WriteAsync(Content(4096), key, origin);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(file, key, origin with { DocumentId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task ADocumentPresentedAsAnotherContentIsRefused()
    {
        // O caso da versão antiga reposta: outro contentId, e nada bate.
        var key = VaultKey();
        var origin = Identity();
        var (file, _) = await WriteAsync(Content(4096), key, origin);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(file, key, origin with { ContentId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task AChunkFromAnotherDocumentIsRefusedEvenInTheRightPosition()
    {
        // Dois documentos do mesmo cofre, com a mesma chave de cofre e o mesmo tamanho. O bloco
        // enxertado é válido no seu ficheiro e inútil neste.
        var key = VaultKey();
        var vault = Guid.NewGuid();
        var first = Identity(vault);
        var second = Identity(vault);
        var (fileA, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize * 2), key, first);
        var (fileB, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize * 2), key, second);

        var (headerA, chunksA) = Split(fileA);
        var (_, chunksB) = Split(fileB);
        var grafted = Join(headerA, [chunksA[0], chunksB[1]]);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(grafted, key, first));
    }

    [Fact]
    public async Task TheHeaderOfAnotherDocumentIsRefused()
    {
        var key = VaultKey();
        var vault = Guid.NewGuid();
        var first = Identity(vault);
        var second = Identity(vault);
        var (fileA, _) = await WriteAsync(Content(4096), key, first);
        var (fileB, _) = await WriteAsync(Content(4096), key, second);

        var (_, chunksA) = Split(fileA);
        var (headerB, _) = Split(fileB);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(Join(headerB, chunksA), key, first));
    }

    [Fact]
    public async Task TheWrongVaultKeyIsRefused()
    {
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(4096), VaultKey(), identity);

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(file, VaultKey(), identity));
    }

    [Theory]
    [InlineData(3)]      // na magia
    [InlineData(40)]     // no envelope do cabeçalho
    [InlineData(200)]    // no primeiro bloco
    public async Task ASingleFlippedByteIsRefused(int offset)
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(DocumentPolicy.ChunkSize + 100), key, identity);

        file[offset] ^= 0xFF;

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(file, key, identity));
    }

    [Fact]
    public async Task EveryByteOfTheHeaderMatters()
    {
        // Percorre o cabeçalho inteiro em vez de escolher um sítio simpático: um campo que não
        // estivesse coberto passaria despercebido a um teste pontual.
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(2048), key, identity);
        var (header, _) = Split(file);

        var survived = new List<int>();
        for (var offset = 0; offset < header.Length; offset++)
        {
            var damaged = file.ToArray();
            damaged[offset] ^= 0x01;
            if (await Record.ExceptionAsync(() => ReadAsync(damaged, key, identity)) is null) survived.Add(offset);
        }
        Assert.True(survived.Count == 0, "bytes do cabeçalho sem efeito nenhum: " + string.Join(", ", survived));
    }

    [Fact]
    public async Task AnAbsurdChunkLengthIsRefusedWithoutAllocatingForIt()
    {
        // O comprimento vem de quem escreveu o ficheiro: não pode decidir a memória usada.
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(2048), key, identity);
        var (header, _) = Split(file);

        var lying = new byte[header.Length + 4];
        header.CopyTo(lying, 0);
        BitConverter.GetBytes(int.MaxValue).CopyTo(lying, header.Length);

        var refusal = await Assert.ThrowsAsync<DocumentFormatException>(() => ReadAsync(lying, key, identity));
        Assert.Contains("tamanho impossível", refusal.Message);
    }

    [Fact]
    public async Task SomethingThatIsNotAPvDocIsRefusedByName()
    {
        var refusal = await Assert.ThrowsAsync<DocumentFormatException>(
            () => ReadAsync("nem por sombras um documento"u8.ToArray(), VaultKey(), Identity()));

        Assert.Contains("não é um ficheiro .pvdoc", refusal.Message);
    }

    [Fact]
    public async Task AFutureFormatVersionIsRefusedRatherThanGuessedAt()
    {
        var key = VaultKey();
        var identity = Identity();
        var (file, _) = await WriteAsync(Content(1024), key, identity);

        file[6] = 99;

        var refusal = await Assert.ThrowsAsync<DocumentFormatException>(() => ReadAsync(file, key, identity));
        Assert.Contains("versão 99", refusal.Message);
    }

    [Fact]
    public async Task ADocumentBeyondTheLimitIsRefusedBeforeAnythingIsWritten()
    {
        using var source = new MemoryStream();
        using var destination = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PvDocFormat.WriteAsync(
            source, destination, VaultKey(), Identity(), DocumentPolicy.MaximumBytes + 1, Crypto));

        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public void TheContentKeyChangesWithEverythingItShould()
    {
        var vaultKey = VaultKey();
        var vault = Guid.NewGuid();
        var document = Guid.NewGuid();
        var content = Guid.NewGuid();
        var salt = RandomNumberGenerator.GetBytes(32);
        var baseline = PvDocFormat.DeriveContentKey(vaultKey, vault, document, content, salt);

        Assert.Equal(baseline, PvDocFormat.DeriveContentKey(vaultKey, vault, document, content, salt));
        Assert.NotEqual(baseline, PvDocFormat.DeriveContentKey(VaultKey(), vault, document, content, salt));
        Assert.NotEqual(baseline, PvDocFormat.DeriveContentKey(vaultKey, Guid.NewGuid(), document, content, salt));
        Assert.NotEqual(baseline, PvDocFormat.DeriveContentKey(vaultKey, vault, Guid.NewGuid(), content, salt));
        Assert.NotEqual(baseline, PvDocFormat.DeriveContentKey(vaultKey, vault, document, Guid.NewGuid(), salt));
        Assert.NotEqual(baseline, PvDocFormat.DeriveContentKey(vaultKey, vault, document, content, RandomNumberGenerator.GetBytes(32)));
    }

    [Fact]
    public async Task CancellingBetweenChunksStopsTheWrite()
    {
        using var cancellation = new CancellationTokenSource();
        using var source = new MemoryStream(Content(DocumentPolicy.ChunkSize * 4));
        using var destination = new MemoryStream();
        var progress = new Progress<long>(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PvDocFormat.WriteAsync(
            source, destination, VaultKey(), Identity(), source.Length, Crypto, progress, cancellation.Token));
    }

    /// <summary>
    /// O identificador de conteúdo nasce sempre novo.
    /// </summary>
    /// <remarks>
    /// Sustenta o nonce aleatório: a chave deriva do `contentId` e de um salt, e nenhum se repete. Se o
    /// `contentId` passar a vir de fora, a decisão do nonce tem de ser revista.
    /// </remarks>
    [Fact]
    public void EveryMintedContentIdentityIsNewAndDistinct()
    {
        var vault = Guid.NewGuid();
        var document = Guid.NewGuid();
        var seen = new HashSet<Guid>();

        for (var attempt = 0; attempt < 10_000; attempt++)
        {
            var identity = VaultDocumentIdentity.ForNewContent(vault, document, Schema);
            Assert.Equal(vault, identity.VaultId);
            Assert.Equal(document, identity.DocumentId);
            Assert.NotEqual(Guid.Empty, identity.ContentId);
            Assert.True(seen.Add(identity.ContentId), "Um identificador de conteúdo repetiu-se.");
        }
    }

    [Fact]
    public void MintingRefusesAnUnidentifiedVaultOrDocument()
    {
        Assert.Throws<ArgumentException>(() => VaultDocumentIdentity.ForNewContent(Guid.Empty, Guid.NewGuid(), Schema));
        Assert.Throws<ArgumentException>(() => VaultDocumentIdentity.ForNewContent(Guid.NewGuid(), Guid.Empty, Schema));
    }

    [Fact]
    public async Task EveryWriteMintsANewSaltEvenForTheSameContent()
    {
        // O salt é a segunda metade da garantia: mesmo com o mesmo `contentId`, a chave é outra.
        var key = VaultKey();
        var identity = Identity();
        var plaintext = Content(4096);
        var salts = new HashSet<string>();

        for (var attempt = 0; attempt < 16; attempt++)
        {
            var (_, header) = await WriteAsync(plaintext, key, identity);
            Assert.Equal(32, header.ContentKeySalt.Length);
            Assert.True(salts.Add(Convert.ToHexString(header.ContentKeySalt)), "O salt repetiu-se.");
        }
    }

    [Fact]
    public async Task TheKeyOfOneVersionOpensNothingOfTheNext()
    {
        // Duas versões do mesmo documento, escritas como o armazenamento as escreve: `contentId`
        // novo de cada vez. Nenhuma das duas chaves toca no ficheiro da outra.
        var key = VaultKey();
        var vault = Guid.NewGuid();
        var document = Guid.NewGuid();
        var plaintext = Content(4096);

        var first = VaultDocumentIdentity.ForNewContent(vault, document, Schema);
        var second = VaultDocumentIdentity.ForNewContent(vault, document, Schema);
        var (fileA, headerA) = await WriteAsync(plaintext, key, first);
        var (fileB, headerB) = await WriteAsync(plaintext, key, second);

        var keyA = PvDocFormat.DeriveContentKey(key, vault, document, first.ContentId, headerA.ContentKeySalt);
        var keyB = PvDocFormat.DeriveContentKey(key, vault, document, second.ContentId, headerB.ContentKeySalt);
        Assert.NotEqual(keyA, keyB);

        // E o ficheiro de uma não se lê com a identidade da outra, nos dois sentidos.
        await Assert.ThrowsAsync<DocumentFormatException>(() => ReadAsync(fileA, key, second));
        await Assert.ThrowsAsync<DocumentFormatException>(() => ReadAsync(fileB, key, first));
    }

    private static (byte[] Header, List<byte[]> Chunks) Split(byte[] file)
    {
        var offset = 8;                                             // magia + versão + reservado
        var headerLength = BitConverter.ToInt32(file, offset);
        offset += 4 + headerLength;
        var header = file[..offset];

        var chunks = new List<byte[]>();
        while (offset < file.Length)
        {
            var length = BitConverter.ToInt32(file, offset);
            chunks.Add(file[offset..(offset + 4 + length)]);
            offset += 4 + length;
        }
        return (header, chunks);
    }

    private static byte[] Join(byte[] header, IEnumerable<byte[]> chunks)
    {
        using var stream = new MemoryStream();
        stream.Write(header);
        foreach (var chunk in chunks) stream.Write(chunk);
        return stream.ToArray();
    }

    private static byte[] SwapFirstTwoChunks(byte[] file)
    {
        var (header, chunks) = Split(file);
        (chunks[0], chunks[1]) = (chunks[1], chunks[0]);
        return Join(header, chunks);
    }
}
