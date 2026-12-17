// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerEncryptedVaultSnapshotReaderTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _vaultId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account,N'Synthetic snapshot account',1,N'SNAPSHOT@EXAMPLE.INVALID',N'SyntheticHash'); INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);";
        command.Parameters.AddWithValue("@account", _accountId);
        command.Parameters.AddWithValue("@vault", _vaultId);
        await command.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Snapshot_keeps_every_envelope_beyond_the_legacy_page_size_and_excludes_documents()
    {
        var header = new EncryptedVaultHeader(2, uint.MaxValue, _vaultId, 1, 65536, 3, 2,
            new byte[16], Guid.NewGuid(), [21, 22, 23]);
        await new SqlServerVaultHeaderStore(_fixture.ConnectionString).ImportAsync(header, CancellationToken.None);
        var reader = new SqlServerEncryptedVaultSnapshotReader(_fixture.ConnectionString);
        Assert.Null((await reader.ReadSnapshotAsync(_vaultId)).LastModifiedUtc);
        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
        var expectedEntries = new Dictionary<Guid, byte[]>();
        var expectedNotes = new Dictionary<Guid, byte[]>();
        DateTimeOffset latest = default;
        foreach (var (type, count, expected) in new[]
        {
            (EncryptedVaultRecordType.VaultEntry, 207, expectedEntries),
            (EncryptedVaultRecordType.VaultNote, 103, expectedNotes)
        })
        for (var i = 0; i < count; i++)
        {
            var id = Guid.NewGuid();
            byte[] envelope = [(byte)type, (byte)(i / 256), (byte)(i % 256)];
            Assert.Equal(EncryptedVaultRecordMutationResult.Applied,
                await records.CreateAsync(_accountId, _vaultId, type, id, 1, envelope, 1_000_000, CancellationToken.None));
            expected.Add(id, envelope);
            var row = await records.GetAsync(_vaultId, type, id, CancellationToken.None);
            Assert.NotNull(row);
            if (row.UpdatedUtc > latest) latest = row.UpdatedUtc;
        }
        // Um registo de documento exige o conteúdo confirmado a que fica ligado (ciclo de vida do conteúdo).
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        var contentId = Guid.NewGuid();
        await contents.BeginAsync(_vaultId, contentId, 1, 10, CancellationToken.None);
        await contents.CommitAsync(_vaultId, contentId, [1], 10 + PocketVault.Web.Application.Vault.DocumentContentLimits.EnvelopeOverheadBytes, CancellationToken.None);
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied,
            await records.CreateDocumentAsync(_accountId, _vaultId, Guid.NewGuid(), 1, [3, 4, 5], 1_000_000, contentId, CancellationToken.None));

        var snapshot = await reader.ReadSnapshotAsync(_vaultId);
        Assert.Equal(uint.MaxValue, snapshot.Header.SchemaVersion);
        Assert.Equal(header.Salt, snapshot.Header.Salt);
        Assert.Equal(header.WrappedVaultKey, snapshot.Header.WrappedVaultKey);
        Assert.Equal(expectedEntries.Count, snapshot.Entries.Count);
        Assert.Equal(expectedNotes.Count, snapshot.Notes.Count);
        Assert.All(snapshot.Entries, x => Assert.Equal(expectedEntries[x.EntryId], x.Envelope));
        Assert.All(snapshot.Notes, x => Assert.Equal(expectedNotes[x.NoteId], x.Envelope));
        Assert.Equal(latest, snapshot.LastModifiedUtc);
    }

    [Fact]
    public async Task Snapshot_over_the_envelope_limit_is_refused_before_loading_any_envelope_and_at_the_limit_is_served()
    {
        var header = new EncryptedVaultHeader(2, uint.MaxValue, _vaultId, 1, 65536, 3, 2,
            new byte[16], Guid.NewGuid(), [21, 22, 23]);
        await new SqlServerVaultHeaderStore(_fixture.ConnectionString).ImportAsync(header, CancellationToken.None);
        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
        for (var i = 0; i < 5; i++)
            Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await records.CreateAsync(_accountId, _vaultId,
                i % 2 == 0 ? EncryptedVaultRecordType.VaultEntry : EncryptedVaultRecordType.VaultNote, Guid.NewGuid(), 1, new byte[100], 1_000_000, CancellationToken.None));

        var tooLarge = await Assert.ThrowsAsync<EncryptedVaultReplicaTooLargeException>(() =>
            new SqlServerEncryptedVaultSnapshotReader(_fixture.ConnectionString, 499).ReadSnapshotAsync(_vaultId));
        // I3: o 413 leva o cabeçalho cifrado para o cliente poder abrir o cofre pelo snapshot paginado (sem registos).
        Assert.NotNull(tooLarge.Header);
        Assert.Equal(_vaultId, tooLarge.Header!.VaultId);
        Assert.Equal(header.WrappedVaultKey, tooLarge.Header.WrappedVaultKey);
        var snapshot = await new SqlServerEncryptedVaultSnapshotReader(_fixture.ConnectionString, 500).ReadSnapshotAsync(_vaultId);
        Assert.Equal(5, snapshot.Entries.Count + snapshot.Notes.Count);
    }

    [Fact]
    public async Task Snapshot_rejects_missing_headers_and_propagates_cancellation()
    {
        var reader = new SqlServerEncryptedVaultSnapshotReader(_fixture.ConnectionString);
        await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(() => reader.ReadSnapshotAsync(Guid.Empty));
        await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(() => reader.ReadSnapshotAsync(_vaultId));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadSnapshotAsync(_vaultId, cancelled.Token));
    }

    [Fact]
    public async Task Snapshot_database_failure_is_sanitized_at_the_replica_boundary()
    {
        var missing = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            InitialCatalog = "PocketVaultMissingSynthetic_" + Guid.NewGuid().ToString("N")
        };
        var failure = await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(() =>
            new SqlServerEncryptedVaultSnapshotReader(missing.ConnectionString).ReadSnapshotAsync(_vaultId));
        Assert.Null(failure.InnerException);
        Assert.DoesNotContain(missing.InitialCatalog, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snapshot_contains_only_live_ciphertext_and_the_stored_header()
    {
        var header = new EncryptedVaultHeader(2, 7, _vaultId, 1, 65536, 3, 2,
            [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], Guid.NewGuid(), [21, 22, 23]);
        var headers = new SqlServerVaultHeaderStore(_fixture.ConnectionString);
        Assert.Equal(VaultHeaderImportOutcome.Created, await headers.ImportAsync(header, CancellationToken.None));

        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
        var entryId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var deletedId = Guid.NewGuid();
        byte[] entryEnvelope = [31, 32, 33];
        byte[] noteEnvelope = [41, 42, 43];
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await records.CreateAsync(_accountId, _vaultId, EncryptedVaultRecordType.VaultEntry, entryId, 1, entryEnvelope, 1_000_000, CancellationToken.None));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await records.CreateAsync(_accountId, _vaultId, EncryptedVaultRecordType.VaultNote, noteId, 1, noteEnvelope, 1_000_000, CancellationToken.None));
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await records.CreateAsync(_accountId, _vaultId, EncryptedVaultRecordType.VaultEntry, deletedId, 1, [51, 52, 53], 1_000_000, CancellationToken.None));
        Assert.True(await records.DeleteAsync(_vaultId, EncryptedVaultRecordType.VaultEntry, deletedId, 1, 2, CancellationToken.None));

        var otherVaultId = Guid.NewGuid();
        var otherHeader = header with { VaultId = otherVaultId, VaultKeyId = Guid.NewGuid() };
        Assert.Equal(VaultHeaderImportOutcome.Created, await headers.ImportAsync(otherHeader, CancellationToken.None));
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@vault", otherVaultId);
            await command.ExecuteNonQueryAsync();
        }
        var otherEntryId = Guid.NewGuid();
        Assert.Equal(EncryptedVaultRecordMutationResult.Applied, await records.CreateAsync(_accountId, otherVaultId, EncryptedVaultRecordType.VaultEntry,
            otherEntryId, 1, [61, 62, 63], 1_000_000, CancellationToken.None));

        var snapshot = await new SqlServerEncryptedVaultSnapshotReader(_fixture.ConnectionString)
            .ReadSnapshotAsync(_vaultId, CancellationToken.None);
        Assert.Equal(2, snapshot.Version);
        Assert.Equal(header.VaultId, snapshot.Header.VaultId);
        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(entryId, entry.EntryId);
        Assert.Equal(entryEnvelope, entry.Envelope);
        var note = Assert.Single(snapshot.Notes);
        Assert.Equal(noteId, note.NoteId);
        Assert.Equal(noteEnvelope, note.Envelope);
        Assert.DoesNotContain(snapshot.Entries, item => item.EntryId == otherEntryId);
    }
}
