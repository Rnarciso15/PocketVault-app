// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Notes;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>Backup completo e restauro por preparação: pen nova, PocketVault limpo, `.pvbak-full` e Master Password chegam para ter tudo de volta; um restauro que não o possa cumprir recusa em vez de degradar em silêncio.</summary>
/// <remarks>Duas «instalações» separadas (`data/` e `backups/`) debaixo da pasta de saída dos testes; a segunda faz de pen nova. Nunca uma unidade real.</remarks>
public sealed partial class FullBackupRestoreTests : IDisposable
{
    private static readonly byte[] Password = "synthetic-restore-password"u8.ToArray();

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".restore-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AQuickBackupOfAVaultWithoutDocumentsRestoresAsItAlwaysDid()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta-antiga");

        var backup = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).CreateAsync();
        await origin.AddEntryAsync("conta-nova");

        await using (var session = await origin.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, backup.FileName), Password))
        {
            Assert.True(session.Plan.IsComplete);
            Assert.Equal(0, session.Plan.DocumentsReferenced);
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.NotNull(outcome.PreservedBackupName);
        }

        var entries = await origin.ReadEntryNamesAsync();
        Assert.Equal(["conta-antiga"], entries);
    }

    [Fact]
    public async Task AQuickBackupKnowsWhichDocumentsTheVaultReferences()
    {
        // O `.pvbak` não mudou de formato: continua a ser o `vault.db` inteiro. O que ele passou
        // a saber descrever vem de dentro — a tabela dos documentos viaja nele, cifrada, e o
        // restauro lê-a depois de desbloquear.
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("contrato.pdf", 4096);

        var backup = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).CreateAsync();

        await using var session = await origin.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, backup.FileName), Password);
        Assert.Equal(1, session.Plan.DocumentsReferenced);
        Assert.Equal(1, session.Plan.DocumentsAlreadyPresent);   // o ficheiro nunca saiu daqui
        Assert.True(session.Plan.IsComplete);
        Assert.Empty(session.Plan.Missing);
        _ = document;
    }

    [Fact]
    public async Task AQuickBackupRestoredWhereTheFilesAreGoneReportsThemMissing()
    {
        // O caso real de um `.pvbak` rápido antigo: refere documentos cujos ficheiros já não
        // existem. Recusa o completo e diz exatamente quais.
        var origin = await NewInstallationAsync("origin");
        var document = await origin.ImportAsync("perdido.pdf", 4096);
        var backup = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).CreateAsync();
        File.Delete(origin.ContentPath(document.ContentId));

        await using var session = await origin.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, backup.FileName), Password);

        var missing = Assert.Single(session.Plan.Missing);
        Assert.Equal("perdido.pdf", missing.FileName);
        Assert.Equal(document.ContentId, missing.ContentId);
        await Assert.ThrowsAsync<RestoreRefusedException>(() => session.CompleteAsync(allowPartial: false));
    }

    [Fact]
    public async Task AFullBackupRestoresEverythingIntoAnEmptyInstallation()
    {
        // A promessa inteira, e sem nada da instalação original: pen nova, PocketVault limpo,
        // o ficheiro, e a password.
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta");
        await origin.AddNoteAsync("Runbook");
        var first = await origin.ImportAsync("contrato.pdf", DocumentPolicy.ChunkSize + 512);
        var second = await origin.ImportAsync("recibo.pdf", 4096);

        var result = await origin.FullBackup().CreateAsync(origin.Access);
        Assert.True(result.WasComplete);
        Assert.Equal(2, result.DocumentsIncluded);

        var fresh = NewEmptyInstallation("fresh");
        var backupPath = Path.Combine(origin.BackupDirectory, result.Descriptor.FileName);

        await using (var session = await fresh.Restore().PrepareAsync(backupPath, Password))
        {
            Assert.True(session.Plan.IsComplete);
            Assert.Equal(2, session.Plan.DocumentsReferenced);
            Assert.Equal(2, session.Plan.DocumentsStaged);
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.Equal(2, outcome.DocumentsPromoted);
            Assert.Null(outcome.PreservedBackupName);       // não havia cofre para preservar
            Assert.False(outcome.WasPartial);
        }

        var restored = await fresh.OpenAsync();
        Assert.Equal(["conta"], await restored.ReadEntryNamesAsync());
        Assert.Equal(["Runbook"], await restored.ReadNoteTitlesAsync());

        var documents = await restored.Documents.ReadAllAsync(restored.Access);
        Assert.Equal(2, documents.Count);
        foreach (var document in documents)
        {
            using var content = new MemoryStream();
            await restored.Documents.ReadContentAsync(restored.Access, document, content);
            Assert.Equal(document.SizeBytes, content.Length);
        }
        Assert.Equal(first.ContentId, documents.Single(d => d.FileName == "contrato.pdf").ContentId);
        Assert.Equal(second.ContentId, documents.Single(d => d.FileName == "recibo.pdf").ContentId);
        Assert.Null(await restored.Health().ReadAsync(restored.Access));
        restored.Dispose();
    }

    [Fact]
    public async Task InternalFullBackup_RemainsV1()
    {
        var origin = await NewInstallationAsync("origin");

        var result = await origin.FullBackup().CreateAsync(origin.Access);
        using var input = File.OpenRead(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName));
        var header = await PvBakFullFormat.ReadHeaderAsync(input);

        Assert.Equal(PvBakFullFormat.FormatVersion, header.Version);
        input.Position = 0;
        Assert.Equal(PvBakFullFormat.FormatVersion, (await PvBakFullFormat.ReadManifestAsync(input)).FormatVersion);
    }

    [Fact]
    public async Task ExplicitExternalFullBackup_WritesV2()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("contrato.pdf", 4096);
        var externalDirectory = CreateExternalDirectory();

        var result = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);

        using var input = File.OpenRead(Path.Combine(externalDirectory, result.Descriptor.FileName));
        var header = await PvBakFullFormat.ReadHeaderAsync(input);
        Assert.Equal(PvBakFullFormat.EncryptedManifestFormatVersion, header.Version);
        input.Position += header.DatabaseBytes;
        var context = new EnvelopeContext(EnvelopePurpose.BackupMetadata, origin.Access.Header.VaultKeyId,
            origin.Access.Header.SchemaVersion, header.BackupId, origin.Access.Header.VaultId);
        var key = origin.Access.VaultKey.ToArray();
        try
        {
            var manifest = await PvBakFullFormat.ReadManifestV2Async(input, header, new AesGcmCryptoService(), context, key);
            Assert.Equal(2, manifest.FormatVersion);
            Assert.Single(manifest.Documents);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public async Task ExternalFullBackup_NeverOverwritesExistingFile()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = CreateExternalDirectory();
        var first = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var firstPath = Path.Combine(externalDirectory, first.Descriptor.FileName);
        var original = await File.ReadAllBytesAsync(firstPath);
        await origin.AddEntryAsync("alteracao");

        var second = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);

        Assert.NotEqual(first.Descriptor.FileName, second.Descriptor.FileName);
        Assert.Equal(original, await File.ReadAllBytesAsync(firstPath));
        Assert.Equal(2, Directory.GetFiles(externalDirectory, "*.pvbak-full").Length);
    }

    [Fact]
    public async Task ExternalRetention_KeepsFiveVerifiedGenerationsAndLeavesUnverifiableFiles()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = CreateExternalDirectory();
        var unverifiedPath = Path.Combine(externalDirectory, "keep-this.pvbak-full");
        var unverifiedBytes = "não apagar cópia não verificada"u8.ToArray();
        await File.WriteAllBytesAsync(unverifiedPath, unverifiedBytes);
        var created = new List<string>();

        for (var index = 0; index < 6; index++)
        {
            await origin.AddEntryAsync($"retencao-{index}");
            var result = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
            created.Add(Path.Combine(externalDirectory, result.Descriptor.FileName));
        }

        Assert.Equal(5, created.Count(File.Exists));
        Assert.Equal(unverifiedBytes, await File.ReadAllBytesAsync(unverifiedPath));
        Assert.Equal(6, Directory.GetFiles(externalDirectory, "*.pvbak-full").Length);
    }

    [Fact]
    public async Task CanceledExternalWrite_RemovesTemporaryFile()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("grande.pdf", 2 * DocumentPolicy.ChunkSize);
        var externalDirectory = CreateExternalDirectory();
        using var cancellation = new CancellationTokenSource();
        var progress = new OnBytes(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => origin.FullBackup().CreateExternalAsync(
            origin.Access, externalDirectory, progress, cancellation.Token));

        Assert.False(Directory.Exists(externalDirectory) && Directory.GetFiles(externalDirectory, "*.tmp", SearchOption.TopDirectoryOnly).Length > 0);
        Assert.Empty(Directory.GetFiles(origin.BackupDirectory, "*.tmp", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public async Task FailedPromotion_DoesNotReportSuccess()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = CreateExternalDirectory();
        var sentinel = "preservar"u8.ToArray();
        string? destinationFile = null;
        var progress = new OnBytes(_ =>
        {
            if (destinationFile is not null) return;
            var temporary = Directory.GetFiles(externalDirectory, ".*.tmp", SearchOption.TopDirectoryOnly).SingleOrDefault();
            if (temporary is null) return;
            destinationFile = Path.Combine(externalDirectory, Path.GetFileName(temporary)[1..^4]);
            File.WriteAllBytes(destinationFile, sentinel);
        });

        await Assert.ThrowsAsync<IOException>(() => origin.FullBackup().CreateExternalAsync(
            origin.Access, externalDirectory, progress));

        Assert.NotNull(destinationFile);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(destinationFile!));
        Assert.Empty(Directory.GetFiles(externalDirectory, ".*.tmp", SearchOption.TopDirectoryOnly));
        Assert.Empty(Directory.GetFiles(origin.BackupDirectory, "*.tmp", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public async Task MissingExternalDestination_IsNotRecreated()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = Path.Combine(_root, "unavailable-destination");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => origin.FullBackup().CreateExternalAsync(
            origin.Access, externalDirectory, null));

        Assert.False(Directory.Exists(externalDirectory));
        Assert.Empty(Directory.GetFiles(origin.BackupDirectory, "*.tmp", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public async Task ExternalV2_RestoresIntoFreshVault()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta-restaurada");
        await origin.AddNoteAsync("nota-restaurada");
        await origin.ImportAsync("contrato.pdf", 4096);
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        var fresh = NewEmptyInstallation("fresh");
        var coordinator = new VaultRestoreCoordinator(fresh.Restore(), fresh.BackupDirectory);

        await using (var prepared = await coordinator.PrepareExternalAsync(
            backupPath, System.Text.Encoding.UTF8.GetString(Password), null, CancellationToken.None))
        {
            Assert.True(prepared.Plan.IsComplete);
            var result = await prepared.CompleteAsync(false, CancellationToken.None);
            Assert.False(result.WasPartial);
        }

        var restored = await fresh.OpenAsync();
        Assert.Equal(["conta-restaurada"], await restored.ReadEntryNamesAsync());
        Assert.Equal(["nota-restaurada"], await restored.ReadNoteTitlesAsync());
        Assert.Single(await restored.Documents.ReadAllAsync(restored.Access));
        restored.Dispose();
    }

    [Fact]
    public async Task ExternalV2_RestoresOverThrowawayVaultAndPreservesItsCopy()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta-restaurada");
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        var throwaway = new Installation(Path.Combine(_root, "throwaway"));
        await throwaway.CreateAsync("password-descartavel"u8.ToArray(), activateDocuments: true);
        await throwaway.AddEntryAsync("conta-descartavel");
        var before = throwaway.DatabaseFingerprint();
        var coordinator = new VaultRestoreCoordinator(throwaway.Restore(), throwaway.BackupDirectory);

        await using (var prepared = await coordinator.PrepareExternalAsync(
            backupPath, System.Text.Encoding.UTF8.GetString(Password), null, CancellationToken.None))
        {
            Assert.Equal(before, throwaway.DatabaseFingerprint());
            var result = await prepared.CompleteAsync(false, CancellationToken.None);
            Assert.NotNull(result.PreservedBackupName);
            var preserved = Path.Combine(throwaway.BackupDirectory, result.PreservedBackupName!);
            Assert.True(File.Exists(preserved));
            await using var oldVault = await throwaway.Restore().PrepareAsync(preserved, "password-descartavel"u8.ToArray());
            Assert.True(oldVault.Plan.IsComplete);
        }

        var restored = await throwaway.OpenAsync();
        Assert.Equal(["conta-restaurada"], await restored.ReadEntryNamesAsync());
        restored.Dispose();
    }

    [Fact]
    public async Task WrongMasterPassword_PromotesNothing()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        var throwaway = new Installation(Path.Combine(_root, "throwaway"));
        await throwaway.CreateAsync("password-descartavel"u8.ToArray(), activateDocuments: false);
        var fingerprint = throwaway.DatabaseFingerprint();
        var coordinator = new VaultRestoreCoordinator(throwaway.Restore(), throwaway.BackupDirectory);

        await Assert.ThrowsAnyAsync<Exception>(() => coordinator.PrepareExternalAsync(
            backupPath, "password-errada", null, CancellationToken.None));

        Assert.Equal(fingerprint, throwaway.DatabaseFingerprint());
        Assert.Empty(StagingFolders(throwaway.DataDirectory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task V2Restore_RejectsContextMismatchAndAlteredMember(bool corruptHeader)
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("contrato.pdf", 4096);
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        if (corruptHeader)
        {
            FlipByteAt(backupPath, 12);
        }
        else
        {
            long firstMember;
            using (var input = File.OpenRead(backupPath))
            {
                var header = await PvBakFullFormat.ReadHeaderAsync(input);
                input.Position += header.DatabaseBytes;
                var context = new EnvelopeContext(EnvelopePurpose.BackupMetadata, origin.Access.Header.VaultKeyId,
                    origin.Access.Header.SchemaVersion, header.BackupId, origin.Access.Header.VaultId);
                var key = origin.Access.VaultKey.ToArray();
                try { _ = await PvBakFullFormat.ReadManifestV2Async(input, header, new AesGcmCryptoService(), context, key); }
                finally { CryptographicOperations.ZeroMemory(key); }
                firstMember = input.Position;
            }
            FlipByteAt(backupPath, firstMember + sizeof(long));
        }

        var fresh = NewEmptyInstallation("fresh");
        var coordinator = new VaultRestoreCoordinator(fresh.Restore(), fresh.BackupDirectory);
        await Assert.ThrowsAnyAsync<Exception>(() => coordinator.PrepareExternalAsync(
            backupPath, System.Text.Encoding.UTF8.GetString(Password), null, CancellationToken.None));

        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task CanceledExternalRestore_RemovesStaging()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("grande.pdf", 2 * DocumentPolicy.ChunkSize);
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        var fresh = NewEmptyInstallation("fresh");
        var coordinator = new VaultRestoreCoordinator(fresh.Restore(), fresh.BackupDirectory);
        using var cancellation = new CancellationTokenSource();
        var progress = new OnProgress(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.PrepareExternalAsync(
            backupPath, System.Text.Encoding.UTF8.GetString(Password), progress, cancellation.Token));

        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task WrongRecoveryKey_ValidationPromotesNothing()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        var expected = await origin.ReadRecoveryStateAsync();
        var fingerprint = origin.DatabaseFingerprint();
        var coordinator = new VaultRestoreCoordinator(origin.Restore(), origin.BackupDirectory);

        await Assert.ThrowsAnyAsync<Exception>(() => coordinator.PrepareForExternalRecoveryValidationAsync(
            backupPath, expected, new byte[CryptoSizes.KeySize], CancellationToken.None));

        Assert.Equal(fingerprint, origin.DatabaseFingerprint());
        Assert.Empty(StagingFolders(origin.DataDirectory));
    }

    [Fact]
    public async Task RecoveryKitValidation_AuthenticatesV2ManifestWithoutPromotion()
    {
        var origin = await NewInstallationAsync("origin");
        var externalDirectory = CreateExternalDirectory();
        var backup = await origin.FullBackup().CreateExternalAsync(origin.Access, externalDirectory, null);
        var backupPath = Path.Combine(externalDirectory, backup.Descriptor.FileName);
        var expected = await origin.ReadRecoveryStateAsync();
        var fingerprint = origin.DatabaseFingerprint();
        var coordinator = new VaultRestoreCoordinator(origin.Restore(), origin.BackupDirectory);
        var key = origin.Access.VaultKey.ToArray();
        try
        {
            await using (var prepared = await coordinator.PrepareForExternalRecoveryValidationAsync(
                backupPath, expected, key, CancellationToken.None))
                Assert.True(prepared.Plan.IsComplete);
            Assert.Equal(fingerprint, origin.DatabaseFingerprint());
            Assert.Empty(StagingFolders(origin.DataDirectory));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public async Task ARestoreOverAnExistingVaultPreservesTheOneItReplaces()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("antes-do-backup");
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        await origin.AddEntryAsync("depois-do-backup");

        await using (var session = await origin.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
        {
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.NotNull(outcome.PreservedBackupName);
            Assert.True(File.Exists(Path.Combine(origin.BackupDirectory, outcome.PreservedBackupName!)));
        }

        Assert.Equal(["antes-do-backup"], await origin.ReadEntryNamesAsync());
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.25)]
    [InlineData(0.60)]
    [InlineData(0.95)]
    public async Task ATruncatedBackupIsRefusedAndPromotesNothing(double fraction)
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("um.pdf", 200_000);
        await origin.ImportAsync("dois.pdf", 200_000);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var backupPath = Path.Combine(origin.BackupDirectory, result.Descriptor.FileName);
        var truncated = Path.Combine(origin.BackupDirectory, "truncado.pvbak-full");
        var bytes = await File.ReadAllBytesAsync(backupPath);
        await File.WriteAllBytesAsync(truncated, bytes[..(int)(bytes.Length * fraction)]);

        var fresh = NewEmptyInstallation("fresh");
        await Assert.ThrowsAnyAsync<Exception>(() => fresh.Restore().PrepareAsync(truncated, Password));

        Assert.False(File.Exists(fresh.DatabasePath));
        Assert.Empty(StagingFolders(fresh.DataDirectory));
    }

    [Fact]
    public async Task AVaultThatReferencesADocumentTheBackupDoesNotCarryStopsBeforePromoting()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("presente.pdf", 4096);
        var lost = await origin.ImportAsync("ausente.pdf", 8192);

        File.Delete(origin.ContentPath(lost.ContentId));
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        Assert.False(result.WasComplete);
        Assert.Equal("ausente.pdf", Assert.Single(result.MissingAtBackupTime).FileName);

        var fresh = NewEmptyInstallation("fresh");
        await using var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password);

        var missing = Assert.Single(session.Plan.Missing);
        Assert.Equal(lost.DocumentId, missing.DocumentId);
        Assert.Equal(lost.ContentId, missing.ContentId);
        Assert.Equal("ausente.pdf", missing.FileName);
        Assert.Equal(8192, missing.SizeBytes);
        Assert.False(session.Plan.IsComplete);

        var refusal = await Assert.ThrowsAsync<RestoreRefusedException>(() => session.CompleteAsync(allowPartial: false));
        Assert.Equal("ausente.pdf", Assert.Single(refusal.Missing).FileName);
        Assert.False(File.Exists(fresh.DatabasePath));
    }

    [Fact]
    public async Task NotEnoughSpaceIsRefusedBeforeTheFirstByteIsWritten()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("grande.pdf", 200_000);
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var fresh = NewEmptyInstallation("fresh");
        var refusal = await Assert.ThrowsAsync<RestoreRefusedException>(() => fresh
            .Restore(freeSpace: _ => 1024)
            .PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password));

        Assert.Contains("espaço", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(StagingFolders(fresh.DataDirectory));
        Assert.False(File.Exists(fresh.DatabasePath));
    }

    [Fact]
    public async Task CancellingDuringStagingLeavesTheVaultUntouched()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("a-manter");
        await origin.ImportAsync("um.pdf", 300_000);
        await origin.ImportAsync("dois.pdf", 300_000);
        var result = await origin.FullBackup().CreateAsync(origin.Access);
        var fingerprint = origin.DatabaseFingerprint();

        using var cancellation = new CancellationTokenSource();
        var progress = new OnProgress(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => origin.Restore().PrepareAsync(
            Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password, null, progress, cancellation.Token));

        Assert.Empty(StagingFolders(origin.DataDirectory));
        Assert.Equal(fingerprint, origin.DatabaseFingerprint());
        Assert.Equal(["a-manter"], await origin.ReadEntryNamesAsync());
    }

    /// <summary>O caminho do Bloco 0: um `.pvbak` de um cofre esquema 1 restaurado pela 0.5.0 para um cofre descartável com outra Master Password. O cofre que aterra continua esquema 1 (nada aqui sobe o esquema).</summary>
    [Fact]
    public async Task ASchemaOneBackupRestoresOverAThrowawayVaultWithADifferentPassword()
    {
        var origin = new Installation(Path.Combine(_root, "pen"));
        await origin.CreateAsync(Password, activateDocuments: false);
        await origin.AddEntryAsync("conta-real-um");
        await origin.AddEntryAsync("conta-real-dois");
        var backup = await new SqliteBackupService(origin.DatabasePath, origin.BackupDirectory).CreateAsync();
        origin.Dispose();

        var throwaway = new Installation(Path.Combine(_root, "descartavel"));
        await throwaway.CreateAsync("outra-password-qualquer"u8.ToArray(), activateDocuments: false);
        await throwaway.AddEntryAsync("lixo");
        throwaway.Dispose();

        File.Copy(Path.Combine(origin.BackupDirectory, backup.FileName),
            Path.Combine(throwaway.BackupDirectory, backup.FileName));

        await using (var session = await throwaway.Restore().PrepareAsync(
            Path.Combine(throwaway.BackupDirectory, backup.FileName), Password))
        {
            Assert.True(session.Plan.IsComplete);
            Assert.Equal(0, session.Plan.DocumentsReferenced);
            Assert.Equal(0, session.Plan.DocumentsToReclaim);

            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.Equal(0, outcome.DocumentsReclaimed);
            Assert.NotNull(outcome.PreservedBackupName);
        }

        var restored = await throwaway.OpenAsync();
        Assert.Equal(["conta-real-dois", "conta-real-um"], (await restored.ReadEntryNamesAsync()).Order());
        Assert.Equal(1, await SchemaVersionOf(throwaway.DatabasePath));
        Assert.False(Directory.Exists(throwaway.ContentRoot));
        restored.Dispose();
    }

    private static async Task<long> SchemaVersionOf(string databasePath)
    {
        SqliteConnection.ClearAllPools();
        var connectionString = new SqliteConnectionStringBuilder
        { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT schema_version FROM vault_header;";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    /// <summary>Restaurar para trás no tempo recupera o espaço do que foi importado depois da cópia; a contagem sai no resultado porque apagar é definitivo.</summary>
    [Fact]
    public async Task RestoringBackwardsReclaimsWhatTheRestoredVaultNoLongerReferences()
    {
        var pen = await NewInstallationAsync("pen");
        var kept = await pen.ImportAsync("antes.pdf", 4096);
        var result = await pen.FullBackup().CreateAsync(pen.Access);

        var later = await pen.ImportAsync("depois.pdf", 4096);
        Assert.Equal(2, ContentIdsOn(pen).Length);
        pen.Dispose();

        await using (var session = await pen.Restore().PrepareAsync(Path.Combine(pen.BackupDirectory, result.Descriptor.FileName), Password))
        {
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.Equal(1, outcome.DocumentsReclaimed);
        }

        var restored = await pen.OpenAsync();
        Assert.Equal([kept.ContentId], (await restored.Documents.ReadAllAsync(restored.Access)).Select(document => document.ContentId));
        Assert.Equal([kept.ContentId], ContentIdsOn(pen));
        Assert.DoesNotContain(later.ContentId, ContentIdsOn(pen));
        restored.Dispose();
    }

    private static Guid[] ContentIdsOn(Installation installation) =>
        Directory.Exists(installation.ContentRoot)
            ? [.. Directory.GetFiles(installation.ContentRoot, "*.pvdoc", SearchOption.AllDirectories)
                .Select(path => Guid.ParseExact(Path.GetFileNameWithoutExtension(path), "N")).Order()]
            : [];

    private string CreateExternalDirectory()
    {
        var path = Path.Combine(_root, "external");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task APartialRestoreNeedsAnExplicitYesAndLeavesAMarkWithTheExactList()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.AddEntryAsync("conta");
        var kept = await origin.ImportAsync("presente.pdf", 4096);
        var lost = await origin.ImportAsync("ausente.pdf", 8192);
        File.Delete(origin.ContentPath(lost.ContentId));
        var result = await origin.FullBackup().CreateAsync(origin.Access);

        var fresh = NewEmptyInstallation("fresh");
        await using (var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
        {
            Assert.True(session.CanRecordPartialRestore);
            await Assert.ThrowsAsync<RestoreRefusedException>(() => session.CompleteAsync(allowPartial: false));

            var outcome = await session.CompleteAsync(allowPartial: true);
            Assert.True(outcome.WasPartial);
            Assert.Equal(1, outcome.DocumentsPromoted);
            Assert.Equal("ausente.pdf", Assert.Single(outcome.Missing).FileName);
        }

        var restored = await fresh.OpenAsync();
        var health = await restored.Health().ReadAsync(restored.Access);
        Assert.NotNull(health);
        Assert.Equal(result.BackupId, health.BackupId);
        var missing = Assert.Single(health.MissingDocuments);
        Assert.Equal(lost.DocumentId, missing.DocumentId);
        Assert.Equal(lost.ContentId, missing.ContentId);
        Assert.Equal("ausente.pdf", missing.FileName);
        Assert.Equal(8192, missing.SizeBytes);

        var documents = await restored.Documents.ReadAllAsync(restored.Access);
        Assert.Equal(2, documents.Count);
        using var content = new MemoryStream();
        await restored.Documents.ReadContentAsync(restored.Access, documents.Single(d => d.ContentId == kept.ContentId), content);
        Assert.Equal(4096, content.Length);
        await Assert.ThrowsAsync<DocumentInconsistencyException>(() => restored.Documents.ReadContentAsync(
            restored.Access, documents.Single(d => d.ContentId == lost.ContentId), new MemoryStream()));
        restored.Dispose();
    }

    private async Task<Installation> PartiallyRestoredAsync() => (await PartiallyRestoredWithSourceAsync()).Fresh;

    private async Task<(Installation Fresh, Installation Origin, DocumentMetadata Lost)> PartiallyRestoredWithSourceAsync()
    {
        var origin = await NewInstallationAsync("origin");
        await origin.ImportAsync("presente.pdf", 4096);
        var lost = await origin.ImportAsync("ausente.pdf", 8192);
        var keepAside = origin.ContentPath(lost.ContentId) + ".aside";
        File.Move(origin.ContentPath(lost.ContentId), keepAside);

        var result = await origin.FullBackup().CreateAsync(origin.Access);
        File.Move(keepAside, origin.ContentPath(lost.ContentId));

        var fresh = NewEmptyInstallation("fresh");
        await using (var session = await fresh.Restore().PrepareAsync(Path.Combine(origin.BackupDirectory, result.Descriptor.FileName), Password))
            await session.CompleteAsync(allowPartial: true);

        return (fresh, origin, lost);
    }

    private static void FlipByteAt(string path, long offset)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        stream.Position = offset;
        var value = stream.ReadByte();
        stream.Position = offset;
        stream.WriteByte((byte)(value ^ 0x01));
    }

    private static void FlipLastByte(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        stream.Position = stream.Length - 1;
        var value = stream.ReadByte();
        stream.Position = stream.Length - 1;
        stream.WriteByte((byte)(value ^ 0x01));
    }

    private static string[] StagingFolders(string dataDirectory) =>
        !Directory.Exists(dataDirectory) ? [] :
        [.. Directory.GetDirectories(dataDirectory).Where(path => Path.GetFileName(path).StartsWith(".restore-", StringComparison.Ordinal))];

    private Installation NewEmptyInstallation(string name) => new(Path.Combine(_root, name));

    private async Task<Installation> NewInstallationAsync(string name)
    {
        var installation = new Installation(Path.Combine(_root, name));
        await installation.CreateAsync();
        return installation;
    }

    private sealed class OnProgress(Action<RestoreProgress> action) : IProgress<RestoreProgress>
    {
        public void Report(RestoreProgress value) => action(value);
    }

    /// <summary>Uma «pen»: uma pasta com `data/` e `backups/`, e os serviços apontados a ela.</summary>
    private sealed class Installation : IDisposable
    {
        private readonly string _base;
        private VaultAccess? _access;

        public Installation(string root)
        {
            _base = root;
            DataDirectory = Path.Combine(root, "data");
            DatabasePath = Path.Combine(DataDirectory, "vault.db");
            ContentRoot = Path.Combine(DataDirectory, "documents");
            BackupDirectory = Path.Combine(root, "backups");
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(BackupDirectory);
        }

        public string DataDirectory { get; }
        public string DatabasePath { get; }
        public string ContentRoot { get; }
        public string BackupDirectory { get; }

        public VaultAccess Access => _access ?? throw new InvalidOperationException("O cofre não está aberto.");
        public VaultDocumentService Documents { get; private set; } = null!;

        private static readonly ICryptoService Crypto = new AesGcmCryptoService();
        private static readonly IKeyDerivationService Derivation = new CheapDerivation();

        private SqliteVaultRepository Repository => new(DatabasePath);

        public Task CreateAsync() => CreateAsync(Password, activateDocuments: true);

        /// <summary>Um cofre como a aplicação o cria, com a ativação dos Documentos por escolha (sem ativar é esquema 1, sem tabela de documentos). A password separada serve o cofre descartável.</summary>
        public async Task CreateAsync(byte[] password, bool activateDocuments)
        {
            var repository = Repository;
            var vault = new VaultService(repository, Derivation, Crypto);
            var security = new VaultSecurityService(repository, Derivation, Crypto, new MfaKeyDerivationService(), new RecoveryKeyService());
            var mfa = new MfaVaultService(vault, repository, Derivation, security, new RecoveryKeyService());

            // Com chave de recuperação, como a aplicação cria: é o que dá ao cofre um bloco de
            // metadados de segurança, que é onde a marca de restauro incompleto tem de caber.
            _ = await mfa.CreateWithRecoveryAsync(password);
            _access = await vault.OpenAsync(password);
            if (activateDocuments)
                await DocumentActivationFactory.Create(repository, Derivation, Crypto, ContentRoot).ActivateAsync(_access, password);
            Documents = new VaultDocumentService(Repository, new DocumentContentStore(ContentRoot, Crypto), Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter());
        }

        public async Task<Installation> OpenAsync()
            => await OpenAsync(Password);

        public async Task<Installation> OpenAsync(byte[] password)
        {
            _access?.Dispose();
            SqliteConnection.ClearAllPools();
            var repository = Repository;
            _access = await new VaultService(repository, Derivation, Crypto).OpenAsync(password);
            Documents = new VaultDocumentService(repository, new DocumentContentStore(ContentRoot, Crypto), Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter());
            return this;
        }

        public FullBackupService FullBackup() => new(DatabasePath, ContentRoot, BackupDirectory, Crypto);

        public VaultRestoreService Restore(Func<string, long>? freeSpace = null) =>
            new(DatabasePath, ContentRoot, BackupDirectory, Derivation, Crypto, freeSpace);

        public VaultRestoreHealthService Health() =>
            new(new VaultPrivateMetadataStore(Repository, Crypto), Documents, new DocumentContentStore(ContentRoot, Crypto));

        public async Task AddEntryAsync(string name) =>
            await new VaultService(Repository, Derivation, Crypto).CreateEntryAsync(Access,
                new LoginEntry(Guid.NewGuid(), name, "utilizador", "segredo-sintetico", "", "", null, [], false, 0));

        public async Task AddNoteAsync(string title) =>
            await new VaultNoteService(Repository, Crypto).CreateNoteAsync(Access,
                new Note(Guid.Empty, title, "conteúdo sintético", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

        public Task<DocumentMetadata> ImportAsync(string fileName, int bytes) =>
            Documents.ImportAsync(Access, new DocumentImportRequest(fileName, "application/pdf"), new MemoryStream(Content(bytes)), bytes);

        public Task<RecoveryKitState> ReadRecoveryStateAsync() =>
            ((IRecoveryKitStore)Repository).ReadAsync();

        public async Task<string[]> ReadEntryNamesAsync() =>
            [.. (await new VaultService(Repository, Derivation, Crypto).ReadEntriesAsync(Access)).Select(entry => entry.Name).Order()];

        public async Task<string[]> ReadNoteTitlesAsync() =>
            [.. (await new VaultNoteService(Repository, Crypto).ReadNotesAsync(Access)).Select(note => note.Title).Order()];

        public string ContentPath(Guid contentId)
        {
            var name = contentId.ToString("N");
            return Path.Combine(ContentRoot, name[..2], name + ".pvdoc");
        }

        public string DatabaseFingerprint()
        {
            SqliteConnection.ClearAllPools();
            using var stream = File.OpenRead(DatabasePath);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        private static byte[] Content(int bytes)
        {
            var content = new byte[bytes];
            for (var index = 0; index < bytes; index++) content[index] = (byte)(index * 31 + 7);
            return content;
        }

        public void Dispose() => _access?.Dispose();
    }

    /// <summary>Derivação barata: o Argon2id tem testes próprios, e aqui seriam dez por teste.</summary>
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
