// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Application.Vaults;
using PocketVault.Core.Documents;
using PocketVault.Core.Backups;
using PocketVault.Core.Licensing;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Sync;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class DesktopWebSyncRoundTripTests : IAsyncLifetime
{
    private readonly byte[] _password = "synthetic-desktop-web-sync-password"u8.ToArray();
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PocketVaultSyncE2E_" + Guid.NewGuid().ToString("N"));
    private string ServerDocumentsPath => Path.Combine(_root, "web-documents");
    private CustomerAccountPair _accounts = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _factory = CreateWebFactory();
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_factory is not null) await _factory.DisposeAsync();
        }
        finally
        {
            try { SqliteConnection.ClearAllPools(); }
            finally
            {
                try { DeleteTestDirectory(); }
                finally
                {
                    try { await _fixture.DisposeAsync(); }
                    finally { CryptographicOperations.ZeroMemory(_password); }
                }
            }
        }
    }

    private void DeleteTestDirectory()
    {
        var root = Path.GetFullPath(_root);
        if (!Directory.Exists(root)) return;
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var name = Path.GetFileName(root);
        if (!root.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
            || !name.StartsWith("PocketVaultSyncE2E_", StringComparison.Ordinal)
            || !Guid.TryParseExact(name["PocketVaultSyncE2E_".Length..], "N", out _))
            throw new InvalidOperationException("The synthetic sync test directory is outside its owned temp path.");
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task Desktop_sync_survives_transport_loss_resolves_a_real_conflict_and_restores_full_backup()
    {
        Directory.CreateDirectory(_root);
        var crypto = new AesGcmCryptoService();
        var kdf = new Argon2idKeyDerivationService();
        var desktopADir = Path.Combine(_root, "desktop-a");
        Directory.CreateDirectory(desktopADir);
        var desktopADb = Path.Combine(desktopADir, "vault.db");
        var repoA = new SqliteVaultRepository(desktopADb);
        var vaultsA = new VaultService(repoA, kdf, crypto);
        await vaultsA.CreateAsync(_password);
        var contentRoot = Path.Combine(desktopADir, "documents");
        var migrationBackups = Path.Combine(_root, "migration-backups");
        var backupService = new SqliteBackupService(desktopADb, migrationBackups);
        var activationRestore = new VaultRestoreCoordinator(
            new VaultRestoreService(desktopADb, contentRoot, migrationBackups, kdf, crypto), migrationBackups);
        var activation = new VaultDocumentActivation(repoA, kdf, crypto, backupService, activationRestore);
        using (var access = await vaultsA.OpenAsync(_password))
            Assert.Equal(DocumentActivationOutcome.Activated, await activation.ActivateAsync(access, _password));
        await new SyncSchemaMigrationService(repoA, backupService).EnsureAsync();
        var documentContents = new DocumentContentStore(contentRoot, crypto);
        var documentsA = new VaultDocumentService(repoA, documentContents, crypto,
            new FileDocumentExportWriter());
        var header = await repoA.ReadHeaderAsync();

        var webHeader = new EncryptedVaultHeader(header.FormatVersion, header.SchemaVersion, header.VaultId,
            (byte)header.KdfAlgorithm, header.KdfParameters.MemoryKiB, header.KdfParameters.Iterations,
            header.KdfParameters.Parallelism, header.Salt, header.VaultKeyId, header.WrappedVaultKey);
        Assert.Equal(VaultHeaderImportOutcome.Created,
            await new SqlServerVaultHeaderStore(_fixture.ConnectionString).InitializeAsync(webHeader, CancellationToken.None));
        await AddOwnerMembershipAsync(_accounts.AccountWithoutVault, header.VaultId);

        var clients = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var tokenA = await CreateDesktopTokenAsync(clients, _accounts.AccountWithoutVault, header.VaultId, "Synthetic Desktop A");
        var tokenB = await CreateDesktopTokenAsync(clients, _accounts.AccountWithoutVault, header.VaultId, "Synthetic Desktop B");
        using var credentialsA = new FixedCredentialProvider(tokenA);
        using var credentialsB = new FixedCredentialProvider(tokenB);
        CryptographicOperations.ZeroMemory(tokenA);
        CryptographicOperations.ZeroMemory(tokenB);

        await using var sessionsA = new VaultSessionManager(vaultsA);
        var sessionA = await sessionsA.UnlockAsync(_password);
        var interruptedTransport = new FailNextWriteHandler(_factory.Server.CreateHandler());
        using var clientA = SyncHttpClientFactory.Create(new Uri("https://localhost/"), credentialsA, interruptedTransport);
        var cycleA = CreateCycle(repoA, clientA, documentsA, documentContents);
        LoginEntry original;
        using (var access = await vaultsA.OpenAsync(_password))
            original = await vaultsA.CreateEntryAsync(access, Entry("base"));
        var originalCiphertext = (await repoA.ReadEntryAsync(original.Id))!.Envelope;
        Assert.False(Contains(originalCiphertext, "synthetic-entry-password"u8));

        await Assert.ThrowsAsync<HttpRequestException>(() => cycleA.SynchronizeOnceAsync(sessionA, header.VaultId));
        var pendingAfterDisconnect = Assert.Single(await repoA.ReadSyncOutboxAsync());
        Assert.Equal(SyncOutboxState.Pending, pendingAfterDisconnect.State);
        Assert.Null(await new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString).GetAsync(
            header.VaultId, EncryptedVaultRecordType.VaultEntry, original.Id, CancellationToken.None));

        interruptedTransport.FailNextWrite = false;
        var reconnected = await cycleA.SynchronizeOnceAsync(sessionA, header.VaultId);
        Assert.Equal(1, reconnected.Push.Applied);
        Assert.Empty(await repoA.ReadSyncOutboxAsync());

        var desktopBDir = Path.Combine(_root, "desktop-b");
        Directory.CreateDirectory(desktopBDir);
        var desktopBDb = Path.Combine(desktopBDir, "vault.db");
        await CopySqliteDatabaseAsync(desktopADb, desktopBDb);
        var repoB = new SqliteVaultRepository(desktopBDb);
        var vaultsB = new VaultService(repoB, kdf, crypto);
        var contentRootB = Path.Combine(desktopBDir, "documents");
        var documentContentsB = new DocumentContentStore(contentRootB, crypto);
        var documentsB = new VaultDocumentService(repoB, documentContentsB, crypto,
            new FileDocumentExportWriter());
        var noteServiceB = new VaultNoteService(repoB, crypto);
        await using var sessionsB = new VaultSessionManager(vaultsB);
        var sessionB = await sessionsB.UnlockAsync(_password);
        var transportB = new FailNextWriteHandler(_factory.Server.CreateHandler()) { FailNextWrite = false };
        using var clientB = SyncHttpClientFactory.Create(new Uri("https://localhost/"), credentialsB, transportB);
        var cycleB = CreateCycle(repoB, clientB, documentsB, documentContentsB);

        using (var accessA = await vaultsA.OpenAsync(_password))
        {
            var entryA = (await vaultsA.ReadEntryAsync(accessA, original.Id))!;
            await vaultsA.UpdateEntryAsync(accessA, entryA with { Name = "versão desktop A" });
        }
        using (var accessB = await vaultsB.OpenAsync(_password))
        {
            var entryB = (await vaultsB.ReadEntryAsync(accessB, original.Id))!;
            await vaultsB.UpdateEntryAsync(accessB, entryB with { Name = "versão desktop B" });
        }

        var winningCycle = await cycleB.SynchronizeOnceAsync(sessionB, header.VaultId);
        Assert.Equal(1, winningCycle.Push.Applied);
        Assert.Equal("versão desktop B", Assert.Single(await ReadNamesAsync(vaultsB)).Name);

        var conflictCycle = await cycleA.SynchronizeOnceAsync(sessionA, header.VaultId);
        Assert.Equal(1, conflictCycle.Push.Conflicts);
        var conflict = Assert.Single(await repoA.ReadSyncOutboxAsync(SyncOutboxState.Conflict));
        Assert.Equal(SyncOperationKind.Update, conflict.OperationKind);
        Assert.Equal("versão desktop B", Assert.Single(await ReadNamesAsync(vaultsA)).Name);

        var resolver = new EntrySyncConflictResolutionService(repoA, vaultsA);
        await resolver.KeepBothAsync(sessionA, conflict.OperationId);
        var resolution = await cycleA.SynchronizeOnceAsync(sessionA, header.VaultId);
        Assert.Equal(1, resolution.Push.Applied);
        Assert.Empty(await repoA.ReadSyncOutboxAsync());
        var entriesA = await ReadNamesAsync(vaultsA);
        Assert.Equal(["versão desktop A", "versão desktop B"], entriesA.Select(entry => entry.Name).Order().ToArray());
        var serverCopy = await new SyncRecordReader(clientA).ReadAsync(header.VaultId, SyncRecordType.Entry, original.Id);
        var localCopy = (await repoA.ReadEntryAsync(original.Id))!;
        Assert.Equal(serverCopy.Envelope, localCopy.Envelope);
        using (var access = await vaultsA.OpenAsync(_password))
            Assert.Equal("versão desktop B", (await vaultsA.ReadEntryAsync(access, original.Id))!.Name);

        var localVersion = Assert.Single(entriesA, entry => entry.Name == "versão desktop A");
        var localVersionCiphertext = (await repoA.ReadEntryAsync(localVersion.Id))!.Envelope;
        var webVersionCiphertextA = (await new SyncRecordReader(clientA).ReadAsync(
            header.VaultId, SyncRecordType.Entry, localVersion.Id)).Envelope;
        Assert.Equal(localVersionCiphertext, webVersionCiphertextA);

        var receivingCycle = await cycleB.SynchronizeOnceAsync(sessionB, header.VaultId);
        Assert.Equal(3, receivingCycle.Pull.Cursor);
        var entriesB = await ReadNamesAsync(vaultsB);
        Assert.Equal(["versão desktop A", "versão desktop B"], entriesB.Select(entry => entry.Name).Order().ToArray());
        Assert.Equal("versão desktop A", entriesB.Single(entry => entry.Id == localVersion.Id).Name);
        Assert.Equal("versão desktop B", entriesB.Single(entry => entry.Id == original.Id).Name);
        var localVersionOnB = (await repoB.ReadEntryAsync(localVersion.Id))!.Envelope;
        var webVersionCiphertextB = (await new SyncRecordReader(clientB).ReadAsync(
            header.VaultId, SyncRecordType.Entry, localVersion.Id)).Envelope;
        Assert.Equal(webVersionCiphertextA, localVersionOnB);
        Assert.Equal(webVersionCiphertextA, webVersionCiphertextB);

        var documentBytes = SyntheticDocument();
        DocumentMetadata documentA;
        try
        {
            using var access = await vaultsA.OpenAsync(_password);
            using var source = new MemoryStream(documentBytes, writable: false);
            documentA = await documentsA.ImportAsync(access,
                new DocumentImportRequest("sintetico.bin", "application/octet-stream"), source, documentBytes.Length);
        }
        finally { CryptographicOperations.ZeroMemory(documentBytes); }

        var noteServiceA = new VaultNoteService(repoA, crypto);
        Note noteA;
        using (var access = await vaultsA.OpenAsync(_password))
            noteA = await noteServiceA.CreateNoteAsync(access,
                new Note(Guid.Empty, "Synthetic note A", "synthetic-note-a-plaintext-marker", null,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        Assert.Equal(2, (await repoA.ReadSyncOutboxAsync()).Count);

        var premiumPush = await cycleA.SynchronizeOnceAsync(sessionA, header.VaultId);
        Assert.Equal(2, premiumPush.Push.Applied);
        var webNote = await new SyncRecordReader(clientA).ReadAsync(header.VaultId, SyncRecordType.Note, noteA.Id);
        var storedNote = (await repoA.ReadNoteAsync(noteA.Id))!;
        Assert.Equal(storedNote.Envelope, webNote.Envelope);
        Assert.False(Contains(webNote.Envelope, "synthetic-note-a-plaintext-marker"u8));
        var webDocument = await new SyncRecordReader(clientA).ReadAsync(
            header.VaultId, SyncRecordType.Document, documentA.DocumentId);
        var storedDocument = (await repoA.ReadDocumentAsync(documentA.DocumentId))!;
        Assert.Equal(storedDocument.Envelope, webDocument.Envelope);
        Assert.False(Contains(webDocument.Envelope, "synthetic-document-plaintext-marker"u8));

        var remoteContentA = new SyncDocumentContentClient(clientA);
        var remoteMetadataA = await remoteContentA.ReadMetadataAsync(header.VaultId, documentA.ContentId);
        var remoteChunksA = new List<byte[]>();
        try
        {
            Assert.Equal(documentA.TotalChunks, remoteMetadataA.TotalChunks);
            Assert.Equal(documentA.SizeBytes, remoteMetadataA.TotalContentBytes);
            for (var index = 0; index < remoteMetadataA.TotalChunks; index++)
                remoteChunksA.Add(await remoteContentA.DownloadChunkAsync(header.VaultId, documentA.ContentId, index));
            Assert.False(Contains(remoteMetadataA.EncryptedHeader, "synthetic-document-plaintext-marker"u8));
            Assert.All(remoteChunksA, chunk => Assert.False(Contains(chunk, "synthetic-document-plaintext-marker"u8)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(remoteMetadataA.EncryptedHeader);
            foreach (var chunk in remoteChunksA) CryptographicOperations.ZeroMemory(chunk);
        }

        var premiumReceive = await cycleB.SynchronizeOnceAsync(sessionB, header.VaultId);
        Assert.Equal(5, premiumReceive.Pull.Cursor);
        DocumentMetadata documentOnB;
        using (var access = await vaultsB.OpenAsync(_password))
        {
            var noteOnB = await noteServiceB.ReadNoteAsync(access, noteA.Id);
            Assert.NotNull(noteOnB);
            Assert.Equal(noteA.Content, noteOnB.Content);
            documentOnB = Assert.Single(await documentsB.ReadAllAsync(access));
            Assert.Equal(documentA.DocumentId, documentOnB.DocumentId);
            Assert.True(documentContentsB.Exists(documentOnB.ContentId));
        }
        var storedDocumentOnB = (await repoB.ReadDocumentAsync(documentOnB.DocumentId))!;
        Assert.Equal(webDocument.Envelope, storedDocumentOnB.Envelope);
        var exportPathB = Path.Combine(_root, "document-roundtrip-b.bin");
        using (var access = await vaultsB.OpenAsync(_password))
        {
            await documentsB.ExportAsync(access, documentOnB, exportPathB);
        }
        var exportedBytesB = await File.ReadAllBytesAsync(exportPathB);
        var expectedBytesB = SyntheticDocument();
        try { Assert.Equal(expectedBytesB, exportedBytesB); }
        finally
        {
            CryptographicOperations.ZeroMemory(exportedBytesB);
            CryptographicOperations.ZeroMemory(expectedBytesB);
        }

        var backupDirectory = Path.Combine(_root, "backups");
        var fullBackup = new FullBackupService(desktopADb, contentRoot, backupDirectory, crypto);
        FullBackupResult backup;
        using (var access = await vaultsA.OpenAsync(_password))
            backup = await fullBackup.CreateAsync(access);
        Assert.True(backup.WasComplete);
        Assert.EndsWith(".pvbak-full", backup.Descriptor.FileName, StringComparison.Ordinal);

        var restoredDb = Path.Combine(_root, "restored", "vault.db");
        var restoredContentRoot = Path.Combine(_root, "restored", "documents");
        var restore = new VaultRestoreService(restoredDb, restoredContentRoot, Path.Combine(_root, "restore-staging"), kdf, crypto);
        await using (var preparation = await restore.PrepareAsync(Path.Combine(backupDirectory, backup.Descriptor.FileName), _password))
        {
            Assert.True(preparation.Plan.IsComplete);
            await preparation.CompleteAsync(allowPartial: false);
        }
        var restoredRepository = new SqliteVaultRepository(restoredDb);
        var restoredVaults = new VaultService(restoredRepository, kdf, crypto);
        using var restoredAccess = await restoredVaults.OpenAsync(_password);
        Assert.Equal(entriesA.Select(entry => entry.Name).Order().ToArray(),
            (await restoredVaults.ReadEntriesAsync(restoredAccess)).Select(entry => entry.Name).Order().ToArray());
        var restoredNotes = new VaultNoteService(restoredRepository, crypto);
        Assert.Equal(noteA.Content, (await restoredNotes.ReadNoteAsync(restoredAccess, noteA.Id))!.Content);
        var restoredDocuments = new VaultDocumentService(restoredRepository,
            new DocumentContentStore(restoredContentRoot, crypto), crypto, new FileDocumentExportWriter());
        var restoredDocument = Assert.Single(await restoredDocuments.ReadAllAsync(restoredAccess));
        var exportDirectory = Path.Combine(_root, "exports");
        Directory.CreateDirectory(exportDirectory);
        var exportedPath = Path.Combine(exportDirectory, "sintetico-restaurado.bin");
        await restoredDocuments.ExportAsync(restoredAccess, restoredDocument, exportedPath);
        var exportedBytes = await File.ReadAllBytesAsync(exportedPath);
        var expectedBytes = SyntheticDocument();
        try { Assert.Equal(expectedBytes, exportedBytes); }
        finally
        {
            CryptographicOperations.ZeroMemory(exportedBytes);
            CryptographicOperations.ZeroMemory(expectedBytes);
        }

        var cursorBeforeDelete = (await repoB.ReadSyncCursorAsync()).StoreVersion;
        using (var access = await vaultsB.OpenAsync(_password))
        {
            var noteToDelete = (await noteServiceB.ReadNoteAsync(access, noteA.Id))!;
            var documentToDelete = (await documentsB.ReadAsync(access, documentA.DocumentId))!;
            await noteServiceB.DeleteNoteAsync(access, noteToDelete.Id, noteToDelete.Revision);
            _ = await documentsB.DeleteAsync(access, documentToDelete.DocumentId, documentToDelete.Revision);
        }

        transportB.FailNextWrite = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => cycleB.SynchronizeOnceAsync(sessionB, header.VaultId));
        var repoBAfterReconnect = new SqliteVaultRepository(desktopBDb);
        var pendingDeletes = await repoBAfterReconnect.ReadSyncOutboxAsync(SyncOutboxState.Pending);
        Assert.Equal(2, pendingDeletes.Count);
        Assert.All(pendingDeletes, item => Assert.Equal(SyncOperationKind.Delete, item.OperationKind));
        Assert.Equal(0, await CountServerChangesAsync(header.VaultId, cursorBeforeDelete));
        var vaultsBAfterReconnect = new VaultService(repoBAfterReconnect, kdf, crypto);
        var documentsBAfterReconnect = new VaultDocumentService(repoBAfterReconnect,
            new DocumentContentStore(contentRootB, crypto), crypto, new FileDocumentExportWriter());
        var transportBAfterReconnect = new FailNextWriteHandler(_factory.Server.CreateHandler()) { FailNextWrite = false };
        using var clientBAfterReconnect = SyncHttpClientFactory.Create(new Uri("https://localhost/"), credentialsB, transportBAfterReconnect);
        await using var sessionsBAfterReconnect = new VaultSessionManager(vaultsBAfterReconnect);
        var sessionBAfterReconnect = await sessionsBAfterReconnect.UnlockAsync(_password);
        var cycleBAfterReconnect = CreateCycle(repoBAfterReconnect, clientBAfterReconnect,
            documentsBAfterReconnect, new DocumentContentStore(contentRootB, crypto));

        var retriedDeletes = await cycleBAfterReconnect.SynchronizeOnceAsync(sessionBAfterReconnect, header.VaultId);
        Assert.Equal(2, retriedDeletes.Push.Applied);
        Assert.Empty(await repoBAfterReconnect.ReadSyncOutboxAsync());

        clientA.Dispose();
        clientB.Dispose();
        clientBAfterReconnect.Dispose();
        await _factory.DisposeAsync();
        _factory = CreateWebFactory();
        var transportAAfterServerRestart = new FailNextWriteHandler(_factory.Server.CreateHandler()) { FailNextWrite = false };
        using var clientAAfterServerRestart = SyncHttpClientFactory.Create(
            new Uri("https://localhost/"), credentialsA, transportAAfterServerRestart);
        var remoteDeletes = await new SyncChangeReader(clientAAfterServerRestart)
            .ReadAsync(header.VaultId, cursorBeforeDelete);
        Assert.Equal(2, remoteDeletes.Changes.Count);
        Assert.All(remoteDeletes.Changes, change => Assert.True(change.IsDeleted));
        Assert.Equal(
            new[] { SyncRecordType.Note, SyncRecordType.Document },
            remoteDeletes.Changes.Select(change => change.RecordType).Order().ToArray());
        Assert.Contains(remoteDeletes.Changes, change => change.RecordId == noteA.Id && change.RecordType == SyncRecordType.Note);
        Assert.Contains(remoteDeletes.Changes, change => change.RecordId == documentA.DocumentId && change.RecordType == SyncRecordType.Document);
        var cycleAAfterServerRestart = CreateCycle(repoA, clientAAfterServerRestart, documentsA, documentContents);
        var receivedDeletes = await cycleAAfterServerRestart.SynchronizeOnceAsync(sessionA, header.VaultId);
        Assert.Equal(remoteDeletes.StoreVersion, receivedDeletes.Pull.Cursor);
        using (var access = await vaultsA.OpenAsync(_password))
        {
            Assert.Null(await noteServiceA.ReadNoteAsync(access, noteA.Id));
            Assert.Empty(await documentsA.ReadAllAsync(access));
        }
        var appliedTombstones = await repoA.ReadSyncTombstonesAsync();
        Assert.Contains(appliedTombstones, item => item.RecordType == VaultRecordType.Note && item.RecordId == noteA.Id);
        Assert.Contains(appliedTombstones, item => item.RecordType == VaultRecordType.Document && item.RecordId == documentA.DocumentId);
    }

    private async Task AddOwnerMembershipAsync(Guid accountId, Guid vaultId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);";
        command.Parameters.AddWithValue("@account", accountId);
        command.Parameters.AddWithValue("@vault", vaultId);
        await command.ExecuteNonQueryAsync();
    }

    private WebApplicationFactory<Program> CreateWebFactory() => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        IsolatedWebTestHost.Configure(builder);
        builder.UseSetting("Vault:DocumentsPath", ServerDocumentsPath);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
            ["Vault:WritesEnabled"] = "true",
            ["Vault:DocumentsPath"] = ServerDocumentsPath
        }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<SqlServerConnectionProvider>();
            services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
            services.RemoveAll<ICloudEntitlementSource>();
            services.AddSingleton<ICloudEntitlementSource, ActiveSyntheticEntitlement>();
        });
    });

    private async Task<int> CountServerChangesAsync(Guid vaultId, long afterCursor)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(1) FROM vault_changes WHERE vault_id=@vault AND store_version>@cursor;";
        command.Parameters.AddWithValue("@vault", vaultId);
        command.Parameters.AddWithValue("@cursor", afterCursor);
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<byte[]> CreateDesktopTokenAsync(SqlServerDesktopClientStore clients, Guid accountId,
        Guid vaultId, string name)
    {
        var created = await clients.CreateAsync(accountId, vaultId, Guid.NewGuid(), name, CancellationToken.None);
        Assert.NotNull(created);
        return System.Text.Encoding.ASCII.GetBytes(created.Value.Token);
    }

    private static SyncCycleService CreateCycle(IVaultRepository repository, HttpClient client,
        VaultDocumentService documents, IDocumentContentStore contents)
    {
        var gateway = new SyncDocumentContentClient(client);
        var upload = new DocumentContentSyncUploadService(contents, gateway);
        var download = new DocumentContentSyncDownloadService(contents, gateway);
        var uploadPreflight = new DocumentSyncOutboxPreflightService(repository, documents, upload);
        var downloadPreflight = new DocumentSyncRemoteContentPreflightService(documents, download, contents);
        return new SyncCycleService(
            new SyncOutboxPushService(repository, new SyncOutboxSender(repository, new SyncRecordWriter(client)), uploadPreflight),
            new SyncRemotePullService(repository, new SyncRemoteBatchReader(new SyncChangeReader(client)), downloadPreflight));
    }

    private static LoginEntry Entry(string name) => new(Guid.Empty, name, "synthetic-user", "synthetic-entry-password",
        "https://example.invalid", "synthetic note", null, [], false, 0);

    private static byte[] SyntheticDocument() =>
        [.. "synthetic-document-plaintext-marker"u8.ToArray(), .. Enumerable.Range(0, 16_384).Select(index => (byte)(index % 251))];

    private async Task<LoginEntry[]> ReadNamesAsync(VaultService vaults)
    {
        using var access = await vaults.OpenAsync(_password);
        return [.. await vaults.ReadEntriesAsync(access)];
    }

    private static async Task CopySqliteDatabaseAsync(string sourcePath, string destinationPath)
    {
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Pooling = false }.ToString());
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString());
        await source.OpenAsync();
        await destination.OpenAsync();
        source.BackupDatabase(destination);
    }

    private static bool Contains(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> marker) => bytes.IndexOf(marker) >= 0;

    private sealed class FixedCredentialProvider(byte[] token) : ISyncCredentialProvider, IDisposable
    {
        private byte[]? _token = token.ToArray();
        public ValueTask<SyncCredentialLease?> AcquireAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<SyncCredentialLease?>(new SyncCredentialLease(Volatile.Read(ref _token)?.ToArray()
                ?? throw new ObjectDisposedException(nameof(FixedCredentialProvider))));
        public void Dispose()
        {
            var tokenBytes = Interlocked.Exchange(ref _token, null);
            if (tokenBytes is not null) CryptographicOperations.ZeroMemory(tokenBytes);
        }
    }

    private sealed class FailNextWriteHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        public bool FailNextWrite { get; set; } = true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (FailNextWrite && request.Method != HttpMethod.Get)
            {
                FailNextWrite = false;
                throw new HttpRequestException("Synthetic transport interruption.");
            }
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class ActiveSyntheticEntitlement : ICloudEntitlementSource
    {
        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Active,
                new EntitlementState(false, new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), 2_000_000)));
        }
    }
}
