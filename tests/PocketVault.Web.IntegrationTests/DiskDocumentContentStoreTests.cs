// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.Vault;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// O armazém dos blocos cifrados dos documentos em disco (ADR-0036). Sem base de dados e sem cripto: o servidor só
/// guarda bytes opacos e conta-os, e é isso que aqui se prova.
/// </summary>
public sealed class DiskDocumentContentStoreTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"PocketVault-Documents-{Guid.NewGuid():N}");
    private readonly string _root;
    private readonly DiskDocumentContentStore _store;
    private readonly Guid _vault = Guid.NewGuid();
    private readonly Guid _content = Guid.NewGuid();

    public DiskDocumentContentStoreTests()
    {
        _root = Path.Combine(_parent, "documents");
        Directory.CreateDirectory(_root);
        _store = new DiskDocumentContentStore(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_parent)) Directory.Delete(_parent, recursive: true);
    }

    private static byte[] Chunk(int size, byte seed) => Enumerable.Range(0, size).Select(index => (byte)(seed + index)).ToArray();

    private const int Small = DocumentContentLimits.MinimumChunkBytes;

    [Fact]
    public async Task A_Chunk_Is_Written_Listed_And_Read_Back_Exactly()
    {
        await _store.BeginAsync(_vault, _content, default);
        var chunk = Chunk(5000, 7);

        Assert.Equal(ChunkWriteOutcome.Created, await _store.WriteChunkAsync(_vault, _content, 0, chunk, default));

        var listed = await _store.ListChunksAsync(_vault, _content, default);
        Assert.Equal([new DocumentChunkInfo(0, 5000)], listed);
        await using var stream = await _store.OpenChunkAsync(_vault, _content, 0, default);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert.Equal(chunk, copy.ToArray());
    }

    [Fact]
    public async Task Repeating_A_Chunk_Is_Harmless_And_Sending_Different_Bytes_For_It_Is_A_Conflict()
    {
        await _store.BeginAsync(_vault, _content, default);
        var chunk = Chunk(Small + 10, 1);
        await _store.WriteChunkAsync(_vault, _content, 3, chunk, default);

        Assert.Equal(ChunkWriteOutcome.AlreadyPresent, await _store.WriteChunkAsync(_vault, _content, 3, chunk, default));
        await Assert.ThrowsAsync<DocumentContentConflictException>(() => _store.WriteChunkAsync(_vault, _content, 3, Chunk(Small + 10, 2), default));

        // O que lá estava não mudou.
        await using var stream = await _store.OpenChunkAsync(_vault, _content, 3, default);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert.Equal(chunk, copy.ToArray());
    }

    [Fact]
    public async Task The_Same_Chunk_Sent_Many_Times_At_Once_Is_Written_Once()
    {
        await _store.BeginAsync(_vault, _content, default);
        var chunk = Chunk(Small + 100, 9);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _store.WriteChunkAsync(_vault, _content, 1, chunk, default))));

        Assert.Equal(1, outcomes.Count(outcome => outcome == ChunkWriteOutcome.Created));
        Assert.Equal(7, outcomes.Count(outcome => outcome == ChunkWriteOutcome.AlreadyPresent));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, _vault.ToString("N"), _content.ToString("N")), "*.tmp"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(DocumentContentLimits.MaximumChunks)]
    public async Task An_Index_Outside_The_Document_Is_Refused(int index)
    {
        await _store.BeginAsync(_vault, _content, default);
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.WriteChunkAsync(_vault, _content, index, Chunk(Small, 1), default));
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.OpenChunkAsync(_vault, _content, index, default));
    }

    [Fact]
    public async Task A_Chunk_Can_Be_Exactly_The_Largest_And_Not_One_Byte_More_Or_Less_Than_Possible()
    {
        await _store.BeginAsync(_vault, _content, default);

        await _store.WriteChunkAsync(_vault, _content, 0, new byte[DocumentContentLimits.MaximumChunkBytes], default);
        await _store.WriteChunkAsync(_vault, _content, 1, new byte[DocumentContentLimits.MinimumChunkBytes], default);
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.WriteChunkAsync(_vault, _content, 2, new byte[DocumentContentLimits.MaximumChunkBytes + 1], default));
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.WriteChunkAsync(_vault, _content, 2, new byte[DocumentContentLimits.MinimumChunkBytes - 1], default));
    }

    [Fact]
    public async Task Writing_To_A_Content_That_Was_Never_Begun_Fails_Without_Creating_Anything()
    {
        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => _store.WriteChunkAsync(_vault, _content, 0, Chunk(Small, 1), default));
        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => _store.ListChunksAsync(_vault, _content, default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public async Task Verifying_Needs_Exactly_The_Declared_Chunks()
    {
        await _store.BeginAsync(_vault, _content, default);
        var plaintextBytes = (long)DocumentContentLimits.MaximumChunkBytes - DocumentContentLimits.EnvelopeOverheadBytes + 1;
        await _store.WriteChunkAsync(_vault, _content, 0, new byte[DocumentContentLimits.MaximumChunkBytes], default);

        // Falta o bloco 1.
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.VerifyCompleteAsync(_vault, _content, 2, plaintextBytes, default));

        await _store.WriteChunkAsync(_vault, _content, 1, new byte[DocumentContentLimits.MinimumChunkBytes], default);
        var orphanedTemporary = Path.Combine(_root, _vault.ToString("N"), _content.ToString("N"), $"000000.{Guid.NewGuid():N}.tmp");
        await File.WriteAllBytesAsync(orphanedTemporary, new byte[32]);
        Assert.Equal(plaintextBytes + 2L * DocumentContentLimits.EnvelopeOverheadBytes,
            await _store.VerifyCompleteAsync(_vault, _content, 2, plaintextBytes, default));
        Assert.False(File.Exists(orphanedTemporary));

        // Sobra um: o documento declara um bloco e há dois.
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.VerifyCompleteAsync(_vault, _content, 1, 1, default));
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.VerifyCompleteAsync(_vault, _content, 0, 0, default));
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.VerifyCompleteAsync(_vault, _content, DocumentContentLimits.MaximumChunks + 1, 1, default));
    }

    [Fact]
    public async Task A_Write_Cut_Short_Leaves_No_Chunk_And_Is_Ignored()
    {
        await _store.BeginAsync(_vault, _content, default);
        var directory = Path.Combine(_root, _vault.ToString("N"), _content.ToString("N"));
        // O que um corte a meio de uma escrita deixa: o temporário, nunca um bloco com nome verdadeiro.
        await File.WriteAllBytesAsync(Path.Combine(directory, $"000000.{Guid.NewGuid():N}.tmp"), Chunk(100, 1));

        Assert.Empty(await _store.ListChunksAsync(_vault, _content, default));
        await Assert.ThrowsAsync<DocumentContentInvalidException>(() => _store.VerifyCompleteAsync(_vault, _content, 1, 1, default));
        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => _store.OpenChunkAsync(_vault, _content, 0, default));
    }

    [Fact]
    public async Task Deleting_A_Content_Removes_It_And_Leaves_The_Others_Alone()
    {
        var other = Guid.NewGuid();
        await _store.BeginAsync(_vault, _content, default);
        await _store.BeginAsync(_vault, other, default);
        await _store.WriteChunkAsync(_vault, _content, 0, Chunk(Small, 1), default);
        await _store.WriteChunkAsync(_vault, other, 0, Chunk(Small, 2), default);

        await _store.DeleteAsync(_vault, _content, default);
        await _store.DeleteAsync(_vault, _content, default);   // apagar duas vezes não é erro

        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => _store.ListChunksAsync(_vault, _content, default));
        Assert.Single(await _store.ListChunksAsync(_vault, other, default));
    }

    [Fact]
    public async Task Atomic_directory_quarantine_prevents_a_racing_writer_from_recreating_deleted_content()
    {
        var otherBackendInstance = new DiskDocumentContentStore(_root);
        foreach (var iteration in Enumerable.Range(0, 20))
        {
            var contentId = Guid.NewGuid();
            await _store.BeginAsync(_vault, contentId, default);
            var write = Task.Run(async () =>
            {
                try { await _store.WriteChunkAsync(_vault, contentId, iteration, Chunk(Small, 3), default); }
                catch (Exception exception) when (exception is DocumentContentNotFoundException or DirectoryNotFoundException or IOException) { }
            });
            var delete = Task.Run(() => otherBackendInstance.DeleteAsync(_vault, contentId, default));
            try { await Task.WhenAll(write, delete); }
            catch (IOException) { /* A live temporary handle can delay deletion; the retry must finish safely. */ }
            await otherBackendInstance.DeleteAsync(_vault, contentId, default);

            Assert.False(Directory.Exists(Path.Combine(_root, _vault.ToString("N"), contentId.ToString("N"))));
            var parent = Path.Combine(_root, _vault.ToString("N"));
            Assert.Empty(Directory.EnumerateDirectories(parent, $"{contentId:N}.deleting-*"));
        }
    }

    [Fact]
    public async Task Conditional_abort_transition_waits_for_an_in_flight_chunk_publication()
    {
        await _store.BeginAsync(_vault, _content, default);
        var writerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWriter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transitionRan = false;
        var writer = _store.WriteChunkAsync(_vault, _content, 0, Chunk(Small, 4), default, async _ =>
        {
            writerEntered.TrySetResult();
            await releaseWriter.Task;
            return true;
        });
        await writerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var abort = _store.DeleteIfAsync(_vault, _content, _ =>
        {
            transitionRan = true;
            return Task.FromResult(true);
        }, default);
        await Task.Delay(100);
        Assert.False(transitionRan);

        releaseWriter.TrySetResult();
        Assert.Equal(ChunkWriteOutcome.Created, await writer);
        Assert.True(await abort);
        Assert.True(transitionRan);
        await Assert.ThrowsAsync<DocumentContentNotFoundException>(() => _store.ListChunksAsync(_vault, _content, default));
    }

    [Fact]
    public async Task Nothing_Is_Ever_Written_Outside_The_Root_Or_Named_By_The_Client()
    {
        var other = Guid.NewGuid();
        await _store.BeginAsync(_vault, _content, default);
        await _store.BeginAsync(other, _content, default);
        await _store.WriteChunkAsync(_vault, _content, 0, Chunk(Small, 1), default);
        await _store.WriteChunkAsync(other, _content, 4, Chunk(Small, 1), default);

        var files = Directory.EnumerateFiles(_parent, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(_root, file)).OrderBy(file => file).ToArray();

        Assert.All(files, file => Assert.DoesNotContain("..", file));
        var expected = new[]
        {
            Path.Combine(_vault.ToString("N"), ".pv-document-upload.lock"),
            Path.Combine(_vault.ToString("N"), _content.ToString("N"), "000000.pvchunk"),
            Path.Combine(other.ToString("N"), ".pv-document-upload.lock"),
            Path.Combine(other.ToString("N"), _content.ToString("N"), "000004.pvchunk")
        }.OrderBy(file => file).ToArray();
        Assert.Equal(expected, files);
        await Assert.ThrowsAsync<ArgumentException>(() => _store.BeginAsync(Guid.Empty, _content, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.BeginAsync(_vault, Guid.Empty, default));
    }

    [Fact]
    public void The_Folder_Must_Be_Absolute()
    {
        Assert.Throws<ArgumentException>(() => new DiskDocumentContentStore("documents"));
        Assert.Throws<ArgumentException>(() => new DiskDocumentContentStore(" "));
    }

    [Theory]
    [InlineData(@"C:\PocketVaultWeb\documents", @"C:\PocketVaultWeb", true)]      // dentro do site
    [InlineData(@"C:\PocketVaultWeb", @"C:\PocketVaultWeb", true)]                // é o próprio site
    [InlineData(@"C:\", @"C:\PocketVaultWeb", true)]                              // o site fica dentro dos documentos
    [InlineData(@"C:\PocketVaultData\documents", @"C:\PocketVaultWeb", false)]    // ao lado
    [InlineData(@"C:\PocketVaultWeb-data", @"C:\PocketVaultWeb", false)]          // o nome começa igual mas é outra pasta
    public void The_Document_Folder_Cannot_Live_Inside_The_Site_Folder(string documents, string site, bool refused)
    {
        if (refused) Assert.Throws<InvalidOperationException>(() => DiskDocumentContentStore.RequireOutside(documents, site));
        else DiskDocumentContentStore.RequireOutside(documents, site);
    }
}
