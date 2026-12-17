// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// A fila de email (capacidade 1000) era partilhada entre emails de segurança e pedidos anónimos de reposição; com o SMTP
/// degradado um atacante enchia-a e bloqueava reposições e alterações de conta. Quotas lógicas por categoria sobre colunas
/// existentes (<c>failure_code</c> do pedido de reposição): os anónimos nunca ocupam mais de 500 e a reserva de segurança é
/// intocável por eles; cheia, o anónimo é descartado (sem exceção, resposta 202 igual no HTTP) e os avisos de segurança
/// são best-effort (a revogação nunca falha por falta de fila). Dados sintéticos.
/// </summary>
public sealed class EmailOutboxQuotaTests : IAsyncLifetime
{
    private const string ResetWorkType = "account-password-reset-request";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();
    private SqlServerEmailOutbox Outbox => new(_fixture.ConnectionString, _protection);
    private static TransactionalEmail Message => new("synthetic@example.invalid", "Synthetic notice", "synthetic-body", "<p>Synthetic notice</p>");
    private static AccountPasswordResetWorkItem Reset(string tag) => new($"QUOTA-{tag.ToUpperInvariant()}@EXAMPLE.INVALID", EmailLanguage.PortuguesePortugal);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Anonymous_reset_requests_stop_exactly_at_the_cap_and_extra_ones_are_dropped_silently()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None); // 1 de segurança (também fornece o payload protegido)
        await FillAsync(498, ResetWorkType);

        await Outbox.EnqueueAsync(Reset("last-allowed"), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(499, await CountAsync(anonymous: true));
        await Outbox.EnqueueAsync(Reset("cap"), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(500, await CountAsync(anonymous: true));
        await Outbox.EnqueueAsync(Reset("extra"), DateTimeOffset.UtcNow, CancellationToken.None); // não lança

        Assert.Equal(500, await CountAsync(anonymous: true));
        // A reserva continua disponível para segurança autenticada.
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        Assert.Equal(2, await CountAsync(anonymous: false));
    }

    [Fact]
    public async Task The_anonymous_cap_is_500_and_security_still_has_the_other_500()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await FillAsync(500, ResetWorkType);
        await Outbox.EnqueueAsync(Reset("over"), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(500, await CountAsync(anonymous: true));

        await FillAsync(498, null); // segurança até 499
        await Outbox.EnqueueAsync(Message, CancellationToken.None); // a 500.ª de segurança ainda cabe: total 1000
        Assert.Equal(1000, await CountAsync(anonymous: true) + await CountAsync(anonymous: false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Outbox.EnqueueAsync(Message, CancellationToken.None));
    }

    [Fact]
    public async Task A_queue_full_of_security_emails_drops_anonymous_requests_without_failing()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await FillAsync(999, null);
        Assert.Equal(1000, await CountAsync(anonymous: false));

        await Outbox.EnqueueAsync(Reset("full"), DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(0, await CountAsync(anonymous: true));
        Assert.Equal(1000, await CountAsync(anonymous: false));
    }

    [Fact]
    public async Task Concurrent_anonymous_requests_cannot_exceed_the_anonymous_cap()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await FillAsync(490, ResetWorkType);

        await Task.WhenAll(Enumerable.Range(0, 40).Select(index =>
            Outbox.EnqueueAsync(Reset(index.ToString()), DateTimeOffset.UtcNow, CancellationToken.None)));

        Assert.Equal(500, await CountAsync(anonymous: true));
    }

    [Fact]
    public async Task Concurrent_mixed_load_keeps_both_quotas_and_never_exceeds_the_total()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await FillAsync(449, null);       // segurança 450
        await FillAsync(450, ResetWorkType); // anónimos 450
        var security = Enumerable.Range(0, 50).Select(_ => Outbox.EnqueueAsync(Message, CancellationToken.None));
        var anonymous = Enumerable.Range(0, 80).Select(index => Outbox.EnqueueAsync(Reset(index.ToString()), DateTimeOffset.UtcNow, CancellationToken.None));

        await Task.WhenAll(security.Concat(anonymous));

        // Os 50 de segurança nunca são recusados por anónimos; os anónimos chegam ao seu teto (500) e os restantes são descartados.
        Assert.Equal(500, await CountAsync(anonymous: false));
        Assert.Equal(500, await CountAsync(anonymous: true));
    }

    [Fact]
    public async Task Password_change_succeeds_without_its_notice_when_the_queue_is_full()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await FillAsync(999, null);
        var account = await CreateAccountAsync("QUOTA-CHANGE@EXAMPLE.INVALID");
        var store = new SqlServerAuthStore(_fixture.ConnectionString, Outbox);

        var changed = await store.ChangePasswordAsync(account, "synthetic-hash", "synthetic-new-hash", DateTimeOffset.UtcNow, CancellationToken.None, Message);

        Assert.True(changed);
        Assert.Equal("synthetic-new-hash", await ScalarAsync("SELECT password_hash FROM accounts WHERE account_id=@account;", account));
        Assert.Equal(1000, await CountAsync(anonymous: false)); // o aviso foi descartado, nada mais foi inserido
    }

    [Fact]
    public async Task Password_reset_completion_succeeds_without_its_notice_when_the_queue_is_full()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await FillAsync(999, null);
        var account = await CreateAccountAsync("QUOTA-RESET@EXAMPLE.INVALID", proof: true);
        var hash = SHA256.HashData("synthetic-quota-reset-token"u8);
        var now = DateTimeOffset.UtcNow;
        await ExecuteAsync("INSERT INTO account_email_tokens(token_hash,account_id,purpose,email_at_issue,target_email,created_utc,expires_utc,consumed_utc) VALUES(@hash,@account,'reset',N'QUOTA-RESET@EXAMPLE.INVALID',NULL,DATEADD(minute,-5,SYSDATETIMEOFFSET()),DATEADD(minute,25,SYSDATETIMEOFFSET()),NULL);", account, hash);
        var store = new SqlServerAuthStore(_fixture.ConnectionString, Outbox);

        var applied = await store.ApplyEmailTokenAsync(hash, "reset", "synthetic-hash", "synthetic-new-hash", now, CancellationToken.None, Message);

        Assert.True(applied);
        Assert.Equal("synthetic-new-hash", await ScalarAsync("SELECT password_hash FROM accounts WHERE account_id=@account;", account));
        Assert.Equal(1000, await CountAsync(anonymous: false));
    }

    [Fact]
    public async Task Security_emails_are_dispatched_before_older_anonymous_requests()
    {
        var now = DateTimeOffset.UtcNow;
        await Outbox.EnqueueAsync(Reset("old"), now.AddSeconds(-30), CancellationToken.None);
        await Outbox.EnqueueAsync(Message, CancellationToken.None);

        var delivery = await Outbox.ClaimAsync(now.AddSeconds(5), CancellationToken.None);

        Assert.NotNull(delivery);
        Assert.False(delivery.IsPasswordResetRequest);
    }

    private async Task FillAsync(int count, string? failureCode)
    {
        await ExecuteAsync("""
            ;WITH n AS(SELECT TOP(@count) ROW_NUMBER() OVER(ORDER BY(SELECT NULL)) r FROM sys.all_objects a CROSS JOIN sys.all_objects b),
            source AS(SELECT TOP(1) payload,created_utc,expires_utc,next_attempt_utc FROM dbo.transactional_email_outbox ORDER BY created_utc)
            INSERT INTO dbo.transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc,failure_code)
            SELECT NEWID(),NULL,source.payload,'pending',0,source.created_utc,source.expires_utc,source.next_attempt_utc,@failure FROM n CROSS JOIN source;
            """, count: count, failureCode: failureCode);
    }

    private async Task<Guid> CreateAccountAsync(string email, bool proof = false)
    {
        var account = Guid.NewGuid();
        await ExecuteAsync("INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account,N'Synthetic quota account',1,@email,N'synthetic-hash');"
            + (proof ? " INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,@email,NEWID(),'verify',SYSDATETIMEOFFSET());" : ""),
            account, email: email);
        return account;
    }

    private async Task<int> CountAsync(bool anonymous)
    {
        var predicate = anonymous ? $"failure_code='{ResetWorkType}'" : $"(failure_code IS NULL OR failure_code<>'{ResetWorkType}')";
        return Convert.ToInt32(await ScalarAsync($"SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE state IN('pending','processing') AND {predicate};", Guid.Empty));
    }

    private async Task<object?> ScalarAsync(string sql, Guid account)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("@account", StringComparison.Ordinal)) command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        return await command.ExecuteScalarAsync();
    }

    private async Task ExecuteAsync(string sql, Guid? account = null, byte[]? hash = null, string? email = null, int? count = null, string? failureCode = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("@account", StringComparison.Ordinal)) command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account ?? Guid.Empty;
        if (sql.Contains("@hash", StringComparison.Ordinal)) command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = hash ?? [];
        if (sql.Contains("@email", StringComparison.Ordinal)) command.Parameters.Add("@email", System.Data.SqlDbType.NVarChar, 320).Value = email ?? "";
        if (sql.Contains("@count", StringComparison.Ordinal)) command.Parameters.Add("@count", System.Data.SqlDbType.Int).Value = count ?? 0;
        if (sql.Contains("@failure", StringComparison.Ordinal)) command.Parameters.Add("@failure", System.Data.SqlDbType.VarChar, 32).Value = (object?)failureCode ?? DBNull.Value;
        await command.ExecuteNonQueryAsync();
    }
}
