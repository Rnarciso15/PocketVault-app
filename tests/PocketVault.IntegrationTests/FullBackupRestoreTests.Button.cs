// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Backups;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Vaults;
using PocketVault.Core.Backups;
using PocketVault.Core.Documents;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

/// <summary>
/// O caminho do botão «Criar backup»: sessão → coordenador → escritor → <c>FullBackupService</c>.
/// </summary>
/// <remarks>
/// Tudo sintético: duas «instalações» em pastas de saída dos testes, passwords e nomes de
/// documentos inventados, derivação barata. Nenhum cofre real nem SQL Server.
/// </remarks>
public sealed partial class FullBackupRestoreTests
{
    private const string ConfidentialName = "contrato-confidencial-sintetico.pdf";

    private static async Task<(IVaultSession Session, VaultSessionManager Manager)> UnlockAsync(Installation installation)
    {
        var vault = new VaultService(new SqliteVaultRepository(installation.DatabasePath), new CheapDerivation(), new PocketVault.Infrastructure.Cryptography.AesGcmCryptoService());
        var manager = new VaultSessionManager(vault);
        return (await manager.UnlockAsync(Password), manager);
    }

    private static SessionFullBackupService ButtonService(Installation installation, Func<string, long>? freeSpace = null) =>
        new(new FullBackupWriter(new FullBackupService(installation.DatabasePath, installation.ContentRoot, installation.BackupDirectory,
            new PocketVault.Infrastructure.Cryptography.AesGcmCryptoService(), freeSpace), installation.BackupDirectory),
            new ApplicationOperationCoordinator());

    private static string[] BackupFiles(Installation installation) =>
        [.. Directory.GetFiles(installation.BackupDirectory).Select(Path.GetFileName).Order()!];

    private static string HashOf(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static Dictionary<string, string> ContentHashes(Installation installation) =>
        Directory.Exists(installation.ContentRoot)
            ? Directory.GetFiles(installation.ContentRoot, "*.pvdoc", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetFileName(path), HashOf)
            : [];

    [Fact]
    public async Task TheButtonPathWritesAValidFullBackupThatCarriesTheDocumentContent()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta");
        await origin.ImportAsync(ConfidentialName, DocumentPolicy_ChunkPlus());
        await origin.ImportAsync("recibo.pdf", 4096);
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            var summary = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None);

            Assert.True(summary.Descriptor.IsFull);
            Assert.EndsWith(".pvbak-full", summary.Descriptor.FileName);
            Assert.Equal(2, summary.DocumentsIncluded);
            Assert.Equal(0, summary.DocumentsMissing);
            Assert.Equal([summary.Descriptor.FileName], BackupFiles(origin));

            var path = Path.Combine(origin.BackupDirectory, summary.Descriptor.FileName);
            await using var input = File.OpenRead(path);
            var manifest = await PvBakFullFormat.ReadManifestAsync(input);
            Assert.Equal(3, manifest.Members.Count);
            var onDisk = ContentHashes(origin);
            foreach (var member in manifest.Members.Where(member => member.Kind == FullBackupMemberKind.Document))
            {
                // O que o manifesto promete é o que está no acervo: mesmos bytes cifrados.
                var file = Path.GetFileName(member.Name);
                Assert.Equal(onDisk[file], Convert.ToHexString(SHA256.HashData(ExtractMember(path, manifest, member))));
            }
        }
        finally { await manager.DisposeAsync(); }
    }

    [Fact]
    public async Task TheBackupNeverExposesDocumentNamesInTheFileNameOrInTheContainerBytes()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync(ConfidentialName, 4096);
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            var summary = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None);
            var bytes = await File.ReadAllBytesAsync(Path.Combine(origin.BackupDirectory, summary.Descriptor.FileName));

            Assert.DoesNotContain("contrato", summary.Descriptor.FileName, StringComparison.OrdinalIgnoreCase);
            Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(ConfidentialName)) < 0, "O nome do documento aparece em claro no contentor.");
            Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("contrato")) < 0);
        }
        finally { await manager.DisposeAsync(); }
    }

    [Fact]
    public async Task ABackupOfAVaultWithoutDocumentsIsStillAFullBackupAndRestores()
    {
        var origin = new Installation(Path.Combine(_root, "sem-documentos"));
        await origin.CreateAsync(Password, activateDocuments: false);
        await origin.AddEntryAsync("conta-sem-documentos");
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            var summary = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None);
            Assert.True(summary.Descriptor.IsFull);
            Assert.Equal(0, summary.DocumentsIncluded);

            var fresh = NewEmptyInstallation("fresh");
            await using (var restore = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, summary.Descriptor.FileName), Password))
            {
                Assert.True(restore.Plan.IsComplete);
                await restore.CompleteAsync(allowPartial: false);
            }
            var restored = await fresh.OpenAsync();
            Assert.Equal(["conta-sem-documentos"], await restored.ReadEntryNamesAsync());
            restored.Dispose();
        }
        finally { await manager.DisposeAsync(); }
    }

    [Fact]
    public async Task ARestoreFromTheButtonBackupIntoACleanFolderRecoversEntriesNotesMetadataAndDocumentBytes()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta");
        await origin.AddNoteAsync("Runbook");
        await origin.ImportAsync(ConfidentialName, DocumentPolicy_ChunkPlus());
        await origin.ImportAsync("recibo.pdf", 4096);
        var originalDocuments = await origin.Documents.ReadAllAsync(origin.Access);
        var plain = new Dictionary<Guid, string>();
        foreach (var document in originalDocuments)
        {
            using var content = new MemoryStream();
            await origin.Documents.ReadContentAsync(origin.Access, document, content);
            plain[document.DocumentId] = Convert.ToHexString(SHA256.HashData(content.ToArray()));
        }
        var originalHashes = ContentHashes(origin);

        var (session, manager) = await UnlockAsync(origin);
        FullBackupSummary summary;
        try { summary = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None); }
        finally { await manager.DisposeAsync(); }

        var fresh = NewEmptyInstallation("fresh");
        await using (var restore = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, summary.Descriptor.FileName), Password))
        {
            Assert.True(restore.Plan.IsComplete);
            var outcome = await restore.CompleteAsync(allowPartial: false);
            Assert.Equal(2, outcome.DocumentsPromoted);
        }

        var restored = await fresh.OpenAsync();
        Assert.Equal(["conta"], await restored.ReadEntryNamesAsync());
        Assert.Equal(["Runbook"], await restored.ReadNoteTitlesAsync());
        var documents = await restored.Documents.ReadAllAsync(restored.Access);
        static string[] Describe(IEnumerable<DocumentMetadata> items) =>
            [.. items.OrderBy(d => d.DocumentId).Select(d => $"{d.DocumentId:N}|{d.FileName}|{d.SizeBytes}")];
        Assert.Equal(Describe(originalDocuments), Describe(documents));
        foreach (var document in documents)
        {
            using var content = new MemoryStream();
            await restored.Documents.ReadContentAsync(restored.Access, document, content);
            Assert.Equal(plain[document.DocumentId], Convert.ToHexString(SHA256.HashData(content.ToArray())));
        }
        Assert.Equal(originalHashes.OrderBy(pair => pair.Key), ContentHashes(fresh).OrderBy(pair => pair.Key));
        restored.Dispose();
    }

    [Fact]
    public async Task TheButtonBackupStillAsksForTheMasterPasswordAndRefusesAWrongOne()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("recibo.pdf", 4096);
        var (session, manager) = await UnlockAsync(origin);
        FullBackupSummary summary;
        try { summary = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None); }
        finally { await manager.DisposeAsync(); }

        var fresh = NewEmptyInstallation("fresh");
        await Assert.ThrowsAnyAsync<Exception>(() => fresh.Restore().PrepareAsync(
            Path.Combine(origin.BackupDirectory, summary.Descriptor.FileName), "outra-password-sintetica"u8.ToArray()));
        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task CancellingInTheMiddleLeavesNoFilesAndTheVaultIntact()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("a-manter");
        await origin.ImportAsync("um.pdf", 400_000);
        await origin.ImportAsync("dois.pdf", 400_000);
        var fingerprint = origin.DatabaseFingerprint();
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            using var cancellation = new CancellationTokenSource();
            var reports = 0;
            // Cancela-se dentro do próprio relé de progresso, a meio da escrita do contentor.
            var progress = new OnBytes(_ => { if (reports++ == 3) cancellation.Cancel(); });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ButtonService(origin).CreateAsync(session, progress, cancellation.Token));
        }
        finally { await manager.DisposeAsync(); }

        Assert.Empty(BackupFiles(origin));
        Assert.Equal(fingerprint, origin.DatabaseFingerprint());
        var reopened = await origin.OpenAsync();
        Assert.Equal(["a-manter"], await reopened.ReadEntryNamesAsync());
        Assert.Equal(2, (await reopened.Documents.ReadAllAsync(reopened.Access)).Count);
    }

    [Fact]
    public async Task NotEnoughFreeSpaceFailsCleanlyBeforeWritingTheContainer()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("grande.pdf", 300_000);
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            var failure = await Assert.ThrowsAsync<InsufficientBackupSpaceException>(() =>
                ButtonService(origin, freeSpace: _ => 1024).CreateAsync(session, null, CancellationToken.None));
            Assert.True(failure.RequiredBytes > 300_000);
            Assert.Equal(1024, failure.AvailableBytes);
        }
        finally { await manager.DisposeAsync(); }

        Assert.Empty(BackupFiles(origin));
    }

    [Fact]
    public async Task AnIoFailureWhileReadingADocumentLeavesNoPartialFile()
    {
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("bloqueado.pdf", 200_000);
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            // Um ficheiro aberto em exclusivo por outro processo: a leitura falha a meio da escrita.
            using var exclusive = new FileStream(origin.ContentPath(document.ContentId), FileMode.Open, FileAccess.Read, FileShare.None);
            await Assert.ThrowsAnyAsync<IOException>(() => ButtonService(origin).CreateAsync(session, null, CancellationToken.None));
        }
        finally { await manager.DisposeAsync(); }

        Assert.Empty(BackupFiles(origin));
    }

    [Fact]
    public async Task LockingTheVaultDuringTheBackupStopsItWithoutLeavingFiles()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 400_000);
        await origin.ImportAsync("dois.pdf", 400_000);
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            var reports = 0;
            var progress = new OnBytes(_ => { if (reports++ == 2) session.Revoke(); });
            await Assert.ThrowsAnyAsync<Exception>(() => ButtonService(origin).CreateAsync(session, progress, CancellationToken.None));
        }
        finally { await manager.DisposeAsync(); }

        Assert.Empty(BackupFiles(origin));
    }

    [Fact]
    public async Task DocumentsMissingFromTheDiskAreCountedButNeverNamed()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("presente.pdf", 4096);
        var lost = await origin.ImportAsync(ConfidentialName, 8192);
        File.Delete(origin.ContentPath(lost.ContentId));
        var (session, manager) = await UnlockAsync(origin);
        try
        {
            var summary = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None);
            Assert.Equal(1, summary.DocumentsIncluded);
            Assert.Equal(1, summary.DocumentsMissing);
        }
        finally { await manager.DisposeAsync(); }
    }

    [Fact]
    public async Task TheEstimateIsTheDatabasePlusTheDocumentFilesWithoutNeedingKeys()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 10_000);
        await origin.ImportAsync("dois.pdf", 20_000);
        SqliteConnection.ClearAllPools();

        var estimate = await ButtonService(origin).EstimateAsync(CancellationToken.None);

        var documentBytes = Directory.GetFiles(origin.ContentRoot, "*.pvdoc", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        Assert.Equal(documentBytes, estimate.DocumentBytes);
        Assert.Equal(2, estimate.DocumentFiles);
        Assert.Equal(new FileInfo(origin.DatabasePath).Length, estimate.DatabaseBytes);
        Assert.Equal(estimate.DatabaseBytes + estimate.DocumentBytes, estimate.TotalBytes);
    }

    [Fact]
    public async Task TheListShowsBothKindsAndIgnoresTemporaries()
    {
        var origin = await NewInstallationAsync("origin");
        var quick = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).CreateAsync();
        var (session, manager) = await UnlockAsync(origin);
        FullBackupSummary full;
        try { full = await ButtonService(origin).CreateAsync(session, null, CancellationToken.None); }
        finally { await manager.DisposeAsync(); }
        await File.WriteAllBytesAsync(Path.Combine(origin.BackupDirectory, ".backup-x.pvbak-full.tmp"), [1, 2, 3]);

        var listed = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).ListAsync();

        Assert.Equal(new[] { quick.FileName, full.Descriptor.FileName }.Order(), listed.Select(item => item.FileName).Order());
        Assert.Contains(listed, item => item.IsFull && item.FileName == full.Descriptor.FileName);
        Assert.Contains(listed, item => !item.IsFull && item.FileName == quick.FileName);
    }

    [Fact]
    public async Task RetentionKeepsTheTenNewestFullBackupsAndLeavesForeignFilesAlone()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta");
        var foreign = Path.Combine(origin.BackupDirectory, "alheio.pvbak-full");
        await File.WriteAllBytesAsync(foreign, "isto não é um backup"u8.ToArray());
        var quick = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).CreateAsync();
        var (session, manager) = await UnlockAsync(origin);
        var created = new List<string>();
        try
        {
            var service = ButtonService(origin);
            for (var index = 0; index < 12; index++)
            {
                var summary = await service.CreateAsync(session, null, CancellationToken.None);
                created.Add(summary.Descriptor.FileName);
                File.SetCreationTimeUtc(Path.Combine(origin.BackupDirectory, summary.Descriptor.FileName), DateTime.UtcNow.AddMinutes(-(12 - index)));
            }
        }
        finally { await manager.DisposeAsync(); }

        // A retenção corre depois de cada criação; com as datas acertadas, corre-se uma última vez.
        var final = await ButtonService(origin).CreateAsync((await UnlockAsync(origin)).Session, null, CancellationToken.None);
        var remaining = Directory.GetFiles(origin.BackupDirectory, "*.pvbak-full").Select(Path.GetFileName).ToHashSet();

        Assert.Equal(10, remaining.Count(name => name != "alheio.pvbak-full"));
        Assert.Contains("alheio.pvbak-full", remaining);
        Assert.Contains(final.Descriptor.FileName, remaining);
        Assert.DoesNotContain(created[0], remaining);
        Assert.True(File.Exists(Path.Combine(origin.BackupDirectory, quick.FileName)), "A retenção dos completos não toca nos rápidos.");
        Assert.Equal("isto não é um backup", await File.ReadAllTextAsync(foreign));
    }

    private static int DocumentPolicy_ChunkPlus() => PocketVault.Core.Documents.DocumentPolicy.ChunkSize + 512;

    private static byte[] ExtractMember(string path, FullBackupManifest manifest, FullBackupMember wanted)
    {
        using var input = File.OpenRead(path);
        _ = PvBakFullFormat.ReadManifestAsync(input).GetAwaiter().GetResult();
        foreach (var member in manifest.Members)
        {
            var length = PvBakFullFormat.ReadMemberLengthAsync(input, member.Kind).GetAwaiter().GetResult();
            using var copy = new MemoryStream();
            _ = PvBakFullFormat.CopyMemberAsync(input, copy, length).GetAwaiter().GetResult();
            if (member.Name == wanted.Name && member.Kind == wanted.Kind) return copy.ToArray();
        }
        throw new InvalidOperationException("Membro não encontrado.");
    }

    private sealed class OnBytes(Action<long> action) : IProgress<long>
    {
        public void Report(long value) => action(value);
    }
}
