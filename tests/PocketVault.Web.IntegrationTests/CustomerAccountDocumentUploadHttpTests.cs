// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.Vault;

namespace PocketVault.Web.IntegrationTests;

public sealed class CustomerAccountDocumentUploadHttpTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly string _documentsRoot = Path.Combine(Path.GetTempPath(), "PocketVaultTest_Documents_" + Guid.NewGuid().ToString("N"));
    private readonly ConcurrentQueue<string> _exceptionTypes = new();
    private BlockingDocumentContentStore _blockingBlocks = null!;
    private ExpirableCoordinator _coordinator = null!;
    private string _uploadCoordinatorApplicationName = null!;
    private FaultingContentsStore _faultingContents = null!;
    private CustomerAccountPair _accounts = null!;
    private string _session = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _session = (await new SqlServerAuthStore(_fixture.ConnectionString)
            .CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
        _uploadCoordinatorApplicationName = "PocketVaultUploadFault_" + Guid.NewGuid().ToString("N");
        var appConnection = new SqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            ApplicationName = _uploadCoordinatorApplicationName
        }.ConnectionString;
        _faultingContents = new FaultingContentsStore(new SqlServerDocumentContentsStore(appConnection));
        _blockingBlocks = new BlockingDocumentContentStore(new DiskDocumentContentStore(_documentsRoot));
        _coordinator = new ExpirableCoordinator(new SqlServerDocumentUploadCoordinator(new SqlServerConnectionProvider(appConnection)));
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(new ExceptionTypeLoggerProvider(_exceptionTypes)));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PocketVaultAuth"] = appConnection,
                    ["Vault:WritesEnabled"] = "true",
                    ["Vault:DocumentsPath"] = _documentsRoot
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IVaultDocumentContentStore>();
                services.AddSingleton<IVaultDocumentContentStore>(_blockingBlocks);
                services.RemoveAll<IDocumentContentsStore>();
                services.AddSingleton<IDocumentContentsStore>(_faultingContents);
                services.RemoveAll<IDocumentUploadCoordinator>();
                services.AddSingleton<IDocumentUploadCoordinator>(_coordinator);
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(appConnection));
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new ActiveQuotaSource(2_000_000));
                services.RemoveAll<ICloudQuotaReservationStore>();
                services.AddSingleton<ICloudQuotaReservationStore, SqlServerCloudQuotaReservationStore>();
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        if (Directory.Exists(_documentsRoot)) Directory.Delete(_documentsRoot, recursive: true);
        if (File.Exists(_documentsRoot)) File.Delete(_documentsRoot);
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Deleting_document_metadata_makes_committed_content_unavailable_and_removes_its_blocks()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        var blocks = new DiskDocumentContentStore(_documentsRoot);

        Assert.Equal(DocumentContentBeginOutcome.Created,
            await contents.BeginAsync(_accounts.VaultA, contentId, 1, 1, CancellationToken.None));
        await blocks.BeginAsync(_accounts.VaultA, contentId, CancellationToken.None);
        await blocks.WriteChunkAsync(_accounts.VaultA, contentId, 0, new byte[95], CancellationToken.None);
        Assert.Equal(DocumentContentCommitOutcome.Committed,
            await contents.CommitAsync(_accounts.VaultA, contentId, [1], 95, CancellationToken.None));

        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = contentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using var delete = await SendAsync(client, HttpMethod.Delete,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token,
            JsonContent.Create(new { ExpectedRevision = "1", Revision = "2", ContentId = contentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        using var download = await SendAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token, null);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_documentsRoot, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));
        Assert.Equal(DocumentContentState.Aborted,
            (await contents.GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
        Assert.Equal(33, await ReadLogicalUsageAsync(_accounts.AccountA));
    }

    [Fact]
    public async Task Replacing_document_retires_old_content_and_links_the_new_content_atomically()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var oldContentId = Guid.NewGuid();
        var newContentId = Guid.NewGuid();
        await CreateCommittedContentAsync(oldContentId);
        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = oldContentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        await CreateCommittedContentAsync(newContentId);

        using var update = await SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token,
            JsonContent.Create(new
            {
                ExpectedRevision = "1", Revision = "2", Envelope = "Ag",
                PreviousContentId = oldContentId, ContentId = newContentId
            }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        Assert.Equal(DocumentContentState.Aborted, (await contents.GetAsync(_accounts.VaultA, oldContentId, CancellationToken.None))?.State);
        var newRow = await contents.GetAsync(_accounts.VaultA, newContentId, CancellationToken.None);
        Assert.Equal(DocumentContentState.Committed, newRow?.State);
        Assert.Equal(recordId, newRow?.DocumentRecordId);
        Assert.False(Directory.Exists(ContentDirectory(oldContentId)));
        Assert.True(Directory.Exists(ContentDirectory(newContentId)));
        Assert.Equal(129, await ReadLogicalUsageAsync(_accounts.AccountA));

        using var oldDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{oldContentId:D}/chunks/0", cookie, token, null);
        using var newDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{newContentId:D}/chunks/0", cookie, token, null);
        Assert.Equal(HttpStatusCode.NotFound, oldDownload.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newDownload.StatusCode);
    }

    [Fact]
    public async Task Replacement_conflict_discards_only_the_new_unlinked_content()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var oldContentId = Guid.NewGuid();
        var newContentId = Guid.NewGuid();
        await CreateCommittedContentAsync(oldContentId);
        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = oldContentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        await CreateCommittedContentAsync(newContentId);

        using var update = await SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token,
            JsonContent.Create(new
            {
                ExpectedRevision = "99", Revision = "100", Envelope = "Ag",
                PreviousContentId = oldContentId, ContentId = newContentId
            }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);

        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        Assert.Equal(DocumentContentState.Committed, (await contents.GetAsync(_accounts.VaultA, oldContentId, CancellationToken.None))?.State);
        Assert.Equal(DocumentContentState.Aborted, (await contents.GetAsync(_accounts.VaultA, newContentId, CancellationToken.None))?.State);
        Assert.True(Directory.Exists(ContentDirectory(oldContentId)));
        Assert.False(Directory.Exists(ContentDirectory(newContentId)));
        Assert.Equal(129, await ReadLogicalUsageAsync(_accounts.AccountA));
    }

    [Fact]
    public async Task Replacement_with_a_mismatched_legacy_reference_preserves_both_existing_contents()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var linkedContentId = Guid.NewGuid();
        var unrelatedLegacyContentId = Guid.NewGuid();
        var replacementId = Guid.NewGuid();
        await CreateCommittedContentAsync(linkedContentId);
        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = linkedContentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        await CreateCommittedContentAsync(unrelatedLegacyContentId);
        await SetLegacyLifecycleAsync(unrelatedLegacyContentId);
        await CreateCommittedContentAsync(replacementId);

        using var update = await SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token,
            JsonContent.Create(new
            {
                ExpectedRevision = "1", Revision = "2", Envelope = "Ag",
                PreviousContentId = unrelatedLegacyContentId, ContentId = replacementId
            }), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        Assert.Equal(DocumentContentState.Committed, (await contents.GetAsync(_accounts.VaultA, linkedContentId, CancellationToken.None))?.State);
        Assert.Equal(DocumentContentState.Committed, (await contents.GetAsync(_accounts.VaultA, unrelatedLegacyContentId, CancellationToken.None))?.State);
        Assert.Equal(DocumentContentState.Aborted, (await contents.GetAsync(_accounts.VaultA, replacementId, CancellationToken.None))?.State);
        Assert.True(Directory.Exists(ContentDirectory(linkedContentId)));
        Assert.True(Directory.Exists(ContentDirectory(unrelatedLegacyContentId)));
        Assert.False(Directory.Exists(ContentDirectory(replacementId)));
    }

    [Fact]
    public async Task Delete_with_a_mismatched_legacy_reference_preserves_metadata_and_both_contents()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var linkedContentId = Guid.NewGuid();
        var unrelatedLegacyContentId = Guid.NewGuid();
        await CreateCommittedContentAsync(linkedContentId);
        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = linkedContentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        await CreateCommittedContentAsync(unrelatedLegacyContentId);
        await SetLegacyLifecycleAsync(unrelatedLegacyContentId);

        using var delete = await SendAsync(client, HttpMethod.Delete,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token,
            JsonContent.Create(new { ExpectedRevision = "1", Revision = "2", ContentId = unrelatedLegacyContentId }), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        using var record = await SendAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token, null);
        Assert.Equal(HttpStatusCode.OK, record.StatusCode);
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        Assert.Equal(DocumentContentState.Committed, (await contents.GetAsync(_accounts.VaultA, linkedContentId, CancellationToken.None))?.State);
        Assert.Equal(DocumentContentState.Committed, (await contents.GetAsync(_accounts.VaultA, unrelatedLegacyContentId, CancellationToken.None))?.State);
        Assert.True(Directory.Exists(ContentDirectory(linkedContentId)));
        Assert.True(Directory.Exists(ContentDirectory(unrelatedLegacyContentId)));
    }

    [Fact]
    public async Task Filesystem_delete_failure_leaves_a_durable_abort_for_a_fresh_cleanup_round()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        await CreateCommittedContentAsync(contentId);
        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = contentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        _blockingBlocks.FailNextDelete();

        using var delete = await SendAsync(client, HttpMethod.Delete,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token,
            JsonContent.Create(new { ExpectedRevision = "1", Revision = "2", ContentId = contentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(DocumentContentState.Aborted,
            (await new SqlServerDocumentContentsStore(_fixture.ConnectionString).GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
        Assert.True(Directory.Exists(ContentDirectory(contentId)));
        Assert.Equal(33, await ReadLogicalUsageAsync(_accounts.AccountA));

        var cleanup = new DocumentUploadCleanupService(
            new SqlServerDocumentContentsStore(_fixture.ConnectionString), _blockingBlocks,
            new SqlServerCloudQuotaReservationStore(new SqlServerConnectionProvider(_fixture.ConnectionString)),
            new SqlServerDocumentUploadCoordinator(new SqlServerConnectionProvider(_fixture.ConnectionString)));
        var result = await cleanup.CleanAsync(DateTimeOffset.UtcNow.AddDays(-2));
        Assert.Equal(1, result.BlockDirectoriesRemoved);
        Assert.False(Directory.Exists(ContentDirectory(contentId)));
        Assert.Equal(DocumentContentState.Aborted,
            (await new SqlServerDocumentContentsStore(_fixture.ConnectionString).GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
    }

    [Fact]
    public async Task Sql_failure_rolls_back_metadata_tombstone_and_content_retirement_together()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var recordId = Guid.NewGuid();
        var contentId = Guid.NewGuid();
        await CreateCommittedContentAsync(contentId);
        using var create = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents", cookie, token,
            JsonContent.Create(new { RecordId = recordId, Revision = "1", Envelope = "AQ", ContentId = contentId }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TRIGGER dbo.fail_document_content_retirement ON dbo.document_contents AFTER UPDATE AS BEGIN IF EXISTS(SELECT 1 FROM inserted i JOIN deleted d ON d.vault_id=i.vault_id AND d.content_id=i.content_id WHERE d.state=2 AND i.state=3) THROW 51020, 'Synthetic SQL failure.', 1; END;";
            await command.ExecuteNonQueryAsync();
        }

        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);
        await Assert.ThrowsAsync<SqlException>(() => records.DeleteDocumentAsync(
            _accounts.VaultA, recordId, 1, 2, contentId, CancellationToken.None));
        Assert.Equal(129, await ReadLogicalUsageAsync(_accounts.AccountA));
        Assert.True(Directory.Exists(ContentDirectory(contentId)));

        using var record = await SendAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/records/documents/{recordId:D}", cookie, token, null);
        using var download = await SendAsync(client, HttpMethod.Get,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token, null);
        Assert.Equal(HttpStatusCode.OK, record.StatusCode);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(DocumentContentState.Committed,
            (await new SqlServerDocumentContentsStore(_fixture.ConnectionString).GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);
    }

    [Fact]
    public async Task Begin_that_fails_before_the_content_row_exists_releases_its_quota_reservation_and_answers_json()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();
        var before = await ReadLogicalUsageAsync(_accounts.AccountA);
        _faultingContents.FailNextBegin();

        using var failed = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());

        Assert.True((int)failed.StatusCode >= 500);
        Assert.Equal("application/problem+json", failed.Content.Headers.ContentType?.MediaType);
        Assert.Null(await new SqlServerDocumentContentsStore(_fixture.ConnectionString).GetAsync(_accounts.VaultA, contentId, CancellationToken.None));
        Assert.Equal(before, await ReadLogicalUsageAsync(_accounts.AccountA));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture);

        using var retry = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    private sealed class FaultingContentsStore(IDocumentContentsStore inner) : IDocumentContentsStore
    {
        private int _failNextBegin;
        public void FailNextBegin() => Interlocked.Exchange(ref _failNextBegin, 1);
        public Task<DocumentContentRow?> GetAsync(Guid vaultId, Guid contentId, CancellationToken ct) => inner.GetAsync(vaultId, contentId, ct);
        public Task<DocumentContentBeginOutcome> BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken ct) =>
            Interlocked.Exchange(ref _failNextBegin, 0) == 1
                ? throw new TimeoutException("Synthetic transient failure before the content row exists.")
                : inner.BeginAsync(vaultId, contentId, totalChunks, totalPlaintextBytes, ct);
        public Task<DocumentContentCommitOutcome> CommitAsync(Guid vaultId, Guid contentId, byte[] header, long ciphertextBytes, CancellationToken ct) => inner.CommitAsync(vaultId, contentId, header, ciphertextBytes, ct);
        public Task<DocumentContentAbortOutcome> AbortAsync(Guid vaultId, Guid contentId, CancellationToken ct) => inner.AbortAsync(vaultId, contentId, ct);
        public Task<bool> AbortOrphanAsync(Guid vaultId, Guid contentId, DateTimeOffset olderThan, CancellationToken ct) => inner.AbortOrphanAsync(vaultId, contentId, olderThan, ct);
        public Task TouchAsync(Guid vaultId, Guid contentId, CancellationToken ct) => inner.TouchAsync(vaultId, contentId, ct);
        public Task<IReadOnlyList<DocumentContentRow>> ListStaleUploadsAsync(DateTimeOffset olderThan, DateTimeOffset retryBefore, CancellationToken ct) => inner.ListStaleUploadsAsync(olderThan, retryBefore, ct);
        public Task MarkCleanupAttemptedAsync(Guid vaultId, Guid contentId, DateTimeOffset attemptedUtc, CancellationToken ct) => inner.MarkCleanupAttemptedAsync(vaultId, contentId, attemptedUtc, ct);
        public Task<bool> DeleteIfMissingAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> delete, CancellationToken ct) => inner.DeleteIfMissingAsync(vaultId, contentId, delete, ct);
    }

    private async Task<long> ReadLogicalUsageAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(r.envelope))) FROM encrypted_vault_records r INNER JOIN vault_memberships m ON m.vault_id=r.vault_id AND m.account_id=@account WHERE r.is_deleted=0 AND r.envelope IS NOT NULL),0)+COALESCE((SELECT SUM(d.ciphertext_bytes) FROM document_contents d INNER JOIN vault_memberships m ON m.vault_id=d.vault_id AND m.account_id=@account WHERE d.state=2 AND d.ciphertext_bytes IS NOT NULL),0)+COALESCE((SELECT SUM(q.reserved_bytes) FROM cloud_quota_reservations q WHERE q.account_id=@account AND q.expires_utc>SYSDATETIMEOFFSET()),0);";
        command.Parameters.AddWithValue("@account", accountId);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task CreateCommittedContentAsync(Guid contentId)
    {
        var contents = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
        var blocks = new DiskDocumentContentStore(_documentsRoot);
        Assert.Equal(DocumentContentBeginOutcome.Created,
            await contents.BeginAsync(_accounts.VaultA, contentId, 1, 1, CancellationToken.None));
        await blocks.BeginAsync(_accounts.VaultA, contentId, CancellationToken.None);
        await blocks.WriteChunkAsync(_accounts.VaultA, contentId, 0, new byte[95], CancellationToken.None);
        Assert.Equal(DocumentContentCommitOutcome.Committed,
            await contents.CommitAsync(_accounts.VaultA, contentId, [1], 95, CancellationToken.None));
    }

    private async Task SetLegacyLifecycleAsync(Guid contentId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE document_contents SET lifecycle_managed=0 WHERE vault_id=@vault AND content_id=@content;";
        command.Parameters.AddWithValue("@vault", _accounts.VaultA);
        command.Parameters.AddWithValue("@content", contentId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private string ContentDirectory(Guid contentId) => Path.Combine(_documentsRoot, _accounts.VaultA.ToString("N"), contentId.ToString("N"));

    [Theory]
    [InlineData("UPDATE beta_access_settings SET emergency_stop=1")]
    [InlineData("UPDATE beta_access_settings SET max_storage_bytes=1")]
    public async Task Uploads_are_paused_by_the_emergency_stop_and_by_the_global_storage_ceiling(string pause)
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = pause;
            await command.ExecuteNonQueryAsync();
        }
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();

        using var begin = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, begin.StatusCode);
        Assert.Contains("uploads-paused", await begin.Content.ReadAsStringAsync());
        using var chunk = await SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token, new ByteArrayContent(new byte[95]));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, chunk.StatusCode);
        Assert.False(File.Exists(ChunkPath(_accounts.VaultA, contentId)));
    }

    [Fact]
    public async Task A_lease_lost_at_begin_answers_503_without_storing_the_idempotent_response_and_the_retry_succeeds()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();
        var key = Guid.NewGuid();
        _coordinator.Expired = true;

        using (var lost = await SendAsync(client, HttpMethod.Post, $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
                   JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), key))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, lost.StatusCode);
        Assert.Equal(0, await IdempotencyRowsAsync(key));

        _coordinator.Expired = false;
        using var retried = await SendAsync(client, HttpMethod.Post, $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), key);
        Assert.Contains(retried.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.OK });
        Assert.Equal(1, await IdempotencyRowsAsync(key));
    }

    [Fact]
    public async Task A_lease_lost_at_commit_answers_503_without_committing_or_storing_the_idempotent_response()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();
        using (var begin = await SendAsync(client, HttpMethod.Post, $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
                   JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, begin.StatusCode);
        using (var chunk = await SendAsync(client, HttpMethod.Put, $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token,
                   new ByteArrayContent(new byte[95])))
            Assert.Equal(HttpStatusCode.Created, chunk.StatusCode);
        var key = Guid.NewGuid();
        _coordinator.Expired = true;

        using (var lost = await SendAsync(client, HttpMethod.Post, $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/commit", cookie, token,
                   JsonContent.Create(new { header = "AQ" }), key))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, lost.StatusCode);
        Assert.Equal(0, await IdempotencyRowsAsync(key));
        Assert.Equal(DocumentContentState.Uploading,
            (await new SqlServerDocumentContentsStore(_fixture.ConnectionString).GetAsync(_accounts.VaultA, contentId, CancellationToken.None))?.State);

        _coordinator.Expired = false;
        using var retried = await SendAsync(client, HttpMethod.Post, $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/commit", cookie, token,
            JsonContent.Create(new { header = "AQ" }), key);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
    }

    private async Task<int> IdempotencyRowsAsync(Guid key)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM write_idempotency WHERE idempotency_key=@key;";
        command.Parameters.AddWithValue("@key", key);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private sealed class ExpirableCoordinator(IDocumentUploadCoordinator inner) : IDocumentUploadCoordinator
    {
        public volatile bool Expired;

        public async Task<IDocumentUploadLease> AcquireAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            new Lease(await inner.AcquireAsync(vaultId, contentId, cancellationToken), this);

        private sealed class Lease(IDocumentUploadLease real, ExpirableCoordinator owner) : IDocumentUploadLease
        {
            public CancellationToken LeaseLost => real.LeaseLost;
            public Task EnsureHeldAsync(CancellationToken cancellationToken) =>
                owner.Expired ? throw new DocumentUploadLeaseLostException() : real.EnsureHeldAsync(cancellationToken);
            public ValueTask DisposeAsync() => real.DisposeAsync();
        }
    }

    [Fact]
    public async Task Declared_one_byte_upload_rejects_oversized_chunk_before_persisting_any_bytes()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();

        using var begin = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());
        Assert.True(begin.StatusCode == HttpStatusCode.Created,
            $"Begin returned {(int)begin.StatusCode}; observed exception types: {string.Join(",", _exceptionTypes)}");

        var oversizedBytes = new byte[1_048_670];
        using var oversized = await SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token,
            new ByteArrayContent(oversizedBytes));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
        Assert.False(File.Exists(ChunkPath(_accounts.VaultA, contentId)));

        using var exact = await SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token,
            new ByteArrayContent(new byte[95]));
        Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
        Assert.Equal(95, new FileInfo(ChunkPath(_accounts.VaultA, contentId)).Length);
    }

    [Fact]
    public async Task Concurrent_chunk_write_and_abort_never_leave_an_aborted_upload_with_blocks()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();
        using var begin = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, begin.StatusCode);

        var put = SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token,
            new ByteArrayContent(new byte[95]));
        var abort = SendAsync(client, HttpMethod.Delete,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token, null, Guid.NewGuid());
        using var putResponse = await put;
        using var abortResponse = await abort;

        Assert.Contains(putResponse.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.NotFound });
        Assert.Equal(HttpStatusCode.NoContent, abortResponse.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_documentsRoot, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));
    }

    [Fact]
    public async Task Failed_disk_initialization_does_not_abort_an_upload_whose_row_was_created()
    {
        await File.WriteAllTextAsync(_documentsRoot, "synthetic path blocker");
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();

        using var begin = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.InternalServerError, begin.StatusCode);
        var row = await new SqlServerDocumentContentsStore(_fixture.ConnectionString)
            .GetAsync(_accounts.VaultA, contentId, CancellationToken.None);
        Assert.Equal(DocumentContentState.Uploading, row?.State);
    }

    [Fact]
    public async Task Expiring_the_sql_upload_lease_during_put_keeps_abort_serialized_with_filesystem_write()
    {
        using var client = _factory.CreateClient();
        var (cookie, token) = await GetAntiforgeryAsync(client);
        var contentId = Guid.NewGuid();
        using var begin = await SendAsync(client, HttpMethod.Post,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token,
            JsonContent.Create(new { TotalChunks = 1, TotalContentBytes = 1 }), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, begin.StatusCode);

        _blockingBlocks.PauseNextWrite();
        var putTask = SendAsync(client, HttpMethod.Put,
            $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}/chunks/0", cookie, token,
            new ByteArrayContent(new byte[95]));
        try
        {
            await _blockingBlocks.WritePaused.WaitAsync(TimeSpan.FromSeconds(20));
            // ADR-0076: já não há sessão SQL a matar; o equivalente é a lease expirar no servidor durante o PUT
            // (instância parada/pausada). A lease do PUT é recuada no tempo e o abort toma-a.
            await using (var control = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var expire = control.CreateCommand())
            {
                expire.CommandText = "UPDATE dbo.document_upload_leases SET acquired_utc=DATEADD(minute,-10,SYSUTCDATETIME()), renewed_utc=DATEADD(minute,-10,SYSUTCDATETIME()), expires_utc=DATEADD(minute,-9,SYSUTCDATETIME()) WHERE vault_id=@vault AND content_id=@content AND lease_id<>'00000000-0000-0000-0000-000000000000';";
                expire.Parameters.AddWithValue("@vault", _accounts.VaultA);
                expire.Parameters.AddWithValue("@content", contentId);
                Assert.Equal(1, await expire.ExecuteNonQueryAsync());
            }

            var abortTask = SendAsync(client, HttpMethod.Delete,
                $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token, null, Guid.NewGuid());
            await _blockingBlocks.DeleteIfEntered.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.False(abortTask.IsCompleted);

            _blockingBlocks.ReleaseWrite();
            using var put = await putTask.WaitAsync(TimeSpan.FromSeconds(20));
            using var abort = await abortTask.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Contains(put.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.NotFound });
            Assert.Equal(HttpStatusCode.NoContent, abort.StatusCode);

            var metadata = new SqlServerDocumentContentsStore(_fixture.ConnectionString);
            var row = await metadata.GetAsync(_accounts.VaultA, contentId, CancellationToken.None);
            Assert.Equal(DocumentContentState.Aborted, row?.State);
            Assert.False(Directory.Exists(Path.Combine(_documentsRoot, _accounts.VaultA.ToString("N"), contentId.ToString("N"))));

            await using var verifyReservation = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var reservationCount = verifyReservation.CreateCommand();
            reservationCount.CommandText = "SELECT COUNT_BIG(1) FROM cloud_quota_reservations WHERE account_id=@account AND vault_id=@vault AND reservation_id=@reservation;";
            reservationCount.Parameters.AddWithValue("@account", _accounts.AccountA);
            reservationCount.Parameters.AddWithValue("@vault", _accounts.VaultA);
            reservationCount.Parameters.AddWithValue("@reservation", contentId);
            Assert.Equal(0L, Convert.ToInt64(await reservationCount.ExecuteScalarAsync(), CultureInfo.InvariantCulture));

            using var retryAbort = await SendAsync(client, HttpMethod.Delete,
                $"/api/vaults/{_accounts.VaultA:D}/documents/{contentId:D}", cookie, token, null, Guid.NewGuid());
            Assert.Equal(HttpStatusCode.NoContent, retryAbort.StatusCode);
        }
        finally
        {
            _blockingBlocks.ReleaseWrite();
            if (!putTask.IsCompleted)
            {
                try { using var ignored = await putTask.WaitAsync(TimeSpan.FromSeconds(20)); }
                catch (Exception) { }
            }
        }
    }

    private string ChunkPath(Guid vaultId, Guid contentId) => Path.Combine(_documentsRoot,
        vaultId.ToString("N"), contentId.ToString("N"), "000000.pvchunk");

    private async Task<(string Cookie, string? Token)> GetAntiforgeryAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0], json.GetProperty("requestToken").GetString());
    }

    private async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        string antiforgeryCookie, string? token, HttpContent? content, Guid? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}; {antiforgeryCookie}");
        request.Headers.Add("RequestVerificationToken", token);
        if (idempotencyKey is { } key) request.Headers.Add("Idempotency-Key", key.ToString("D"));
        return await client.SendAsync(request);
    }

    private sealed class ActiveQuotaSource(long bytes) : ICloudEntitlementSource
    {
        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Active, new EntitlementState(false,
                new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), bytes)));
        }
    }

    private sealed class ExceptionTypeLoggerProvider(ConcurrentQueue<string> exceptionTypes) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new ExceptionTypeLogger(exceptionTypes);
        public void Dispose() { }
    }

    private sealed class ExceptionTypeLogger(ConcurrentQueue<string> exceptionTypes) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (exception is not null) exceptionTypes.Enqueue(exception.GetType().Name);
        }
    }

    private sealed class BlockingDocumentContentStore(IVaultDocumentContentStore inner) : IVaultDocumentContentStore
    {
        private TaskCompletionSource _writePaused = NewSignal();
        private TaskCompletionSource _continueWrite = NewSignal();
        private TaskCompletionSource _deleteIfEntered = NewSignal();
        private int _pauseNextWrite;
        private int _failNextDelete;

        public Task WritePaused => _writePaused.Task;
        public Task DeleteIfEntered => _deleteIfEntered.Task;

        public void FailNextDelete() => Interlocked.Exchange(ref _failNextDelete, 1);

        public void PauseNextWrite()
        {
            _writePaused = NewSignal();
            _continueWrite = NewSignal();
            _deleteIfEntered = NewSignal();
            Interlocked.Exchange(ref _pauseNextWrite, 1);
        }

        public void ReleaseWrite() => _continueWrite.TrySetResult();

        public Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            inner.BeginAsync(vaultId, contentId, cancellationToken);

        public Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk,
            CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? isUploadActive = null)
        {
            if (Interlocked.Exchange(ref _pauseNextWrite, 0) != 1 || isUploadActive is null)
                return inner.WriteChunkAsync(vaultId, contentId, index, chunk, cancellationToken, isUploadActive);

            return inner.WriteChunkAsync(vaultId, contentId, index, chunk, cancellationToken, async token =>
            {
                var active = await isUploadActive(token);
                if (active)
                {
                    _writePaused.TrySetResult();
                    await _continueWrite.Task.WaitAsync(token);
                }
                return active;
            });
        }

        public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken) =>
            inner.OpenChunkAsync(vaultId, contentId, index, cancellationToken);

        public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            inner.ListChunksAsync(vaultId, contentId, cancellationToken);

        public Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes,
            CancellationToken cancellationToken) => inner.VerifyCompleteAsync(vaultId, contentId, totalChunks, totalPlaintextBytes, cancellationToken);

        public Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken) =>
            inner.DeleteAsync(vaultId, contentId, cancellationToken);

        public Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId,
            Func<CancellationToken, Task<bool>> transition, CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _failNextDelete, 0) == 1)
                throw new IOException("Synthetic document filesystem failure.");
            _deleteIfEntered.TrySetResult();
            return inner.DeleteIfAsync(vaultId, contentId, transition, cancellationToken);
        }

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
