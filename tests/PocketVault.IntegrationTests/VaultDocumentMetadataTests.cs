// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>Os metadados dos documentos: o que a tabela deixa ver (identificador e revisão, e mais nada, sem o grafo de ligações em claro) e a ordem entre linha e ficheiro (nunca uma linha a apontar para um ficheiro inexistente).</summary>
/// <remarks>A derivação de chave é falsa e barata, de propósito: o Argon2id está testado noutro sítio e pagá-lo três vezes por teste tornaria a bateria lenta.</remarks>
public sealed class VaultDocumentMetadataTests : IDisposable
{
    private static readonly byte[] Password = "synthetic-metadata-password"u8.ToArray();

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".documents-metadata", Guid.NewGuid().ToString("N"));
    private readonly string _databasePath;
    private readonly string _contentRoot;

    public VaultDocumentMetadataTests()
    {
        Directory.CreateDirectory(_root);
        _databasePath = Path.Combine(_root, "data", "vault.db");
        _contentRoot = Path.Combine(_root, "data", "documents");
    }

    [Fact]
    public async Task TheStoredRowRevealsNeitherNameNorDescriptionNorLinks()
    {
        var vault = await OpenActivatedAsync();
        var entryA = Guid.NewGuid();
        var entryB = Guid.NewGuid();

        await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("ContratoDeArrendamentoMuitoDistintivo.pdf", "application/pdf",
                "DescricaoMuitoDistintivaDoContrato", [entryA, entryB]),
            new MemoryStream(Content(4096)), 4096);

        var raw = await ReadRawDocumentEnvelopesAsync();
        var text = Encoding.UTF8.GetString(raw[0]);
        var latin = Encoding.Latin1.GetString(raw[0]);

        foreach (var secret in new[] { "ContratoDeArrendamentoMuitoDistintivo", "DescricaoMuitoDistintivaDoContrato", "application/pdf" })
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, latin, StringComparison.Ordinal);
        }

        // Nem os identificadores das entradas associadas: é isso que seria o grafo em claro.
        Assert.False(Contains(raw[0], entryA.ToByteArray(bigEndian: true)));
        Assert.False(Contains(raw[0], entryB.ToByteArray(bigEndian: true)));
        Assert.False(Contains(raw[0], Encoding.UTF8.GetBytes(entryA.ToString())));

        // E não há tabela nenhuma onde ele pudesse estar: a lista de tabelas é exatamente esta,
        // e não tem nada que ligue documentos a entradas.
        Assert.Equal(["documents", "entries", "migrations", "vault_header", "vault_security"], await TableNamesAsync());
    }

    [Fact]
    public async Task DocumentsWithDifferentNamesAndDifferentLinkCountsHaveTheSameEnvelopeSize()
    {
        // Sem enchimento o comprimento da linha denunciaria o número de ligações e o tamanho do nome. A escada é geométrica;
        // este teste fixa o primeiro degrau (2 KiB, medido): um documento anónimo e um com nome longo, descrição e quinze
        // ligações têm de medir o mesmo.
        var vault = await OpenActivatedAsync();

        await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("a.txt", "text/plain"), new MemoryStream(Content(64)), 64);
        await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("relatorio-anual-2026-assinado-e-digitalizado.pdf", "application/pdf",
                "cópia digitalizada do original em papel",
                [.. Enumerable.Range(0, 15).Select(_ => Guid.NewGuid())]),
            new MemoryStream(Content(64)), 64);

        var raw = await ReadRawDocumentEnvelopesAsync();
        Assert.Equal(2, raw.Count);
        Assert.Equal(raw[0].Length, raw[1].Length);
    }

    [Fact]
    public async Task TheRowSaysNothingAboutTheRealSize()
    {
        // O tamanho real está dentro do envelope; a base de dados não o repete em claro nem o deixa deduzir pelo comprimento da linha.
        var vault = await OpenActivatedAsync();
        await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("pequeno.txt", "text/plain"), new MemoryStream(Content(11)), 11);
        await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("grande.bin", "application/octet-stream"),
            new MemoryStream(Content(DocumentPolicy.ChunkSize + 7)), DocumentPolicy.ChunkSize + 7);

        var raw = await ReadRawDocumentEnvelopesAsync();
        Assert.Equal(raw[0].Length, raw[1].Length);
    }

    [Fact]
    public async Task TheLinkIndexAnswersInBothDirections()
    {
        var vault = await OpenActivatedAsync();
        var conta = Guid.NewGuid();
        var banco = Guid.NewGuid();

        var contrato = await ImportAsync(vault, "contrato.pdf", [conta, banco]);
        var recibo = await ImportAsync(vault, "recibo.pdf", [banco]);
        await ImportAsync(vault, "solto.pdf", []);

        var index = await vault.Documents.BuildLinkIndexAsync(vault.Access);

        Assert.Equal([contrato.DocumentId], index.DocumentsFor(conta));
        Assert.Equal(2, index.DocumentsFor(banco).Count);
        Assert.Contains(contrato.DocumentId, index.DocumentsFor(banco));
        Assert.Contains(recibo.DocumentId, index.DocumentsFor(banco));
        Assert.Equal([conta, banco], index.EntriesFor(contrato.DocumentId));
        Assert.Empty(index.DocumentsFor(Guid.NewGuid()));
        Assert.Equal(3, index.DocumentCount);
    }

    [Fact]
    public async Task RenamingADocumentKeepsItsLinksAndItsContent()
    {
        // O `documentId` é o que sobrevive: mudar o nome é reescrever uma linha, e as ligações
        // vivem nessa linha. O conteúdo não é tocado — o `contentId` é o mesmo.
        var vault = await OpenActivatedAsync();
        var conta = Guid.NewGuid();
        var original = await ImportAsync(vault, "rascunho.pdf", [conta]);

        var renamed = await vault.Documents.UpdateAsync(vault.Access,
            original with { FileName = "contrato-assinado.pdf", Description = "versão final" });

        Assert.Equal(original.DocumentId, renamed.DocumentId);
        Assert.Equal(original.ContentId, renamed.ContentId);
        Assert.Equal([conta], renamed.Links);
        Assert.True(renamed.Revision > original.Revision);

        var index = await vault.Documents.BuildLinkIndexAsync(vault.Access);
        Assert.Equal([original.DocumentId], index.DocumentsFor(conta));

        using var read = new MemoryStream();
        await vault.Documents.ReadContentAsync(vault.Access, renamed, read);
        Assert.Equal(4096, read.Length);
    }

    [Fact]
    public async Task LinksCanBeAddedAndRemovedWithoutTouchingTheFile()
    {
        var vault = await OpenActivatedAsync();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var document = await ImportAsync(vault, "anexo.pdf", [first]);
        var ciphertextBefore = await File.ReadAllBytesAsync(PathOf(document.ContentId));

        var linked = await vault.Documents.UpdateAsync(vault.Access, document with { LinkedEntryIds = [first, second] });
        var unlinked = await vault.Documents.UpdateAsync(vault.Access, linked with { LinkedEntryIds = [second] });

        Assert.Equal([second], unlinked.Links);
        Assert.Equal(ciphertextBefore, await File.ReadAllBytesAsync(PathOf(document.ContentId)));
    }

    [Fact]
    public async Task UnlinkingADeletedEntryNeverDeletesContent()
    {
        // Apagar uma entrada retira-a das listas de quem lhe apontava, e mais nada. Um documento
        // com zero ligações é um documento normal, não é um órfão.
        var vault = await OpenActivatedAsync();
        var entry = Guid.NewGuid();
        var onlyLink = await ImportAsync(vault, "só-desta.pdf", [entry]);
        var alsoOther = await ImportAsync(vault, "de-duas.pdf", [entry, Guid.NewGuid()]);

        Assert.Equal(2, await vault.Documents.UnlinkEntryAsync(vault.Access, entry));

        var after = await vault.Documents.ReadAllAsync(vault.Access);
        Assert.All(after, document => Assert.DoesNotContain(entry, document.Links));
        Assert.True(File.Exists(PathOf(onlyLink.ContentId)));
        Assert.True(File.Exists(PathOf(alsoOther.ContentId)));
        Assert.Empty(after.Single(document => document.DocumentId == onlyLink.DocumentId).Links);

        // E repetir não faz nada, porque já não há nada a retirar.
        Assert.Equal(0, await vault.Documents.UnlinkEntryAsync(vault.Access, entry));
    }

    [Fact]
    public async Task ALinkToAnEntryThatNoLongerExistsIsNotAnError()
    {
        // O índice resolve-a para nada e segue: reescrever todos os documentos ao apagar uma entrada seria uma tempestade de escritas numa pen.
        var vault = await OpenActivatedAsync();
        var ghost = Guid.NewGuid();
        var document = await ImportAsync(vault, "com-fantasma.pdf", [ghost]);

        var index = await vault.Documents.BuildLinkIndexAsync(vault.Access);
        Assert.Equal([document.DocumentId], index.DocumentsFor(ghost));
        Assert.Single(await vault.Documents.ReadAllAsync(vault.Access));
    }

    [Fact]
    public async Task ARowIsNeverWrittenForContentThatIsNotThere()
    {
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "existe.pdf", []);

        // Apagar o ficheiro por baixo e tentar reescrever a linha: recusa, e a linha antiga fica.
        File.Delete(PathOf(document.ContentId));

        await Assert.ThrowsAsync<DocumentInconsistencyException>(
            () => vault.Documents.UpdateAsync(vault.Access, document with { FileName = "outro.pdf" }));

        var stored = Assert.Single(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.Equal("existe.pdf", stored.FileName);
    }

    [Fact]
    public async Task AFailedRowLeavesNoContentBehind()
    {
        // O conteúdo é escrito antes da linha. Se a linha não entrar, o ficheiro que ninguém vai
        // referenciar é apagado já, em vez de ficar à espera do varrimento.
        var vault = await OpenActivatedAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("nome/com/caminho.pdf", "application/pdf"),
            new MemoryStream(Content(4096)), 4096));

        Assert.Empty(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.Empty(Directory.Exists(_contentRoot)
            ? Directory.GetFiles(_contentRoot, "*", SearchOption.AllDirectories)
            : []);
    }

    [Fact]
    public async Task DeletingRemovesTheRowFirstAndThenTheFile()
    {
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "para-apagar.pdf", []);

        await vault.Documents.DeleteAsync(vault.Access, document.DocumentId, document.Revision);

        Assert.Empty(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.False(File.Exists(PathOf(document.ContentId)));
    }

    [Fact]
    public async Task DeletingWithAStaleRevisionChangesNothing()
    {
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "concorrente.pdf", []);
        await vault.Documents.UpdateAsync(vault.Access, document with { FileName = "renomeado.pdf" });

        await Assert.ThrowsAsync<VaultConcurrencyException>(
            () => vault.Documents.DeleteAsync(vault.Access, document.DocumentId, document.Revision));

        Assert.Single(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.True(File.Exists(PathOf(document.ContentId)));
    }

    [Fact]
    public async Task MetadataPointingAtMissingContentIsAnInconsistencyAndNotAnEmptyDocument()
    {
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "perdido.pdf", []);
        File.Delete(PathOf(document.ContentId));

        using var destination = new MemoryStream();
        var failure = await Assert.ThrowsAsync<DocumentInconsistencyException>(
            () => vault.Documents.ReadContentAsync(vault.Access, document, destination));

        Assert.Equal(document.DocumentId, failure.DocumentId);
        Assert.Equal(document.ContentId, failure.ContentId);
        Assert.Contains("perdido.pdf", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, destination.Length);

        // E o documento continua a aparecer na lista: some o conteúdo, não o registo de que
        // existia. É essa a diferença entre «faltam três documentos» e um cofre que finge que
        // nunca teve nenhum.
        Assert.Single(await vault.Documents.ReadAllAsync(vault.Access));
    }

    [Fact]
    public async Task AFileThatDoesNotMatchWhatTheRowSaysIsRefused()
    {
        // A segunda testemunha: base de dados e ficheiro têm de concordar. Outra versão do mesmo documento autentica na perfeição;
        // só o resumo e o tamanho guardados na linha a reprovam.
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "trocado.pdf", []);
        var newer = await vault.Store.WriteAsync(vault.Access, document.DocumentId, new MemoryStream(Content(9000)), 9000);

        using var destination = new MemoryStream();
        var failure = await Assert.ThrowsAsync<DocumentInconsistencyException>(
            () => vault.Documents.ReadContentAsync(vault.Access, document with { ContentId = newer.ContentId }, destination));
        Assert.Contains("não corresponde", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async Task ContentFromAnotherDocumentDoesNotEvenAuthenticate()
    {
        // O caso vizinho, e falha mais cedo e por outra porta: o documento está nos dados
        // autenticados do cabeçalho do ficheiro, portanto apontar uma linha para o conteúdo de
        // outro documento nem chega a produzir um cabeçalho legível.
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "meu.pdf", []);
        var other = await ImportAsync(vault, "alheio.pdf", []);

        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<VaultAuthenticationException>(
            () => vault.Documents.ReadContentAsync(vault.Access, document with { ContentId = other.ContentId }, destination));
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async Task ContentWithoutARowIsSweptOnceTheSnapshotIsComplete()
    {
        var vault = await OpenActivatedAsync();
        var kept = await ImportAsync(vault, "referenciado.pdf", []);

        // Uma queda entre o rename e a linha deixa exatamente isto: um ficheiro que ninguém refere.
        var orphan = await vault.Store.WriteAsync(vault.Access, Guid.NewGuid(), new MemoryStream(Content(2048)), 2048);
        Assert.True(vault.Store.Exists(orphan.ContentId));

        var snapshot = await vault.Documents.SnapshotReferencesAsync(vault.Access);
        Assert.Equal(1, snapshot.Count);
        Assert.True(snapshot.Contains(kept.ContentId));

        var report = vault.Store.SweepOrphans(snapshot);

        Assert.Equal([orphan.ContentId], report.RemovedOrphans);
        Assert.True(vault.Store.Exists(kept.ContentId));
        Assert.False(vault.Store.Exists(orphan.ContentId));
    }

    [Fact]
    public async Task AMetadataRowThatCannotBeReadStopsTheSweepAltogether()
    {
        // O caso que justifica o tipo próprio para a lista de referências. Uma linha ilegível faz
        // a leitura falhar inteira, e sem lista não há varrimento — porque uma lista mais curta
        // mandaria apagar ficheiros bons cuja linha simplesmente não se conseguiu ler.
        var vault = await OpenActivatedAsync();
        var first = await ImportAsync(vault, "um.pdf", []);
        var second = await ImportAsync(vault, "dois.pdf", []);
        var orphan = await vault.Store.WriteAsync(vault.Access, Guid.NewGuid(), new MemoryStream(Content(2048)), 2048);

        await CorruptOneDocumentEnvelopeAsync(second.DocumentId);

        await Assert.ThrowsAnyAsync<Exception>(() => vault.Documents.SnapshotReferencesAsync(vault.Access));

        // Nenhum varrimento correu, portanto está tudo onde estava — incluindo o órfão, que
        // continua elegível para quando a leitura voltar a ser completa.
        Assert.True(vault.Store.Exists(first.ContentId));
        Assert.True(vault.Store.Exists(second.ContentId));
        Assert.True(vault.Store.Exists(orphan.ContentId));
    }

    [Fact]
    public async Task ASnapshotOfAVaultWithNoDocumentsIsCompleteAndEmpty()
    {
        // «Não há documentos» e «não consegui ler os documentos» têm de ser respostas
        // diferentes, e esta é a primeira: uma lista completa, com zero elementos.
        var vault = await OpenActivatedAsync();
        var orphan = await vault.Store.WriteAsync(vault.Access, Guid.NewGuid(), new MemoryStream(Content(1024)), 1024);

        var snapshot = await vault.Documents.SnapshotReferencesAsync(vault.Access);
        Assert.Equal(0, snapshot.Count);

        Assert.Equal([orphan.ContentId], vault.Store.SweepOrphans(snapshot).RemovedOrphans);
    }

    /// <summary>A mesma recusa, agora à entrada por onde o desbloqueio passa.</summary>
    /// <remarks>O teste acima prova que a leitura pára; este prova que o varrimento por sessão (que corre sem ninguém a olhar) herda essa paragem.</remarks>
    [Fact]
    public async Task TheSessionSweepInheritsThatRefusal()
    {
        var vault = await OpenActivatedAsync();
        var document = await ImportAsync(vault, "um.pdf", []);
        var orphan = await vault.Store.WriteAsync(vault.Access, Guid.NewGuid(), new MemoryStream(Content(2048)), 2048);

        await CorruptOneDocumentEnvelopeAsync(document.DocumentId);

        await Assert.ThrowsAnyAsync<Exception>(() => vault.Documents.SweepOrphansAsync(vault.Access));

        Assert.True(vault.Store.Exists(document.ContentId));
        Assert.True(vault.Store.Exists(orphan.ContentId));
    }

    private sealed record Harness(VaultAccess Access, VaultService Vault, VaultDocumentService Documents, DocumentContentStore Store);

    private async Task<Harness> OpenActivatedAsync()
    {
        var repository = new SqliteVaultRepository(_databasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new CheapDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        var store = new DocumentContentStore(_contentRoot, crypto);

        await vault.CreateAsync(Password);
        var access = await vault.OpenAsync(Password);
        var activation = DocumentActivationFactory.Create(repository, derivation, crypto, _contentRoot);
        Assert.Equal(DocumentActivationOutcome.Activated, await activation.ActivateAsync(access, Password));

        return new Harness(access, vault, new VaultDocumentService(repository, store, crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter()), store);
    }

    private static Task<DocumentMetadata> ImportAsync(Harness vault, string fileName, IReadOnlyList<Guid> links) =>
        vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest(fileName, "application/pdf", null, links),
            new MemoryStream(Content(4096)), 4096);

    private string PathOf(Guid contentId)
    {
        var name = contentId.ToString("N");
        return Path.Combine(_contentRoot, name[..2], name + ".pvdoc");
    }

    private static byte[] Content(int bytes)
    {
        var content = new byte[bytes];
        for (var index = 0; index < bytes; index++) content[index] = (byte)(index * 31 + 7);
        return content;
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var offset = 0; offset + needle.Length <= haystack.Length; offset++)
            if (haystack.AsSpan(offset, needle.Length).SequenceEqual(needle)) return true;
        return false;
    }

    private async Task<SqliteConnection> OpenRawAsync(bool writable = false)
    {
        SqliteConnection.ClearAllPools();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = writable ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await connection.OpenAsync();
        return connection;
    }

    private async Task<List<byte[]>> ReadRawDocumentEnvelopesAsync()
    {
        await using var connection = await OpenRawAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT envelope FROM documents ORDER BY document_id;";
        await using var reader = await command.ExecuteReaderAsync();
        var envelopes = new List<byte[]>();
        while (await reader.ReadAsync())
        {
            var length = reader.GetBytes(0, 0, null, 0, 0);
            var bytes = new byte[length];
            reader.GetBytes(0, 0, bytes, 0, bytes.Length);
            envelopes.Add(bytes);
        }
        return envelopes;
    }

    private async Task<List<string>> TableNamesAsync()
    {
        await using var connection = await OpenRawAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }

    private async Task CorruptOneDocumentEnvelopeAsync(Guid documentId)
    {
        await using var connection = await OpenRawAsync(writable: true);
        var read = connection.CreateCommand();
        read.CommandText = "SELECT envelope FROM documents WHERE document_id = $id;";
        read.Parameters.AddWithValue("$id", documentId.ToByteArray(bigEndian: true));
        var envelope = (byte[])(await read.ExecuteScalarAsync())!;
        envelope[^1] ^= 0x01;

        var write = connection.CreateCommand();
        write.CommandText = "UPDATE documents SET envelope = $envelope WHERE document_id = $id;";
        write.Parameters.AddWithValue("$envelope", envelope);
        write.Parameters.AddWithValue("$id", documentId.ToByteArray(bigEndian: true));
        await write.ExecuteNonQueryAsync();
    }

    /// <summary>Uma derivação barata (o Argon2id real tem testes próprios e custa ~700 ms por chamada); basta ser a mesma para a mesma password.</summary>
    private sealed class CheapDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            var material = new byte[password.Length + salt.Length];
            password.CopyTo(material);
            salt.CopyTo(material.AsSpan(password.Length));
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength, salt.ToArray(), "testes"u8.ToArray());
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
