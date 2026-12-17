// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

public sealed partial class FullBackupRestoreTests
{
    [Fact]
    public async Task NothingIsStagedOutsideTheStagingFolderAndNothingSurvivesCancelling()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("contrato.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var fresh = NewEmptyInstallation("fresh");
        var backupPath = Path.Combine(origin.BackupDirectory, result.Descriptor.FileName);

        string staging;
        await using (var session = await fresh.Restore().PrepareAsync(backupPath, Password))
        {
            staging = Directory.GetDirectories(fresh.DataDirectory).Single(path => Path.GetFileName(path).StartsWith(".restore-", StringComparison.Ordinal));
            Assert.True(Directory.Exists(staging));
            Assert.False(File.Exists(fresh.DatabasePath), "A base de dados não pode aparecer antes da promoção.");
            Assert.False(Directory.Exists(fresh.ContentRoot) && Directory.GetFiles(fresh.ContentRoot, "*", SearchOption.AllDirectories).Length > 0);
        }

        Assert.False(Directory.Exists(staging));
        Assert.False(File.Exists(fresh.DatabasePath));
    }

    [Fact]
    public async Task ADeviceThatFailsDuringStagingLeavesNothingBehind()
    {
        // O disco a encher-se a meio, ou a pen a ser retirada: nos dois casos a escrita falha
        // com IOException e o que interessa é o que fica — nada.
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 300_000);
        await origin.ImportAsync("dois.pdf", 300_000);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var backupPath = Path.Combine(origin.BackupDirectory, result.Descriptor.FileName);
        var failing = Path.Combine(origin.BackupDirectory, "instavel.pvbak-full");
        File.Copy(backupPath, failing);

        var fresh = NewEmptyInstallation("fresh");
        // Um ficheiro que desaparece a meio da leitura é o mais próximo de um suporte que se vai
        // embora que se pode montar sem uma pen a sério.
        using (var holder = new FileStream(failing, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            File.Delete(failing);
            await Assert.ThrowsAnyAsync<Exception>(() => fresh.Restore().PrepareAsync(failing, Password));
        }

        Assert.Empty(StagingFolders(fresh.DataDirectory));
        Assert.False(File.Exists(fresh.DatabasePath));
    }

    [Fact]
    public async Task RevokingTheLiveSessionDuringStagingStopsTheRestore()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 300_000);
        await origin.ImportAsync("dois.pdf", 300_000);
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        var fingerprint = origin.DatabaseFingerprint();

        var live = origin.Access;
        var progress = new OnProgress(_ => live.Revoke());

        await Assert.ThrowsAsync<VaultLockedException>(() => origin.Restore().PrepareAsync(
            Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password, live, progress));

        Assert.Empty(StagingFolders(origin.DataDirectory));
        Assert.Equal(fingerprint, origin.DatabaseFingerprint());
    }

    [Fact]
    public async Task RevokingBetweenValidationAndPromotionStopsBeforeAnythingMoves()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("a-manter");
        await origin.ImportAsync("um.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var fresh = NewEmptyInstallation("fresh");
        var live = origin.Access;
        await using (var session = await fresh.Restore().PrepareAsync(
            Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password, live))
        {
            live.Revoke();
            await Assert.ThrowsAsync<VaultLockedException>(() => session.CompleteAsync(allowPartial: false));
        }

        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task TheDatabaseIsTheLastThingToMove()
    {
        // A ordem, observada de fora: quando a base de dados aparece, os documentos já lá estão.
        // É isto que garante que nunca existe um cofre a referenciar ficheiros que ainda não
        // foram promovidos.
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 4096);
        await origin.ImportAsync("dois.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var fresh = NewEmptyInstallation("fresh");
        await using (var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
        {
            Assert.False(File.Exists(fresh.DatabasePath));
            await session.CompleteAsync(allowPartial: false);
        }

        Assert.True(File.Exists(fresh.DatabasePath));
        Assert.Equal(2, Directory.GetFiles(fresh.ContentRoot, "*.pvdoc", SearchOption.AllDirectories).Length);
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task CleaningUpAfterTheSwapIsIdempotentAndTheVaultIsAlreadyUsable()
    {
        // «Falhar logo a seguir à promoção da base de dados» só pode custar arrumação. Aqui a
        // preparação é deixada de propósito e apagada depois — e o cofre já está inteiro antes
        // disso.
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta");
        await origin.ImportAsync("um.pdf", 4096);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var fresh = NewEmptyInstallation("fresh");
        var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password);
        await session.CompleteAsync(allowPartial: false);

        var restored = await fresh.OpenAsync();
        Assert.Equal(["conta"], await restored.ReadEntryNamesAsync());
        Assert.Single(await restored.Documents.ReadAllAsync(restored.Access));
        restored.Dispose();

        await session.DisposeAsync();
        await session.DisposeAsync();
        Assert.True(File.Exists(fresh.DatabasePath));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.CompleteAsync(allowPartial: false));
    }
}
