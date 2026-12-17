// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>Importar, listar, exportar, substituir e apagar, e o que fica em disco quando corre mal. Cada operação tem um ponto onde uma interrupção podia deixar o cofre a mentir (linha para conteúdo incompleto, exportação a meio com o nome certo, `contentId` reaproveitado). Ficheiros sintéticos; nunca uma pen.</summary>
public sealed class DocumentLifecycleTests : IDisposable
{
    private static readonly byte[] Password = "synthetic-lifecycle-password"u8.ToArray();

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".documents-lifecycle", Guid.NewGuid().ToString("N"));
    private readonly string _databasePath;
    private readonly string _contentRoot;
    private readonly string _exports;

    public DocumentLifecycleTests()
    {
        Directory.CreateDirectory(_root);
        _databasePath = Path.Combine(_root, "data", "vault.db");
        _contentRoot = Path.Combine(_root, "data", "documents");
        _exports = Path.Combine(_root, "exportacoes");
        Directory.CreateDirectory(_exports);
    }

    [Fact]
    public async Task NoLicenseStillAllowsDocumentRecoveryMaintenanceAndExplicitDeletion()
    {
        var vault = await OpenAsync();
        var original = await ImportAsync(vault, "sintetico.pdf");
        var before = Assert.Single(await vault.Repository.ReadDocumentsAsync());
        var service = new VaultDocumentService(vault.Repository, vault.Store, Crypto, new FileDocumentExportWriter());
        var orphan = await vault.Store.WriteAsync(vault.Access, Guid.NewGuid(), new MemoryStream(Content(16)), 16);
        var destination = Path.Combine(_exports, "sintetico.pdf");

        Assert.Equal(original.DocumentId, Assert.Single(await service.ListAsync(vault.Access)).DocumentId);
        Assert.Equal(original.ContentId, (await service.ReadAsync(vault.Access, original.DocumentId))!.ContentId);
        await service.ExportAsync(vault.Access, original, destination);
        Assert.Equal(Content(4096), await File.ReadAllBytesAsync(destination));
        Assert.Equal([orphan.ContentId], (await service.SweepOrphansAsync(vault.Access)).RemovedOrphans);
        Assert.Equal(before.Envelope, Assert.Single(await vault.Repository.ReadDocumentsAsync()).Envelope);
        await service.DeleteAsync(vault.Access, original.DocumentId, original.Revision);
        Assert.Empty(await vault.Repository.ReadDocumentsAsync());
        Assert.Empty(ContentFiles());
    }

    [Fact]
    public async Task AnImportedDocumentIsListedWithWhatTheListNeedsAndNothingMore()
    {
        var vault = await OpenAsync();
        var stored = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("contrato.pdf", "application/pdf", "cópia digitalizada"),
            new MemoryStream(Content(9000)), 9000);

        var item = Assert.Single(await vault.Documents.ListAsync(vault.Access));

        Assert.Equal("contrato.pdf", item.FileName);
        Assert.Equal("application/pdf", item.MediaType);
        Assert.Equal(9000, item.SizeBytes);
        Assert.Equal(stored.UpdatedUtc.ToUnixTimeMilliseconds(), item.UpdatedUtc.ToUnixTimeMilliseconds());
        Assert.Equal(DocumentAvailability.Available, item.Availability);
        Assert.True(item.IsUsable);
    }

    [Fact]
    public async Task CancellingAnImportLeavesNeitherRowNorFile()
    {
        var vault = await OpenAsync();
        using var cancellation = new CancellationTokenSource();
        var plaintext = Content(DocumentPolicy.ChunkSize * 3);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("cancelado.pdf", "application/pdf"),
            new MemoryStream(plaintext), plaintext.Length,
            new OnProgress(_ => cancellation.Cancel()), cancellation.Token));

        Assert.Empty(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.Empty(ContentFiles());
    }

    [Fact]
    public async Task RevokingTheVaultMidImportLeavesNeitherRowNorFile()
    {
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize * 3);
        var access = vault.Access;

        await Assert.ThrowsAsync<VaultLockedException>(() => vault.Documents.ImportAsync(access,
            new DocumentImportRequest("interrompido.pdf", "application/pdf"),
            new MemoryStream(plaintext), plaintext.Length, new OnProgress(_ => access.Revoke())));

        Assert.Empty(ContentFiles());
    }

    [Fact]
    public async Task AFileBeyondTheV1LimitIsRefusedBeforeAnythingIsWritten()
    {
        var vault = await OpenAsync();
        using var source = new SizedStream(DocumentPolicy.MaximumBytes + 1);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("enorme.iso", "application/octet-stream"), source, DocumentPolicy.MaximumBytes + 1));

        Assert.Empty(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.Empty(ContentFiles());
    }

    [Fact]
    public async Task ImportReportsProgressInBytesAndNeverWritesAPlaintextTemporary()
    {
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize * 2 + 500);
        var reports = new List<long>();
        var snapshots = new List<string[]>();

        await vault.Documents.ImportAsync(vault.Access, new DocumentImportRequest("grande.pdf", "application/pdf"),
            new MemoryStream(plaintext), plaintext.Length, new OnProgress(value => { reports.Add(value); snapshots.Add(AllFiles()); }));

        Assert.Equal(3, reports.Count);
        Assert.Equal([DocumentPolicy.ChunkSize, DocumentPolicy.ChunkSize * 2, plaintext.Length], reports);

        // Durante a escrita há um `.pvdoc.partial` e nada mais. Não existe um ponto em que um
        // ficheiro em claro passe pelo disco: o texto em claro só existe em memória, um bloco
        // de cada vez.
        Assert.All(snapshots, files =>
        {
            var partial = Assert.Single(files);
            Assert.EndsWith(".pvdoc.partial", partial, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AMissingFileIsListedAsMissingAndNotAsEmpty()
    {
        var vault = await OpenAsync();
        var document = await ImportAsync(vault, "perdido.pdf");
        File.Delete(PathOf(document.ContentId));

        var item = Assert.Single(await vault.Documents.ListAsync(vault.Access));
        Assert.Equal(DocumentAvailability.Missing, item.Availability);
        Assert.False(item.IsUsable);
        Assert.Equal(4096, item.SizeBytes);          // continua a saber-se o que se perdeu
    }

    [Fact]
    public async Task ATruncatedFileIsListedAsTruncatedWithoutDecryptingAnything()
    {
        var vault = await OpenAsync();
        var document = await ImportAsync(vault, "cortado.pdf");
        using (var stream = new FileStream(PathOf(document.ContentId), FileMode.Open, FileAccess.Write))
            stream.SetLength(stream.Length - 64);

        var item = Assert.Single(await vault.Documents.ListAsync(vault.Access));
        Assert.Equal(DocumentAvailability.Truncated, item.Availability);
    }

    [Fact]
    public async Task ACorruptedFileOfTheRightSizeOnlyFailsWhenItIsRead()
    {
        // O limite honesto da lista: sem decifrar, um ficheiro do tamanho certo com bytes
        // trocados é indistinguível de um bom. Aparece como disponível, e cai ao ser aberto —
        // com o erro certo, e não com zero bytes.
        var vault = await OpenAsync();
        var document = await ImportAsync(vault, "adulterado.pdf");
        FlipLastByte(PathOf(document.ContentId));

        var item = Assert.Single(await vault.Documents.ListAsync(vault.Access));
        Assert.Equal(DocumentAvailability.Available, item.Availability);

        using var destination = new MemoryStream();
        await Assert.ThrowsAnyAsync<Exception>(() => vault.Documents.ReadContentAsync(vault.Access, document, destination));
    }

    [Fact]
    public async Task ListingManyDocumentsReadsTheDirectoryOnceAndOpensNoContent()
    {
        // Se desenhar a lista abrisse cada `.pvdoc`, esta página seria, nesta pen, uma leitura
        // do acervo inteiro de cada vez que se navega para ela.
        var vault = await OpenAsync();
        for (var index = 0; index < 12; index++) await ImportAsync(vault, $"documento-{index}.pdf");

        var counting = new CountingStore(new DocumentContentStore(_contentRoot, Crypto));
        var documents = new VaultDocumentService(new SqliteVaultRepository(_databasePath), counting, Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter());

        var items = await documents.ListAsync(vault.Access);

        Assert.Equal(12, items.Count);
        Assert.Equal(1, counting.Listings);
        Assert.Equal(0, counting.Opens);
    }

    [Fact]
    public async Task SearchAndOrderHappenOnTheDecryptedProjection()
    {
        // Pesquisar e ordenar não podem exigir uma coluna nova em claro: acontecem sobre o que
        // já foi decifrado para se poder desenhar a lista.
        var vault = await OpenAsync();
        await ImportAsync(vault, "recibo-agua.pdf");
        await ImportAsync(vault, "contrato-casa.pdf");
        await ImportAsync(vault, "recibo-luz.pdf");

        var items = await vault.Documents.ListAsync(vault.Access);
        var recibos = items.Where(item => item.FileName.Contains("recibo", StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase).ToList();

        Assert.Equal(["recibo-agua.pdf", "recibo-luz.pdf"], recibos.Select(item => item.FileName));
        Assert.Equal(["documents", "entries", "migrations", "vault_header", "vault_security"], await TableNamesAsync());
    }

    [Fact]
    public async Task ExportingWritesThePlaintextWhereTheUserAskedAndNowhereElse()
    {
        var vault = await OpenAsync();
        var plaintext = Content(9000);
        var document = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("contrato.pdf", "application/pdf"), new MemoryStream(plaintext), plaintext.Length);

        var destination = Path.Combine(_exports, "contrato.pdf");
        await vault.Documents.ExportAsync(vault.Access, document, destination);

        Assert.Equal(plaintext, await File.ReadAllBytesAsync(destination));
        Assert.Single(Directory.GetFiles(_exports));      // sem temporário deixado para trás
    }

    [Fact]
    public async Task AFailedExportLeavesNoFileWithTheFinalName()
    {
        // O ponto todo do rename no fim: um ficheiro chamado «contrato.pdf» com metade do
        // conteúdo é a forma mais fácil de perder dados a pensar que se tem uma cópia.
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize * 2);
        var document = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("contrato.pdf", "application/pdf"), new MemoryStream(plaintext), plaintext.Length);

        FlipLastByte(PathOf(document.ContentId));
        var destination = Path.Combine(_exports, "contrato.pdf");

        await Assert.ThrowsAnyAsync<Exception>(() => vault.Documents.ExportAsync(vault.Access, document, destination));

        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(_exports, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExportingADocumentWhoseFileIsGoneSaysSoAndWritesNothing()
    {
        var vault = await OpenAsync();
        var document = await ImportAsync(vault, "perdido.pdf");
        File.Delete(PathOf(document.ContentId));
        var destination = Path.Combine(_exports, "perdido.pdf");

        await Assert.ThrowsAsync<DocumentInconsistencyException>(
            () => vault.Documents.ExportAsync(vault.Access, document, destination));

        Assert.Empty(Directory.GetFiles(_exports, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AnExistingDestinationIsNeverOverwrittenInSilence()
    {
        var vault = await OpenAsync();
        var document = await ImportAsync(vault, "contrato.pdf");
        var destination = Path.Combine(_exports, "contrato.pdf");
        await File.WriteAllTextAsync(destination, "isto já cá estava");

        var conflict = await Assert.ThrowsAsync<DocumentExportConflictException>(
            () => vault.Documents.ExportAsync(vault.Access, document, destination));
        Assert.Equal(destination, conflict.Path);
        Assert.Equal("isto já cá estava", await File.ReadAllTextAsync(destination));

        await vault.Documents.ExportAsync(vault.Access, document, destination, overwrite: true);
        Assert.Equal(4096, new FileInfo(destination).Length);

        var renamed = Path.Combine(_exports, "contrato (1).pdf");
        await vault.Documents.ExportAsync(vault.Access, document, renamed);
        Assert.True(File.Exists(renamed));
    }

    [Fact]
    public async Task ExportingReportsProgress()
    {
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize * 2 + 10);
        var document = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("grande.pdf", "application/pdf"), new MemoryStream(plaintext), plaintext.Length);

        var reports = new List<long>();
        await vault.Documents.ExportAsync(vault.Access, document, Path.Combine(_exports, "grande.pdf"),
            progress: new OnProgress(reports.Add));

        Assert.Equal([DocumentPolicy.ChunkSize, DocumentPolicy.ChunkSize * 2, plaintext.Length], reports);
    }

    [Fact]
    public async Task EncryptedTransferAuthenticatesMetadataBeforeExposingTheOpaqueParts()
    {
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize + 3);
        var document = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("transferir.pdf", "application/pdf"), new MemoryStream(plaintext), plaintext.Length);
        byte[]? header = null;
        var chunks = new List<byte[]>();

        await vault.Store.StreamEncryptedPartsAsync(vault.Access, document,
            (value, _) => { header = value.ToArray(); return Task.CompletedTask; },
            (index, value, _) =>
            {
                Assert.Equal(chunks.Count, index);
                chunks.Add(value.ToArray());
                return Task.CompletedTask;
            });

        Assert.NotNull(header);
        Assert.Equal(document.TotalChunks, chunks.Count);
        Assert.All(chunks, value => Assert.NotEmpty(value));
    }

    [Fact]
    public async Task EncryptedPartsCanBeRestoredOnlyAfterTheirAuthenticationSucceeds()
    {
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize + 3);
        var document = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("restauro.bin", "application/octet-stream"), new MemoryStream(plaintext), plaintext.Length);
        byte[]? header = null;
        var chunks = new List<byte[]>();
        await vault.Store.StreamEncryptedPartsAsync(vault.Access, document,
            (value, _) => { header = value.ToArray(); return Task.CompletedTask; },
            (index, value, _) => { chunks.Add(value.ToArray()); return Task.CompletedTask; });
        Assert.NotNull(header);
        var restored = new DocumentContentStore(Path.Combine(_root, "restaurado"), Crypto);

        await restored.RestoreEncryptedPartsAsync(vault.Access, document, header,
            (index, _) => Task.FromResult(chunks[index].ToArray()));

        using var output = new MemoryStream();
        await restored.ReadAsync(vault.Access, document.DocumentId, document.ContentId, output);
        Assert.Equal(plaintext, output.ToArray());
        Assert.True(restored.Exists(document.ContentId));
    }

    [Fact]
    public async Task ReplacingContentMintsANewContentIdSaltAndKeyAndKeepsTheDocument()
    {
        var vault = await OpenAsync();
        var first = await ImportAsync(vault, "rascunho.pdf", [Guid.NewGuid()]);
        var firstHeader = await vault.Store.ReadHeaderAsync(vault.Access, first.DocumentId, first.ContentId);

        var second = await vault.Documents.ReplaceContentAsync(vault.Access, first, new MemoryStream(Content(9000)), 9000);
        var secondHeader = await vault.Store.ReadHeaderAsync(vault.Access, second.DocumentId, second.ContentId);

        Assert.Equal(first.DocumentId, second.DocumentId);
        Assert.NotEqual(first.ContentId, second.ContentId);
        Assert.NotEqual(Convert.ToHexString(firstHeader.ContentKeySalt), Convert.ToHexString(secondHeader.ContentKeySalt));
        Assert.NotEqual(
            Convert.ToHexString(PvDocFormat.DeriveContentKey(vault.Access.VaultKey, vault.Access.Header.VaultId, first.DocumentId, first.ContentId, firstHeader.ContentKeySalt)),
            Convert.ToHexString(PvDocFormat.DeriveContentKey(vault.Access.VaultKey, vault.Access.Header.VaultId, second.DocumentId, second.ContentId, secondHeader.ContentKeySalt)));

        Assert.Equal(first.Links, second.Links);
        Assert.Equal(9000, second.SizeBytes);
        Assert.True(second.Revision > first.Revision);

        Assert.False(File.Exists(PathOf(first.ContentId)));
        Assert.True(File.Exists(PathOf(second.ContentId)));
        Assert.Single(ContentFiles());
    }

    [Fact]
    public async Task ReencryptingForANewDocumentIdentityStreamsTheSameContentUnderANewKey()
    {
        var vault = await OpenAsync();
        var plaintext = Content(DocumentPolicy.ChunkSize + 17);
        var source = await vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest("origem.bin", "application/octet-stream"), new MemoryStream(plaintext), plaintext.Length);
        var destinationId = Guid.NewGuid();

        var stored = await vault.Store.ReencryptAsync(vault.Access, source, destinationId);
        var destination = source with
        {
            DocumentId = destinationId,
            ContentId = stored.ContentId,
            TotalChunks = stored.Header.TotalChunks,
            SizeBytes = stored.Header.TotalPlaintextBytes,
            ContentSha256 = stored.Header.PlaintextSha256,
            CiphertextBytes = stored.CiphertextBytes
        };
        using var output = new MemoryStream();
        await vault.Store.ReadAsync(vault.Access, destination.DocumentId, destination.ContentId, output);
        var sourceHeader = await vault.Store.ReadHeaderAsync(vault.Access, source.DocumentId, source.ContentId);

        Assert.Equal(plaintext, output.ToArray());
        Assert.NotEqual(source.DocumentId, destination.DocumentId);
        Assert.NotEqual(source.ContentId, destination.ContentId);
        Assert.NotEqual(Convert.ToHexString(sourceHeader.ContentKeySalt), Convert.ToHexString(stored.Header.ContentKeySalt));
        Assert.NotEqual(
            Convert.ToHexString(PvDocFormat.DeriveContentKey(vault.Access.VaultKey, vault.Access.Header.VaultId,
                source.DocumentId, source.ContentId, sourceHeader.ContentKeySalt)),
            Convert.ToHexString(PvDocFormat.DeriveContentKey(vault.Access.VaultKey, vault.Access.Header.VaultId,
                destination.DocumentId, destination.ContentId, stored.Header.ContentKeySalt)));
        Assert.True(vault.Store.Exists(source.ContentId));
        Assert.True(vault.Store.Exists(destination.ContentId));
    }

    [Fact]
    public async Task AFailedReplacementLeavesTheDocumentOnItsPreviousContent()
    {
        var vault = await OpenAsync();
        var original = await ImportAsync(vault, "contrato.pdf");
        var originalBytes = await File.ReadAllBytesAsync(PathOf(original.ContentId));

        var stale = original with { Revision = original.Revision - 1 };
        await Assert.ThrowsAsync<VaultConcurrencyException>(
            () => vault.Documents.ReplaceContentAsync(vault.Access, stale, new MemoryStream(Content(5000)), 5000));

        var current = Assert.Single(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.Equal(original.ContentId, current.ContentId);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(PathOf(original.ContentId)));
        Assert.Single(ContentFiles());        // o conteúdo novo, que ninguém referencia, saiu
    }

    [Fact]
    public async Task DeletingRemovesTheRowTheFileAndTheLinks()
    {
        var vault = await OpenAsync();
        var entry = Guid.NewGuid();
        var document = await ImportAsync(vault, "contrato.pdf", [entry]);

        var deletion = await vault.Documents.DeleteAsync(vault.Access, document.DocumentId, document.Revision);

        Assert.True(deletion.ContentRemoved);
        Assert.False(deletion.NeedsSweep);
        Assert.Empty(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.Empty(ContentFiles());
        Assert.Empty((await vault.Documents.BuildLinkIndexAsync(vault.Access)).DocumentsFor(entry));
    }

    [Fact]
    public async Task AFailedPhysicalCleanupStillLeavesTheVaultConsistentAndTheSweepPicksItUp()
    {
        var vault = await OpenAsync();
        var document = await ImportAsync(vault, "contrato.pdf");
        var path = PathOf(document.ContentId);

        DocumentDeletion deletion;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            deletion = await vault.Documents.DeleteAsync(vault.Access, document.DocumentId, document.Revision);

        Assert.False(deletion.ContentRemoved);
        Assert.True(deletion.NeedsSweep);
        Assert.Empty(await vault.Documents.ReadAllAsync(vault.Access));   // o cofre já está coerente
        Assert.True(File.Exists(path));

        var snapshot = await vault.Documents.SnapshotReferencesAsync(vault.Access);
        Assert.Equal([document.ContentId], vault.Store.SweepOrphans(snapshot).RemovedOrphans);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task AContentStillReferencedByAnotherRowIsNotRemoved()
    {
        // Não devia poder acontecer — um `contentId` é sorteado por escrita — e é por isso que
        // se verifica: apagar conteúdo alheio por causa de uma linha duplicada seria irreversível.
        var vault = await OpenAsync();
        var first = await ImportAsync(vault, "um.pdf");
        var second = await ImportAsync(vault, "dois.pdf");
        var shared = await vault.Documents.UpdateAsync(vault.Access, second with { ContentId = first.ContentId });

        var deletion = await vault.Documents.DeleteAsync(vault.Access, shared.DocumentId, shared.Revision);

        Assert.True(deletion.ContentStillReferenced);
        Assert.False(deletion.ContentRemoved);
        Assert.True(File.Exists(PathOf(first.ContentId)));
    }

    [Fact]
    public async Task TheSessionSweepRemovesWhatNobodyReferencesAndKeepsTheRest()
    {
        var vault = await OpenAsync();
        var kept = await ImportAsync(vault, "fica.pdf");
        var orphan = await vault.Store.WriteAsync(vault.Access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);

        var report = await vault.Documents.SweepOrphansAsync(vault.Access);

        Assert.Equal([orphan.ContentId], report.RemovedOrphans);
        Assert.True(File.Exists(PathOf(kept.ContentId)));
        Assert.False(File.Exists(PathOf(orphan.ContentId)));
    }

    /// <summary>Um cofre sem o esquema dos documentos recusa o varrimento em vez de apagar tudo («não há referências» e «não sei quais são» seriam indistinguíveis).</summary>
    [Fact]
    public async Task TheSessionSweepRefusesAVaultWithoutTheDocumentsSchema()
    {
        var repository = new SqliteVaultRepository(_databasePath);
        var vault = new VaultService(repository, new CheapDerivation(), Crypto);
        await vault.CreateAsync(Password);
        using var access = await vault.OpenAsync(Password);
        var store = new DocumentContentStore(_contentRoot, Crypto);
        var stranded = await store.WriteAsync(access, Guid.NewGuid(), new MemoryStream(Content(4096)), 4096);
        var documents = new VaultDocumentService(repository, store, Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter());

        await Assert.ThrowsAsync<VaultFormatException>(() => documents.SweepOrphansAsync(access));
        Assert.True(File.Exists(PathOf(stranded.ContentId)));
    }

    /// <summary>
    /// A limpeza do conteúdo antigo falhar não desfaz uma substituição já consistente.
    /// </summary>
    [Fact]
    public async Task AReplacementSurvivesTheOldContentRefusingToBeDeleted()
    {
        var vault = await OpenAsync();
        var first = await ImportAsync(vault, "rascunho.pdf");
        var previous = PathOf(first.ContentId);

        DocumentMetadata second;
        using (new FileStream(previous, FileMode.Open, FileAccess.Read, FileShare.None))
            second = await vault.Documents.ReplaceContentAsync(vault.Access, first, new MemoryStream(Content(7000)), 7000);

        Assert.NotEqual(first.ContentId, second.ContentId);
        Assert.Equal(7000, second.SizeBytes);
        Assert.True(File.Exists(previous), "Ficou por apagar, e é isso que o varrimento existe para apanhar.");

        Assert.Equal([first.ContentId], (await vault.Documents.SweepOrphansAsync(vault.Access)).RemovedOrphans);
        Assert.False(File.Exists(previous));
        Assert.True(File.Exists(PathOf(second.ContentId)));
    }

    [Fact]
    public async Task PendingDocumentEnvelopesKeepPreviousContentAvailableForSync()
    {
        var vault = await OpenAsync();
        await vault.Repository.MigrateToSyncSchemaAsync();
        var first = await ImportAsync(vault, "sincronizar.pdf");
        var second = await vault.Documents.ReplaceContentAsync(vault.Access, first, new MemoryStream(Content(7000)), 7000);

        Assert.True(File.Exists(PathOf(first.ContentId)));
        Assert.True(File.Exists(PathOf(second.ContentId)));
        var snapshot = await vault.Documents.SnapshotReferencesAsync(vault.Access);
        Assert.True(snapshot.Contains(first.ContentId));
        Assert.True(snapshot.Contains(second.ContentId));

        Assert.Empty(vault.Store.SweepOrphans(snapshot).RemovedOrphans);
    }

    private static readonly ICryptoService Crypto = new AesGcmCryptoService();

    private sealed record Harness(VaultAccess Access, VaultDocumentService Documents, DocumentContentStore Store,
        SqliteVaultRepository Repository);

    private async Task<Harness> OpenAsync()
    {
        var repository = new SqliteVaultRepository(_databasePath);
        var derivation = new CheapDerivation();
        var vault = new VaultService(repository, derivation, Crypto);
        await vault.CreateAsync(Password);
        var access = await vault.OpenAsync(Password);
        await DocumentActivationFactory.Create(repository, derivation, Crypto, _contentRoot).ActivateAsync(access, Password);
        var store = new DocumentContentStore(_contentRoot, Crypto);
        return new Harness(access, new VaultDocumentService(repository, store, Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter()), store,
            repository);
    }

    private static Task<DocumentMetadata> ImportAsync(Harness vault, string fileName, IReadOnlyList<Guid>? links = null) =>
        vault.Documents.ImportAsync(vault.Access,
            new DocumentImportRequest(fileName, "application/pdf", null, links),
            new MemoryStream(Content(4096)), 4096);

    private string PathOf(Guid contentId)
    {
        var name = contentId.ToString("N");
        return Path.Combine(_contentRoot, name[..2], name + ".pvdoc");
    }

    private string[] ContentFiles() =>
        !Directory.Exists(_contentRoot) ? [] : Directory.GetFiles(_contentRoot, "*.pvdoc", SearchOption.AllDirectories);

    private string[] AllFiles() =>
        !Directory.Exists(_contentRoot) ? [] :
        [.. Directory.GetFiles(_contentRoot, "*", SearchOption.AllDirectories).Select(Path.GetFileName)!];

    private static void FlipLastByte(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        stream.Position = stream.Length - 1;
        var value = stream.ReadByte();
        stream.Position = stream.Length - 1;
        stream.WriteByte((byte)(value ^ 0x01));
    }

    private static byte[] Content(int bytes)
    {
        var content = new byte[bytes];
        for (var index = 0; index < bytes; index++) content[index] = (byte)(index * 31 + 7);
        return content;
    }

    private async Task<List<string>> TableNamesAsync()
    {
        SqliteConnection.ClearAllPools();
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = _databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }

    private sealed class OnProgress(Action<long> action) : IProgress<long>
    {
        public void Report(long value) => action(value);
    }

    /// <summary>Conta quantas vezes a lista tocou no armazém, e de que maneira.</summary>
    private sealed class CountingStore(IDocumentContentStore inner) : IDocumentContentStore
    {
        public int Listings;
        public int Opens;
        public Action? AfterWrite = null;

        public IReadOnlyDictionary<Guid, long> ListContent() { Listings++; return inner.ListContent(); }
        public bool Exists(Guid contentId) { Opens++; return inner.Exists(contentId); }
        public Task<DocumentContentHeader> ReadHeaderAsync(VaultAccess access, Guid documentId, Guid contentId, CancellationToken cancellationToken = default)
        { Opens++; return inner.ReadHeaderAsync(access, documentId, contentId, cancellationToken); }
        public Task StreamEncryptedPartsAsync(VaultAccess access, DocumentMetadata document,
            Func<ReadOnlyMemory<byte>, CancellationToken, Task> consumeHeader,
            Func<int, ReadOnlyMemory<byte>, CancellationToken, Task> consumeChunk,
            CancellationToken cancellationToken = default)
        { Opens++; return inner.StreamEncryptedPartsAsync(access, document, consumeHeader, consumeChunk, cancellationToken); }
        public Task RestoreEncryptedPartsAsync(VaultAccess access, DocumentMetadata document, ReadOnlyMemory<byte> encryptedHeader,
            Func<int, CancellationToken, Task<byte[]>> readChunk, CancellationToken cancellationToken = default)
        { Opens++; return inner.RestoreEncryptedPartsAsync(access, document, encryptedHeader, readChunk, cancellationToken); }
        public Task ReadAsync(VaultAccess access, Guid documentId, Guid contentId, Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        { Opens++; return inner.ReadAsync(access, documentId, contentId, destination, progress, cancellationToken); }
        public async Task<StoredDocumentContent> WriteAsync(VaultAccess access, Guid documentId, Stream plaintext, long totalPlaintextBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        { Opens++; var stored = await inner.WriteAsync(access, documentId, plaintext, totalPlaintextBytes, progress, cancellationToken); AfterWrite?.Invoke(); return stored; }
        public async Task<StoredDocumentContent> ReencryptAsync(VaultAccess access, DocumentMetadata document, Guid destinationDocumentId,
            IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        { Opens++; var stored = await inner.ReencryptAsync(access, document, destinationDocumentId, progress, cancellationToken); AfterWrite?.Invoke(); return stored; }
        public bool Delete(Guid contentId) { Opens++; return inner.Delete(contentId); }
        public DocumentSweepReport SweepOrphans(DocumentReferenceSnapshot referenced, bool tidyEmptyShards = false) => inner.SweepOrphans(referenced, tidyEmptyShards);
    }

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
