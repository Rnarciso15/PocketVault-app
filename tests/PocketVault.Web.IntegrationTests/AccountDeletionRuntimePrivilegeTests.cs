// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;
using System.Security.Cryptography;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>ADR-0080: a eliminação corre com o papel de runtime de menor privilégio, que continua sem DELETE em accounts.</summary>
public sealed class AccountDeletionRuntimePrivilegeTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly SqlServerDisposableFixture _empty = new();
    private SqlServerRuntimePrincipal _runtime = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _empty.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _runtime = await SqlServerRuntimePrincipal.CreateAsync(_fixture, _empty);
        await _runtime.GrantCombinedRuntimePermissionsAsync();
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        await _empty.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task The_runtime_role_can_delete_an_account_and_drain_the_purge_queue_but_not_delete_accounts()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var runtime = _runtime.ForDatabase(_fixture);
        var store = new SqlServerAccountDeletionStore(runtime, new SqlServerEmailOutbox(runtime, new EphemeralDataProtectionProvider()));

        var outcome = await store.DeleteAsync(account.AccountId, account.PasswordHash,
            new TransactionalEmail("RICH-DELETE@EXAMPLE.INVALID", "s", "t", "<p>h</p>"), DateTimeOffset.UtcNow,
            CancellationToken.None);

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, outcome);
        Assert.All(await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", account.AccountId, "accounts"),
            pair => Assert.True(pair.Value == 0, pair.Key));
        var queue = new SqlServerDocumentContentPurgeStore(runtime);
        var due = await queue.ListDueAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None);
        Assert.Equal(2, due.Count);
        await queue.RecordAttemptAsync(due[0].VaultId, due[0].ContentId, DateTimeOffset.UtcNow, CancellationToken.None);
        foreach (var item in due) await queue.CompleteAsync(item.VaultId, item.ContentId, CancellationToken.None);
        Assert.True(await queue.IsVaultReleasedAsync(account.VaultId, CancellationToken.None));

        foreach (var sql in new[]
        {
            "DELETE FROM dbo.accounts WHERE 1=0;",
            "UPDATE dbo.accounts SET email_normalized=email_normalized WHERE 1=0;",
            "TRUNCATE TABLE dbo.web_sessions;"
        })
        {
            await using var connection = new SqlConnection(runtime);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            var denied = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync());
            if (sql.StartsWith("UPDATE", StringComparison.Ordinal)) { Assert.Null(denied); continue; }
            // 229 = permissão negada; 1088 = objeto invisível sem permissão (TRUNCATE).
            Assert.Contains(Assert.IsType<SqlException>(denied).Number, new[] { 229, 1088 });
        }
    }
}
