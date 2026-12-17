// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.Vault;

namespace PocketVault.Web.IntegrationTests;

/// <summary>ADR-0080: o conteúdo em disco só sai depois do commit, por tarefa idempotente com retentativas.</summary>
public sealed class AccountDeletionDiskPurgeTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"PocketVault-Purge-{Guid.NewGuid():N}");
    private string _root = null!;
    private DiskDocumentContentStore _disk = null!;
    private SqlServerDocumentContentPurgeStore _queue = null!;
    private SqlServerAccountDeletionStore _deletion = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _root = Path.Combine(_parent, "documents");
        Directory.CreateDirectory(_root);
        _disk = new DiskDocumentContentStore(_root);
        _queue = new SqlServerDocumentContentPurgeStore(_fixture.ConnectionString);
        _deletion = new SqlServerAccountDeletionStore(_fixture.ConnectionString,
            new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider()));
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        if (Directory.Exists(_parent)) Directory.Delete(_parent, recursive: true);
    }

    private DocumentContentPurgeService Service(IVaultDocumentContentStore? blocks = null, SqlServerDocumentUploadCoordinator? coordinator = null) =>
        new(_queue, blocks ?? _disk, coordinator ?? new SqlServerDocumentUploadCoordinator(new SqlServerConnectionProvider(_fixture.ConnectionString)),
            NullLogger<DocumentContentPurgeService>.Instance);

    private async Task WriteContentAsync(Guid vault, Guid content)
    {
        await _disk.BeginAsync(vault, content, default);
        await _disk.WriteChunkAsync(vault, content, 0, new byte[DocumentContentLimits.MinimumChunkBytes + 3], default);
    }

    private string ContentPath(Guid vault, Guid content) => Path.Combine(_root, vault.ToString("N"), content.ToString("N"));

    private Task DeleteAsync(RichAccount account) =>
        _deletion.DeleteAsync(account.AccountId, account.PasswordHash, null, DateTimeOffset.UtcNow, CancellationToken.None);

    [Fact]
    public async Task Disk_content_survives_the_commit_and_is_removed_by_the_purge_without_touching_other_accounts()
    {
        var other = await CustomerAccountTestData.SeedAsync(_fixture);
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await WriteContentAsync(account.VaultId, account.CommittedContentId);
        await WriteContentAsync(account.VaultId, account.UploadingContentId);
        await WriteContentAsync(other.VaultA, other.DocumentA);
        var quarantine = ContentPath(account.VaultId, account.CommittedContentId) + ".deleting-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(quarantine);
        await File.WriteAllBytesAsync(Path.Combine(quarantine, "000000.pvchunk"), [1]);

        await DeleteAsync(account);

        Assert.True(Directory.Exists(ContentPath(account.VaultId, account.CommittedContentId)), "nothing leaves the disk before the commit");
        Assert.Equal(2, await Service().RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.False(Directory.Exists(Path.Combine(_root, account.VaultId.ToString("N"))));
        Assert.True(Directory.Exists(ContentPath(other.VaultA, other.DocumentA)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges;"));
        Assert.Equal(0, await Service().RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None));
    }

    [Fact]
    public async Task A_failure_keeps_the_task_and_the_retry_waits_for_the_backoff_then_completes()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await WriteContentAsync(account.VaultId, account.CommittedContentId);
        await WriteContentAsync(account.VaultId, account.UploadingContentId);
        await DeleteAsync(account);
        var flaky = new FlakyBlocks(_disk, failures: 1);
        var now = DateTimeOffset.UtcNow;

        Assert.Equal(1, await Service(flaky).RunOnceAsync(now, CancellationToken.None));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges WHERE attempts=1 AND last_attempt_utc IS NOT NULL;"));
        Assert.Single(Directory.GetDirectories(Path.Combine(_root, account.VaultId.ToString("N"))));

        Assert.Equal(0, await Service(flaky).RunOnceAsync(now.AddMinutes(1), CancellationToken.None));
        Assert.Equal(1, await Service(flaky).RunOnceAsync(now.AddMinutes(11), CancellationToken.None));

        Assert.False(Directory.Exists(Path.Combine(_root, account.VaultId.ToString("N"))));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges;"));
    }

    [Fact]
    public async Task Contents_with_nothing_on_disk_complete_without_leaving_a_folder_behind()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await DeleteAsync(account);

        Assert.Equal(2, await Service().RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public async Task A_new_vault_that_reuses_the_identifier_keeps_its_own_documents()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await WriteContentAsync(account.VaultId, account.CommittedContentId);
        await DeleteAsync(account);
        await AccountDeletionTestData.ScalarAsync(_fixture, "INSERT INTO dbo.vaults(vault_id) VALUES(@v); SELECT 1;", ("@v", account.VaultId));
        var fresh = Guid.NewGuid();
        await WriteContentAsync(account.VaultId, fresh);

        await Service().RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.False(Directory.Exists(ContentPath(account.VaultId, account.CommittedContentId)));
        Assert.True(Directory.Exists(ContentPath(account.VaultId, fresh)));
    }

    [Fact]
    public async Task A_content_with_a_live_row_is_never_removed_from_disk_and_its_stale_task_is_dropped()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await WriteContentAsync(account.VaultId, account.CommittedContentId);
        await WriteContentAsync(account.VaultId, account.UploadingContentId);
        await DeleteAsync(account);
        // O identificador do cofre volta a existir com uma linha viva para um dos conteúdos ainda em fila.
        await AccountDeletionTestData.ScalarAsync(_fixture, "INSERT INTO dbo.vaults(vault_id) VALUES(@v); SELECT 1;", ("@v", account.VaultId));
        await AccountDeletionTestData.ScalarAsync(_fixture,
            "INSERT INTO dbo.document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,created_utc) VALUES(@v,@c,1,1,1,SYSDATETIMEOFFSET()); SELECT 1;",
            ("@v", account.VaultId), ("@c", account.CommittedContentId));

        Assert.Equal(1, await Service().RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.True(Directory.Exists(ContentPath(account.VaultId, account.CommittedContentId)));
        Assert.False(Directory.Exists(ContentPath(account.VaultId, account.UploadingContentId)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges;"));
    }

    [Fact]
    public async Task A_content_whose_lease_is_held_by_another_instance_is_not_purged_until_the_lease_is_released()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await WriteContentAsync(account.VaultId, account.CommittedContentId);
        await DeleteAsync(account);
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        var other = new SqlServerDocumentUploadCoordinator(provider);
        var impatient = new SqlServerDocumentUploadCoordinator(provider, TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(300));
        var now = DateTimeOffset.UtcNow;

        await using (await other.AcquireAsync(account.VaultId, account.CommittedContentId, CancellationToken.None))
        {
            await Service(coordinator: impatient).RunOnceAsync(now, CancellationToken.None);

            Assert.True(Directory.Exists(ContentPath(account.VaultId, account.CommittedContentId)), "a held lease must keep the blocks on disk");
            Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture,
                "SELECT COUNT(*) FROM dbo.document_content_purges WHERE content_id=@c AND attempts=1;", ("@c", account.CommittedContentId)));
        }

        await Service().RunOnceAsync(now.AddHours(1), CancellationToken.None);
        Assert.False(Directory.Exists(ContentPath(account.VaultId, account.CommittedContentId)));
    }

    [Fact]
    public async Task The_vault_folder_is_never_removed_while_it_still_holds_content()
    {
        var vault = Guid.NewGuid();
        var content = Guid.NewGuid();
        await WriteContentAsync(vault, content);

        await _disk.RemoveVaultDirectoryIfEmptyAsync(vault, CancellationToken.None);

        Assert.True(Directory.Exists(ContentPath(vault, content)));
        await _disk.RemoveVaultDirectoryIfEmptyAsync(Guid.NewGuid(), CancellationToken.None);
    }

    private sealed class FlakyBlocks(IVaultDocumentContentStore inner, int failures) : IVaultDocumentContentStore
    {
        private int _remaining = failures;

        public Task BeginAsync(Guid vaultId, Guid contentId, CancellationToken ct) => inner.BeginAsync(vaultId, contentId, ct);
        public Task<ChunkWriteOutcome> WriteChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> chunk,
            CancellationToken ct, Func<CancellationToken, Task<bool>>? isUploadActive = null) => inner.WriteChunkAsync(vaultId, contentId, index, chunk, ct, isUploadActive);
        public Task<Stream> OpenChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken ct) => inner.OpenChunkAsync(vaultId, contentId, index, ct);
        public Task<IReadOnlyList<DocumentChunkInfo>> ListChunksAsync(Guid vaultId, Guid contentId, CancellationToken ct) => inner.ListChunksAsync(vaultId, contentId, ct);
        public Task<long> VerifyCompleteAsync(Guid vaultId, Guid contentId, int totalChunks, long totalPlaintextBytes, CancellationToken ct) =>
            inner.VerifyCompleteAsync(vaultId, contentId, totalChunks, totalPlaintextBytes, ct);
        public Task DeleteAsync(Guid vaultId, Guid contentId, CancellationToken ct)
        {
            if (Interlocked.Decrement(ref _remaining) >= 0) throw new IOException("synthetic disk failure");
            return inner.DeleteAsync(vaultId, contentId, ct);
        }
        public Task<bool> DeleteIfAsync(Guid vaultId, Guid contentId, Func<CancellationToken, Task<bool>> transition, CancellationToken ct) =>
            inner.DeleteIfAsync(vaultId, contentId, transition, ct);
        public Task RemoveVaultDirectoryIfEmptyAsync(Guid vaultId, CancellationToken ct) => inner.RemoveVaultDirectoryIfEmptyAsync(vaultId, ct);
    }
}
