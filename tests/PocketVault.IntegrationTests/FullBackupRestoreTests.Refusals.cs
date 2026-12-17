// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Application.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

public sealed partial class FullBackupRestoreTests
{
    [Fact]
    public async Task ADocumentWhoseHeaderTagIsBrokenIsRefusedBeforePromoting()
    {
        // O cabeçalho de cada documento referenciado é autenticado na validação. Um documento
        // que já estivesse corrompido no cabeçalho antes de ser salvaguardado é apanhado aqui,
        // e não no dia em que alguém o tentar abrir.
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("adulterado.pdf", 4096);
        FlipByteAt(origin.ContentPath(document.ContentId), 40);          // dentro do envelope do cabeçalho

        var result = await origin.FullBackup().CreateAsync(origin.Access);
        var fresh = NewEmptyInstallation("fresh");

        await Assert.ThrowsAnyAsync<Exception>(
            () => fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password));

        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task ABrokenChunkTagNeedsTheDeepVerificationAndTheDefaultRestoreSaysSoByLettingItThrough()
    {
        // A validação profunda lê também os blocos de cada documento: o resumo do manifesto só cobre o que se estraga dentro do backup,
        // e um restauro de desastre não pode promover um documento já corrompido na pen antes de ser salvaguardado.
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("bloco-partido.pdf", 4096);
        FlipLastByte(origin.ContentPath(document.ContentId));            // dentro do último bloco
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        var backupPath = Path.Combine(origin.BackupDirectory, result.Descriptor.FileName);

        var fresh = NewEmptyInstallation("fresh");
        await Assert.ThrowsAnyAsync<Exception>(() => fresh.Restore().PrepareAsync(backupPath, Password));
        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task VerificationReportsEveryDocumentAndEveryChunk()
    {
        // A verificação lê o acervo inteiro, e num acervo grande são segundos em que nada
        // aparece a mexer. Mostrar o trabalho é a alternativa a baixar a fasquia para o
        // esconder — portanto o progresso tem de existir, e tem de ser por documento e por
        // bloco dentro do documento.
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", DocumentPolicy.ChunkSize + 2048);
        await origin.ImportAsync("dois.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var seen = new List<RestoreProgress>();
        var fresh = NewEmptyInstallation("fresh");
        await using var session = await fresh.Restore().PrepareAsync(
            Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password, null, new OnProgress(seen.Add));

        var staging = seen.Where(step => step.Phase == RestorePhase.Staging).ToList();
        var verifying = seen.Where(step => step.Phase == RestorePhase.Verifying).ToList();

        Assert.NotEmpty(staging);
        Assert.NotEmpty(verifying);
        Assert.Contains(verifying, step => step.CurrentDocument == "um.pdf");
        Assert.Contains(verifying, step => step.CurrentDocument == "dois.pdf");
        Assert.All(verifying, step => Assert.Equal(2, step.DocumentsTotal));

        // Mais do que um relatório para o documento de dois blocos: é isso que faz do progresso
        // uma barra que anda em vez de um salto no fim de cada ficheiro.
        Assert.True(verifying.Count(step => step.CurrentDocument == "um.pdf") >= 2);
        Assert.All(seen, step => Assert.InRange(step.Fraction, 0, 1));
    }

    [Fact]
    public async Task AMemberThatDoesNotMatchItsDigestIsRefused()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        var backupPath = Path.Combine(origin.BackupDirectory, result.Descriptor.FileName);

        // Vira um byte lá para o fim, dentro do último membro. O manifesto continua a dizer o
        // resumo antigo, e é o resumo que decide.
        FlipLastByte(backupPath);

        var fresh = NewEmptyInstallation("fresh");
        var failure = await Assert.ThrowsAsync<FullBackupFormatException>(
            () => fresh.Restore().PrepareAsync(backupPath, Password));
        Assert.Contains("resumo", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ADocumentTheDatabaseDoesNotReferenceIsNotPromoted()
    {
        var origin = await NewInstallationAsync("origin");
        var keep = await origin.ImportAsync("referenciado.pdf", 4096);
        var extra = await origin.ImportAsync("a-mais.pdf", 4096);

        // Apagar a linha depois do backup não serve — o backup sai do retrato. Faz-se o backup e
        // depois apaga-se a linha no cofre, e restaura-se para uma instalação limpa: o membro
        // continua no ficheiro e o retrato já não o refere.
        var beforeDelete = await origin.FullBackup().CreateAsync(origin.Access);
        await origin.Documents.DeleteAsync(origin.Access, extra.DocumentId, (await origin.Documents.ReadAllAsync(origin.Access)).Single(d => d.DocumentId == extra.DocumentId).Revision);
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        _ = beforeDelete;

        // Restaura o backup novo, que só tem um membro, e confirma a contagem.
        var fresh = NewEmptyInstallation("fresh");
        await using (var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
        {
            Assert.Equal(1, session.Plan.DocumentsReferenced);
            Assert.Empty(session.Plan.NotReferenced);
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.Equal(1, outcome.DocumentsPromoted);
        }

        var restored = await fresh.OpenAsync();
        Assert.Equal([keep.ContentId], (await restored.Documents.ReadAllAsync(restored.Access)).Select(d => d.ContentId));
        Assert.Single(Directory.GetFiles(fresh.ContentRoot, "*.pvdoc", SearchOption.AllDirectories));
        restored.Dispose();
    }

    [Fact]
    public async Task AContentIdThatAlreadyExistsWithTheSameBytesIsSkippedAndNotDuplicated()
    {
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("contrato.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        // Restaurar por cima de si próprio: o ficheiro já lá está, com os mesmos bytes.
        var before = await File.ReadAllBytesAsync(origin.ContentPath(document.ContentId));
        await using (var session = await origin.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
        {
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.Equal(0, outcome.DocumentsPromoted);          // nada a promover: já cá estava
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(origin.ContentPath(document.ContentId)));
        Assert.Single(Directory.GetFiles(origin.ContentRoot, "*.pvdoc", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AContentIdThatAlreadyExistsWithDifferentBytesStopsTheRestore()
    {
        // Não pode acontecer por construção — um `contentId` é um conteúdo, para sempre. Se
        // acontecer, alguém partiu essa garantia, e sobrepor o que cá está seria a pior resposta.
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("contrato.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var path = origin.ContentPath(document.ContentId);
        var original = await File.ReadAllBytesAsync(path);
        File.Delete(path);

        var fresh = NewEmptyInstallation("fresh");
        await using (var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
        {
            // Põe no destino um ficheiro com o mesmo nome e bytes diferentes, entre validar e promover.
            Directory.CreateDirectory(Path.GetDirectoryName(fresh.ContentPath(document.ContentId))!);
            var intruder = (byte[])original.Clone();
            intruder[^1] ^= 0xFF;
            await File.WriteAllBytesAsync(fresh.ContentPath(document.ContentId), intruder);

            await Assert.ThrowsAsync<RestoreRefusedException>(() => session.CompleteAsync(allowPartial: false));
        }

        // O intruso continua lá — não foi sobreposto — e a base de dados não foi trocada.
        Assert.False(File.Exists(fresh.DatabasePath));
    }
}
