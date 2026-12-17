// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;

namespace PocketVault.IntegrationTests;

/// <summary>O que fica no dispositivo, e o que não fica: depois de cada coisa correr bem e mal, a pasta não contém lixo que ninguém referencia. Ficheiros sintéticos numa pasta temporária; nenhum cofre real nem unidades removíveis.</summary>
public sealed class DocumentContentStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultDocumentTests", Guid.NewGuid().ToString("N"));
    private static readonly ICryptoService Crypto = new AesGcmCryptoService();

    [Fact]
    public async Task AContentWrittenComesBackByteForByte()
    {
        var store = Store();
        using var access = Access();
        var document = Guid.NewGuid();
        var plaintext = Content(DocumentPolicy.ChunkSize * 2 + 4096);

        var stored = await store.WriteAsync(access, document, new MemoryStream(plaintext), plaintext.Length);

        Assert.Equal(document, stored.DocumentId);
        Assert.Equal(3, stored.Header.TotalChunks);
        Assert.Equal(plaintext.Length, stored.Header.TotalPlaintextBytes);
        Assert.True(store.Exists(stored.ContentId));
        Assert.True(File.Exists(PathOf(stored.ContentId)), "O conteúdo tem de ficar na pasta repartida pelos dois primeiros hex.");
        Assert.Empty(Directory.GetFiles(_root, "*.partial", SearchOption.AllDirectories));
        Assert.True(stored.CiphertextBytes > plaintext.Length, "O cifrado traz cabeçalho e etiquetas: tem de ser maior.");

        using var read = new MemoryStream();
        await store.ReadAsync(access, document, stored.ContentId, read);
        Assert.Equal(plaintext, read.ToArray());
    }

    [Fact]
    public void AVaultThatNeverImportedAnythingHasNoFolderAtAll()
    {
        var store = Store();
        Assert.False(Directory.Exists(_root));
        Assert.Equal(DocumentSweepReport.Empty, store.SweepOrphans(DocumentReferenceSnapshot.FromCompleteListing([])));
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task TheContentDoesNotExistUntilTheRename()
    {
        // A afirmação central deste passo. Enquanto a escrita corre há um temporário e nada mais;
        // o conteúdo passa a existir de uma vez, no rename, e não byte a byte. É o que permite
        // escrever a linha de metadados a seguir sabendo que ela nunca aponta para meio ficheiro.
        var store = Store();
        using var access = Access();
        var plaintext = Content(DocumentPolicy.ChunkSize * 3);
        var snapshots = new List<(int Content, int Partial)>();

        var stored = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(plaintext), plaintext.Length,
            new OnProgress(_ => snapshots.Add((Count(".pvdoc"), Count(".pvdoc.partial")))));

        Assert.Equal(3, snapshots.Count);
        Assert.All(snapshots, snapshot =>
        {
            Assert.Equal(0, snapshot.Content);
            Assert.Equal(1, snapshot.Partial);
        });
        Assert.Equal(1, Count(".pvdoc"));
        Assert.Equal(0, Count(".pvdoc.partial"));
        Assert.True(store.Exists(stored.ContentId));
    }

    [Fact]
    public async Task TheFileOnDiskNeverContainsThePlaintext()
    {
        var store = Store();
        using var access = Access();
        var marker = "MarcadorMuitoDistintivoQueNaoPodeAparecerEmDisco"u8.ToArray();
        var plaintext = new byte[8192];
        marker.CopyTo(plaintext, 4000);

        var stored = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(plaintext), plaintext.Length);

        var bytes = await File.ReadAllBytesAsync(PathOf(stored.ContentId));
        Assert.False(Contains(bytes, marker), "O marcador em claro apareceu no ficheiro cifrado.");
    }

    [Fact]
    public async Task EveryWriteOfTheSameDocumentMintsANewContentIdAndANewSalt()
    {
        // Duas versões do mesmo documento, com os mesmos bytes, sob a mesma chave de cofre. Se
        // alguma coisa aqui se repetir, repete-se a chave de conteúdo — e é a chave que sustenta
        // a decisão de usar nonce aleatório.
        var store = Store();
        using var access = Access();
        var document = Guid.NewGuid();
        var plaintext = Content(64 * 1024);

        var contentIds = new HashSet<Guid>();
        var salts = new HashSet<string>();
        var keys = new HashSet<string>();

        for (var version = 0; version < 8; version++)
        {
            var stored = await store.WriteAsync(access, document, new MemoryStream(plaintext), plaintext.Length);
            Assert.True(contentIds.Add(stored.ContentId), "O identificador de conteúdo repetiu-se.");
            Assert.True(salts.Add(Convert.ToHexString(stored.Header.ContentKeySalt)), "O salt repetiu-se.");

            var key = PvDocFormat.DeriveContentKey(access.VaultKey, access.Header.VaultId, document,
                stored.ContentId, stored.Header.ContentKeySalt);
            Assert.True(keys.Add(Convert.ToHexString(key)), "A chave de conteúdo repetiu-se.");
        }

        // E as oito versões continuam todas lá, cada uma no seu ficheiro: escrever de novo nunca
        // é escrever por cima.
        Assert.Equal(8, Directory.GetFiles(_root, "*.pvdoc", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task TwoWritesOfTheSameBytesShareNoCiphertext()
    {
        var store = Store();
        using var access = Access();
        var document = Guid.NewGuid();
        var plaintext = Content(32 * 1024);

        var first = await store.WriteAsync(access, document, new MemoryStream(plaintext), plaintext.Length);
        var second = await store.WriteAsync(access, document, new MemoryStream(plaintext), plaintext.Length);

        var a = await File.ReadAllBytesAsync(PathOf(first.ContentId));
        var b = await File.ReadAllBytesAsync(PathOf(second.ContentId));
        Assert.Equal(a.Length, b.Length);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task AnOlderVersionCannotBePutBackInPlaceOfANewerOne()
    {
        // A substituição por rollback: alguém guarda o ficheiro da versão antiga e mais tarde
        // devolve-o ao sítio da nova. O `contentId` está no nome, na derivação da chave e nos
        // dados autenticados, portanto o ficheiro antigo não passa por novo em lado nenhum.
        var store = Store();
        using var access = Access();
        var document = Guid.NewGuid();

        var old = await store.WriteAsync(access, document, new MemoryStream(Content(8192)), 8192);
        var current = await store.WriteAsync(access, document, new MemoryStream(Content(9000)), 9000);

        File.Copy(PathOf(old.ContentId), PathOf(current.ContentId), overwrite: true);

        using var read = new MemoryStream();
        await Assert.ThrowsAsync<DocumentFormatException>(
            () => store.ReadAsync(access, document, current.ContentId, read));
        Assert.Equal(0, read.Length);
    }

    [Fact]
    public async Task AContentCannotBeReadAsBelongingToAnotherDocument()
    {
        var store = Store();
        using var access = Access();
        var document = Guid.NewGuid();
        var stored = await store.WriteAsync(access, document, new MemoryStream(Content(4096)), 4096);

        // Recusado pelo GCM e não por uma verificação nossa: o documento está nos dados
        // autenticados do cabeçalho, portanto trocá-lo não chega a produzir um cabeçalho que se
        // possa inspecionar. O `contentId`, esse, está no contexto do envelope — daí o caso do
        // rollback falhar com outra exceção. As duas portas são diferentes de propósito.
        using var read = new MemoryStream();
        await Assert.ThrowsAsync<VaultAuthenticationException>(
            () => store.ReadAsync(access, Guid.NewGuid(), stored.ContentId, read));
    }

    [Fact]
    public async Task AContentCopiedIntoAnotherVaultDoesNotOpenThere()
    {
        // Mesma chave, cofre diferente — para que o que recusa seja o identificador do cofre e
        // não o facto de a chave ser outra.
        var key = RandomNumberGenerator.GetBytes(AesGcmCryptoService.KeySize);
        using var mine = Access(key: key);
        using var theirs = Access(key: key);

        var myStore = Store("mine");
        var theirStore = Store("theirs");
        var document = Guid.NewGuid();
        var stored = await myStore.WriteAsync(mine, document, new MemoryStream(Content(4096)), 4096);

        var destination = Path.Combine(theirStore.Root, stored.ContentId.ToString("N")[..2], stored.ContentId.ToString("N") + ".pvdoc");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(PathOf(stored.ContentId, "mine"), destination);

        using var read = new MemoryStream();
        await Assert.ThrowsAnyAsync<Exception>(() => theirStore.ReadAsync(theirs, document, stored.ContentId, read));
    }

    [Fact]
    public async Task CancellingAnImportLeavesNeitherContentNorTemporary()
    {
        var store = Store();
        using var access = Access();
        using var cancellation = new CancellationTokenSource();
        var plaintext = Content(DocumentPolicy.ChunkSize * 4);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.WriteAsync(access, Guid.NewGuid(),
            new MemoryStream(plaintext), plaintext.Length,
            new OnProgress(_ => cancellation.Cancel()), cancellation.Token));

        AssertNothingLeftBehind();
    }

    [Fact]
    public async Task PullingTheVaultAwayMidImportStopsAtTheNextChunk()
    {
        // O caso da pen retirada a meio. O guarda corre antes de cada bloco, portanto a
        // importação pára em vez de continuar a escrever para um dispositivo que já não existe.
        var store = Store();
        var access = Access();
        var plaintext = Content(DocumentPolicy.ChunkSize * 4);

        await Assert.ThrowsAsync<VaultLockedException>(() => store.WriteAsync(access, Guid.NewGuid(),
            new MemoryStream(plaintext), plaintext.Length, new OnProgress(_ => access.Revoke())));

        AssertNothingLeftBehind();
    }

    [Fact]
    public async Task AnImportIntoARevokedVaultNeverStarts()
    {
        var store = Store();
        var access = Access();
        access.Revoke();

        await Assert.ThrowsAsync<VaultLockedException>(() => store.WriteAsync(access, Guid.NewGuid(),
            new MemoryStream(Content(4096)), 4096));

        Assert.False(Directory.Exists(_root), "Uma importação recusada não deve sequer criar a pasta.");
    }

    [Fact]
    public async Task AnAnnouncedSizeThatDoesNotMatchTheSourceIsRefusedBeforeAnythingIsWritten()
    {
        var store = Store();
        using var access = Access();

        await Assert.ThrowsAsync<ArgumentException>(() => store.WriteAsync(access, Guid.NewGuid(),
            new MemoryStream(Content(4096)), 8192));

        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task ADocumentBeyondTheLimitIsRefusedBeforeAnythingIsWritten()
    {
        var store = Store();
        using var access = Access();
        using var source = new SizedStream(DocumentPolicy.MaximumBytes + 1);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.WriteAsync(access, Guid.NewGuid(),
            source, DocumentPolicy.MaximumBytes + 1));

        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task ReadingSomethingThatIsNotThereSaysWhichContentIsMissing()
    {
        var store = Store();
        using var access = Access();
        var missing = VaultDocumentIdentity.NewContentId();

        using var read = new MemoryStream();
        var error = await Assert.ThrowsAsync<DocumentContentMissingException>(
            () => store.ReadAsync(access, Guid.NewGuid(), missing, read));
        Assert.Equal(missing, error.ContentId);
    }

    /// <summary>O varrimento não toca em `.partial`, de idade nenhuma: é o meio de uma escrita e pode haver uma importação a decorrer. Um `.partial` deixado por falha de energia fica no dispositivo (preço conhecido).</summary>
    [Fact]
    public async Task TheSweepLeavesTemporariesWhereTheyAre()
    {
        var store = Store();
        using var access = Access();
        var kept = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);

        var fresh = WriteRaw(VaultDocumentIdentity.NewContentId(), ".pvdoc.partial");
        var old = WriteRaw(VaultDocumentIdentity.NewContentId(), ".pvdoc.partial");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-90));

        var report = store.SweepOrphans(DocumentReferenceSnapshot.FromCompleteListing([kept.ContentId]));

        Assert.Empty(report.RemovedOrphans);
        Assert.Empty(report.Failures);
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(old), "Nem o mais velho: a idade não é o critério, a propriedade é.");
        Assert.True(store.Exists(kept.ContentId));
    }

    [Fact]
    public async Task TheSweepRemovesContentNobodyReferencesAndKeepsTheRest()
    {
        var store = Store();
        using var access = Access();
        var referenced = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);
        var orphan = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);

        var report = store.SweepOrphans(DocumentReferenceSnapshot.FromCompleteListing([referenced.ContentId]));

        Assert.Equal([orphan.ContentId], report.RemovedOrphans);

        Assert.True(store.Exists(referenced.ContentId));
        Assert.False(store.Exists(orphan.ContentId));
    }

    [Fact]
    public async Task TheSweepNeverTouchesAFileItDoesNotRecognise()
    {
        var store = Store();
        using var access = Access();
        var referenced = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);

        var note = Path.Combine(_root, "leiam-me.txt");
        var misnamed = Path.Combine(_root, "nao-e-um-identificador.pvdoc");
        await File.WriteAllTextAsync(note, "sintético");
        await File.WriteAllTextAsync(misnamed, "sintético");

        var report = store.SweepOrphans(DocumentReferenceSnapshot.FromCompleteListing([referenced.ContentId]));

        Assert.Empty(report.RemovedOrphans);
        Assert.True(File.Exists(note), "Um ficheiro que não é nosso não é nosso para apagar.");
        Assert.True(File.Exists(misnamed));
    }

    [Fact]
    public async Task TheSweepTidiesTheShardFoldersItEmptiedWhenItIsAskedTo()
    {
        var store = Store();
        using var access = Access();
        var orphan = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);
        var shard = Path.GetDirectoryName(PathOf(orphan.ContentId))!;

        store.SweepOrphans(DocumentReferenceSnapshot.FromCompleteListing([]), tidyEmptyShards: true);

        Assert.False(Directory.Exists(shard));
    }

    /// <summary>Por omissão a pasta de repartição fica, mesmo vazia: numa sessão viva arrumá-la entre o `CreateDirectory` e o ficheiro faria falhar uma importação; só o restauro (cofre fechado) arruma.</summary>
    [Fact]
    public async Task TheSweepLeavesTheShardFolderStandingByDefault()
    {
        var store = Store();
        using var access = Access();
        var orphan = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);
        var shard = Path.GetDirectoryName(PathOf(orphan.ContentId))!;

        var report = store.SweepOrphans(DocumentReferenceSnapshot.FromCompleteListing([]));

        Assert.Equal([orphan.ContentId], report.RemovedOrphans);
        Assert.True(Directory.Exists(shard));
        Assert.Empty(Directory.EnumerateFileSystemEntries(shard));
    }

    /// <summary>Correr duas vezes seguidas não faz nada da segunda.</summary>
    [Fact]
    public async Task TheSweepIsIdempotent()
    {
        var store = Store();
        using var access = Access();
        var kept = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);
        await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);
        var referenced = DocumentReferenceSnapshot.FromCompleteListing([kept.ContentId]);

        Assert.Single(store.SweepOrphans(referenced).RemovedOrphans);

        var again = store.SweepOrphans(referenced);
        Assert.Empty(again.RemovedOrphans);
        Assert.Empty(again.Failures);
        Assert.True(store.Exists(kept.ContentId));
    }

    [Fact]
    public async Task DeletingSaysWhetherThereWasAnythingToDelete()
    {
        var store = Store();
        using var access = Access();
        var stored = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);

        Assert.True(store.Delete(stored.ContentId));
        Assert.False(store.Exists(stored.ContentId));
        Assert.False(store.Delete(stored.ContentId));
        Assert.False(store.Delete(VaultDocumentIdentity.NewContentId()));
    }

    private DocumentContentStore Store(string? name = null) =>
        new(name is null ? _root : Path.Combine(_root, name), Crypto);

    private VaultAccess Access(Guid? vaultId = null, byte[]? key = null)
    {
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, vaultId ?? Guid.NewGuid(),
            KdfAlgorithm.Argon2id, KdfParameters.Recommended, RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), []);
        return new VaultAccess(header, new SensitiveBuffer(key?.ToArray() ?? RandomNumberGenerator.GetBytes(AesGcmCryptoService.KeySize)));
    }

    private string PathOf(Guid contentId, string? storeName = null)
    {
        var name = contentId.ToString("N");
        var root = storeName is null ? _root : Path.Combine(_root, storeName);
        return Path.Combine(root, name[..2], name + ".pvdoc");
    }

    private string WriteRaw(Guid contentId, string extension)
    {
        var name = contentId.ToString("N");
        var path = Path.Combine(_root, name[..2], name + extension);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Content(512));
        return path;
    }

    /// <summary>Conta por sufixo exato: os padrões do Windows têm surpresas com extensões.</summary>
    private int Count(string suffix) =>
        !Directory.Exists(_root) ? 0
            : Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
                .Count(path => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    private void AssertNothingLeftBehind()
    {
        if (!Directory.Exists(_root)) return;
        Assert.Empty(Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }

    private static byte[] Content(int bytes)
    {
        var content = new byte[bytes];
        for (var index = 0; index < bytes; index++) content[index] = (byte)(index * 31 + 7);
        return content;
    }

    /// <summary>Procura uma sequência de bytes noutra, sem passar por texto pelo caminho.</summary>
    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var offset = 0; offset + needle.Length <= haystack.Length; offset++)
            if (haystack.AsSpan(offset, needle.Length).SequenceEqual(needle)) return true;
        return false;
    }

    /// <summary>Progresso que corre onde é reportado: <c>Progress&lt;T&gt;</c> despacha para o contexto de sincronização e um teste tem de reagir <b>antes</b> do bloco seguinte.</summary>
    private sealed class OnProgress(Action<long> action) : IProgress<long>
    {
        public void Report(long value) => action(value);
    }

    /// <summary>Um fluxo que anuncia um tamanho enorme sem ter bytes nenhuns por trás.</summary>
    private sealed class SizedStream(long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Não devia chegar a ler.");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
