// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Documents;
using PocketVault.Core.Notes;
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
    /// <summary>Uma recuperação que falha não desfaz um restauro que já está feito.</summary>
    [Fact]
    public async Task ContentThatRefusesToBeDeletedDoesNotFailTheRestore()
    {
        var pen = await NewInstallationAsync("pen");
        var kept = await pen.ImportAsync("antes.pdf", 4096);
        var result = await pen.FullBackup().CreateAsync(pen.Access);

        var later = await pen.ImportAsync("depois.pdf", 4096);
        var stubborn = Directory.GetFiles(pen.ContentRoot, $"{later.ContentId:N}.pvdoc", SearchOption.AllDirectories).Single();
        pen.Dispose();

        RestoreOutcome outcome;
        using (new FileStream(stubborn, FileMode.Open, FileAccess.Read, FileShare.None))
        await using (var session = await pen.Restore().PrepareAsync(Path.Combine(pen.BackupDirectory, result.Descriptor.FileName), Password))
            outcome = await session.CompleteAsync(allowPartial: false);

        Assert.Equal(0, outcome.DocumentsReclaimed);
        Assert.True(File.Exists(stubborn), "Ficou por apagar, e o restauro seguiu na mesma.");

        var restored = await pen.OpenAsync();
        Assert.Equal([kept.ContentId], (await restored.Documents.ReadAllAsync(restored.Access)).Select(document => document.ContentId));
        restored.Dispose();
    }

    /// <summary>
    /// Um cofre restaurado sem o esquema dos documentos também recupera o espaço.
    /// </summary>
    /// <remarks>
    /// O caso que o varrimento por sessão nunca poderia apanhar: sem tabela de documentos não há
    /// lista de referências, e o varrimento recusa-se — com razão — a adivinhar. Aqui a lista
    /// existe, veio da base de dados preparada, e está vazia. É a única altura em que se sabe
    /// que «vazia» quer mesmo dizer vazia.
    /// </remarks>
    [Fact]
    public async Task ARestoredVaultWithoutDocumentsStillReclaimsTheContentLeftBehind()
    {
        var pen = await NewInstallationAsync("pen");
        await pen.AddEntryAsync("conta");
        var result = await pen.FullBackup().CreateAsync(pen.Access);

        await pen.ImportAsync("depois.pdf", 4096);
        Assert.Single(ContentIdsOn(pen));
        pen.Dispose();

        await using (var session = await pen.Restore().PrepareAsync(Path.Combine(pen.BackupDirectory, result.Descriptor.FileName), Password))
            Assert.Equal(1, (await session.CompleteAsync(allowPartial: false)).DocumentsReclaimed);

        Assert.Empty(ContentIdsOn(pen));
    }

    [Fact]
    public async Task TheMarkSurvivesLockingAndUnlockingAndDoesNotClearItself()
    {
        var fresh = await PartiallyRestoredAsync();

        for (var round = 0; round < 3; round++)
        {
            var session = await fresh.OpenAsync();
            var health = await session.Health().RecalculateAsync(session.Access);
            Assert.NotNull(health);
            Assert.Single(health.MissingDocuments);
            session.Dispose();
        }
    }

    [Fact]
    public async Task TheMarkGoesAwayWhenTheContentFinallyArrives()
    {
        var (fresh, origin, lost) = await PartiallyRestoredWithSourceAsync();

        var target = fresh.ContentPath(lost.ContentId);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(origin.ContentPath(lost.ContentId), target);

        var session = await fresh.OpenAsync();
        Assert.Null(await session.Health().RecalculateAsync(session.Access));
        Assert.Null(await session.Health().ReadAsync(session.Access));
        session.Dispose();
    }

    [Fact]
    public async Task TheMarkGoesAwayWhenTheDocumentIsDeletedInstead()
    {
        // Aceitar a perda é uma ação real: apagar o documento. Sai da lista por ser verdade e
        // não por ser conveniente — não há botão para esconder isto.
        var (fresh, _, lost) = await PartiallyRestoredWithSourceAsync();

        var session = await fresh.OpenAsync();
        var document = (await session.Documents.ReadAllAsync(session.Access)).Single(d => d.DocumentId == lost.DocumentId);
        await session.Documents.DeleteAsync(session.Access, document.DocumentId, document.Revision);

        Assert.Null(await session.Health().RecalculateAsync(session.Access));
        session.Dispose();
    }

    [Fact]
    public async Task RecalculatingWithoutAnyChangeWritesNothing()
    {
        var fresh = await PartiallyRestoredAsync();
        var session = await fresh.OpenAsync();
        var before = fresh.DatabaseFingerprint();

        Assert.NotNull(await session.Health().RecalculateAsync(session.Access));
        session.Dispose();

        Assert.Equal(before, fresh.DatabaseFingerprint());
    }
}
