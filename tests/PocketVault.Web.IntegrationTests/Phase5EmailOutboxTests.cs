// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Feedback;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class Phase5EmailOutboxTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();
    private SqlServerEmailOutbox Outbox => new(_fixture.ConnectionString, _protection);
    private static TransactionalEmail Message => new("synthetic@example.invalid", "Synthetic notice", "synthetic-action-token-which-must-stay-protected", "<p>Synthetic notice</p>");

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Sql_payload_is_protected_and_requires_the_original_protection_keys()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var delivery = await Outbox.ClaimAsync(DateTimeOffset.UtcNow.AddSeconds(1), CancellationToken.None);
        Assert.NotNull(delivery);
        Assert.False(delivery.Payload.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Message.TextBody)) >= 0);
        Assert.Equal(Message, new SqlServerEmailOutbox(_fixture.ConnectionString, _protection).Read(delivery));
        var differentKeys = new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider());
        Assert.Throws<CryptographicException>(() => differentKeys.Read(delivery));
        var stored = await ReadStateAsync(delivery.MessageId);
        Assert.True(stored.HasPayload);
        Assert.Equal("processing", stored.State);
    }

    [Fact]
    public async Task Password_reset_request_is_protected_and_abandoned_claims_retry_safely()
    {
        const string email = "TIMING-QUEUE@EXAMPLE.INVALID";
        var request = new AccountPasswordResetWorkItem(email, EmailLanguage.English);
        var now = DateTimeOffset.UtcNow;
        await Outbox.EnqueueAsync(request, now, CancellationToken.None);
        var payload = await ReadPendingPayloadAsync();
        Assert.False(payload.AsSpan().IndexOf(Encoding.UTF8.GetBytes(email)) >= 0);

        var first = Assert.IsType<OutboxDelivery>(await Outbox.ClaimAsync(now, CancellationToken.None));
        Assert.True(first.IsPasswordResetRequest);
        var workItem = Outbox.ReadWorkItem(first);
        Assert.Equal(request, workItem.PasswordResetRequest);
        Assert.Null(workItem.Email);
        Assert.Throws<CryptographicException>(() => Outbox.Read(first));

        Assert.Null(await Outbox.ClaimAsync(now.AddSeconds(121), CancellationToken.None));
        var retried = Assert.IsType<OutboxDelivery>(await Outbox.ClaimAsync(now.AddSeconds(152), CancellationToken.None));
        Assert.True(retried.IsPasswordResetRequest);
        Assert.Equal(2, retried.Attempts);
        Assert.Equal(request, Outbox.ReadWorkItem(retried).PasswordResetRequest);
        await Outbox.FinishAsync(retried, EmailDeliveryOutcome.Sent, now.AddSeconds(152), CancellationToken.None);
        Assert.Equal("sent", (await ReadStateAsync(retried.MessageId)).State);
    }

    [Fact]
    public async Task Password_reset_request_is_not_queued_while_delivery_is_disabled()
    {
        var disabledOutbox = new SqlServerEmailOutbox(_fixture.ConnectionString, _protection, deliveryEnabled: false);
        await disabledOutbox.EnqueueAsync(new AccountPasswordResetWorkItem("TIMING-QUEUE@EXAMPLE.INVALID", EmailLanguage.English),
            DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Null(await disabledOutbox.ClaimAsync(DateTimeOffset.UtcNow.AddSeconds(1), CancellationToken.None));
    }

    [Fact]
    public async Task Support_notification_uses_the_transactional_outbox_and_canonical_reply_to()
    {
        var settings = new Dictionary<string, string?> { ["PocketVault:Email:DeliveryEnabled"] = "true" };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var smtp = Options.Create(new MonsterAspSmtpOptions
        {
            Host = MonsterAspSmtpOptions.RequiredHost, Port = 587,
            Username = "notifications@pocketvault.pt", Password = "synthetic-only-password",
            From = "notifications@pocketvault.pt", ReplyTo = "support@pocketvault.pt"
        });
        var requestId = Guid.NewGuid();
        var notification = new SupportNotification(configuration, smtp, Outbox, NullLogger<SupportNotification>.Instance);

        await notification.NotifyAsync(requestId, CancellationToken.None);

        var delivery = await Outbox.ClaimAsync(DateTimeOffset.UtcNow.AddSeconds(1), CancellationToken.None);
        Assert.NotNull(delivery);
        var message = Outbox.Read(delivery);
        Assert.Equal("support@pocketvault.pt", message.To);
        Assert.Contains(requestId.ToString("D"), message.TextBody, StringComparison.Ordinal);

        var now = DateTimeOffset.UtcNow;
        await Outbox.FinishAsync(delivery, EmailDeliveryOutcome.Sent, now, CancellationToken.None);
        Assert.True(await notification.ConfirmAsync(requestId, "visitor@example.invalid", "en", CancellationToken.None));
        Assert.True(await notification.ConfirmAsync(requestId, "visitor@example.invalid", "en", CancellationToken.None));
        var receiptDelivery = await Outbox.ClaimAsync(now.AddMinutes(1), CancellationToken.None);
        Assert.NotNull(receiptDelivery);
        var receipt = Outbox.Read(receiptDelivery);
        Assert.Equal("visitor@example.invalid", receipt.To);
        Assert.Equal("We received your PocketVault support request", receipt.Subject);
        Assert.Contains(requestId.ToString("D"), receipt.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("/admin", receipt.HtmlBody);
        await Outbox.FinishAsync(receiptDelivery, EmailDeliveryOutcome.Sent, now.AddMinutes(1), CancellationToken.None);
        Assert.Null(await Outbox.ClaimAsync(now.AddMinutes(2), CancellationToken.None));
    }

    [Fact]
    public async Task Support_notification_does_not_enqueue_when_delivery_is_disabled()
    {
        var settings = new Dictionary<string, string?> { ["PocketVault:Email:DeliveryEnabled"] = "false" };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var smtp = Options.Create(new MonsterAspSmtpOptions
        {
            Host = MonsterAspSmtpOptions.RequiredHost, Port = 587,
            Username = "notifications@pocketvault.pt", Password = "synthetic-only-password",
            From = "notifications@pocketvault.pt", ReplyTo = "support@pocketvault.pt"
        });
        var notification = new SupportNotification(configuration, smtp, Outbox, NullLogger<SupportNotification>.Instance);

        await notification.NotifyAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.False(await notification.ConfirmAsync(Guid.NewGuid(), "visitor@example.invalid", "pt-PT", CancellationToken.None));

        Assert.Null(await Outbox.ClaimAsync(DateTimeOffset.UtcNow.AddSeconds(1), CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_workers_claim_each_message_once_with_read_committed_snapshot_enabled()
    {
        await _fixture.EnableReadCommittedSnapshotForOwnedDatabaseAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var option = connection.CreateCommand())
        {
            option.CommandText = "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name=DB_NAME();";
            Assert.Equal(1, Convert.ToInt32(await option.ExecuteScalarAsync()));
        }
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        var claims = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Outbox.ClaimAsync(now, CancellationToken.None)));
        var delivery = Assert.Single(claims, c => c is not null);
        Assert.NotNull(delivery);
        Assert.Equal(1, delivery.Attempts);
        Assert.Equal(1, (await ReadStateAsync(delivery.MessageId)).Attempts);
    }

    [Fact]
    public async Task Retry_backoff_is_bounded_and_exhaustion_removes_the_payload()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var delivery = await Outbox.ClaimAsync(now, CancellationToken.None);
            Assert.NotNull(delivery);
            Assert.Equal(attempt, delivery.Attempts);
            await Outbox.FinishAsync(delivery, EmailDeliveryOutcome.Retryable, now, CancellationToken.None);
            var state = await ReadStateAsync(delivery.MessageId);
            if (attempt == 4)
            {
                Assert.Equal("failed", state.State);
                Assert.Equal("exhausted", state.Failure);
                Assert.False(state.HasPayload);
                Assert.Null(await Outbox.ClaimAsync(now.AddHours(1), CancellationToken.None));
            }
            else
            {
                var delay = TimeSpan.FromSeconds(30 * Math.Pow(2, attempt - 1));
                Assert.Equal("pending", state.State);
                Assert.True(state.HasPayload);
                Assert.Equal(now + delay, state.NextAttempt);
                Assert.Null(await Outbox.ClaimAsync(now + delay - TimeSpan.FromMilliseconds(1), CancellationToken.None));
                now += delay;
            }
        }
    }

    [Theory]
    [InlineData(EmailDeliveryOutcome.Sent, "sent", "accepted")]
    [InlineData(EmailDeliveryOutcome.Permanent, "failed", "permanent")]
    [InlineData(EmailDeliveryOutcome.Ambiguous, "failed", "ambiguous")]
    public async Task Terminal_outcomes_remove_sensitive_payload(EmailDeliveryOutcome outcome, string expectedState, string expectedReason)
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        var delivery = await Outbox.ClaimAsync(now, CancellationToken.None);
        Assert.NotNull(delivery);
        await Outbox.FinishAsync(delivery, outcome, now, CancellationToken.None);
        var state = await ReadStateAsync(delivery.MessageId);
        Assert.Equal(expectedState, state.State);
        Assert.Equal(expectedReason, state.Failure);
        Assert.False(state.HasPayload);
        Assert.Null(await Outbox.ClaimAsync(now.AddMinutes(3), CancellationToken.None));
    }

    [Fact]
    public async Task Recycle_marks_an_abandoned_lease_ambiguous_and_does_not_redeliver_it()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        var abandoned = await Outbox.ClaimAsync(now, CancellationToken.None);
        Assert.NotNull(abandoned);
        var restarted = new SqlServerEmailOutbox(_fixture.ConnectionString, _protection);
        Assert.Null(await restarted.ClaimAsync(now.AddSeconds(119), CancellationToken.None));
        Assert.Null(await restarted.ClaimAsync(now.AddSeconds(121), CancellationToken.None));
        var state = await ReadStateAsync(abandoned.MessageId);
        Assert.Equal("failed", state.State);
        Assert.Equal("ambiguous", state.Failure);
        Assert.False(state.HasPayload);
        await Outbox.FinishAsync(abandoned, EmailDeliveryOutcome.Sent, now.AddSeconds(122), CancellationToken.None);
        Assert.Equal("ambiguous", (await ReadStateAsync(abandoned.MessageId)).Failure);
    }

    [Fact]
    public async Task Expired_pending_payload_is_removed_and_terminal_metadata_is_retained_for_seven_days()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        await ExecuteAsync("UPDATE dbo.transactional_email_outbox SET created_utc=DATEADD(day,-2,@now),expires_utc=DATEADD(day,-1,@now),next_attempt_utc=DATEADD(day,-2,@now);", now);
        Assert.Null(await Outbox.ClaimAsync(now, CancellationToken.None));
        var state = await ReadOnlyStateAsync();
        Assert.Equal("failed", state.State);
        Assert.Equal("expired", state.Failure);
        Assert.False(state.HasPayload);
        Assert.Null(await Outbox.ClaimAsync(now.AddDays(7), CancellationToken.None));
        Assert.Equal(1, await CountAsync());
        Assert.Null(await Outbox.ClaimAsync(now.AddDays(7).AddSeconds(1), CancellationToken.None));
        Assert.Equal(0, await CountAsync());
    }

    [Fact]
    public async Task Global_dispatch_spacing_survives_worker_recreation()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        var first = await Outbox.ClaimAsync(now, CancellationToken.None);
        Assert.NotNull(first);
        await Outbox.FinishAsync(first, EmailDeliveryOutcome.Sent, now, CancellationToken.None);
        var restarted = new SqlServerEmailOutbox(_fixture.ConnectionString, _protection);
        Assert.Null(await restarted.ClaimAsync(now.AddSeconds(14), CancellationToken.None));
        var second = await restarted.ClaimAsync(now.AddSeconds(15), CancellationToken.None);
        Assert.NotNull(second);
        Assert.NotEqual(first.MessageId, second.MessageId);
    }

    [Fact]
    public async Task Maintenance_cleans_expired_payload_without_claiming_valid_messages()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        await ExecuteAsync("UPDATE TOP(1) dbo.transactional_email_outbox SET created_utc=DATEADD(day,-2,@now),expires_utc=DATEADD(day,-1,@now),next_attempt_utc=DATEADD(day,-2,@now);", now);
        await Outbox.MaintainAsync(now, CancellationToken.None);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE state='pending' AND attempts=0 AND lease_id IS NULL AND payload IS NOT NULL;";
        Assert.Equal(2, Convert.ToInt32(await command.ExecuteScalarAsync()));
        command.CommandText = "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE state='failed' AND failure_code='expired' AND payload IS NULL;";
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
        await Outbox.MaintainAsync(now.AddDays(7).AddSeconds(1), CancellationToken.None);
        Assert.Equal(2, await CountAsync());
    }

    [Fact]
    public async Task Email_token_cleanup_retains_live_and_recent_tokens_then_is_idempotent()
    {
        var now = DateTimeOffset.UtcNow;
        var account = await CreateTokenAccountAsync("retention@example.invalid");
        var recentExpired = RandomNumberGenerator.GetBytes(32);
        var recentConsumed = RandomNumberGenerator.GetBytes(32);
        var oldExpired = RandomNumberGenerator.GetBytes(32);
        var oldConsumed = RandomNumberGenerator.GetBytes(32);
        var live = RandomNumberGenerator.GetBytes(32);
        try
        {
            await InsertTokenAsync(account, "RETENTION@EXAMPLE.INVALID", recentExpired, now.AddDays(-1), null, now.AddDays(-1).AddMinutes(-20));
            await InsertTokenAsync(account, "RETENTION@EXAMPLE.INVALID", recentConsumed, now.AddDays(-1).AddMinutes(-5), now.AddDays(-1).AddMinutes(-10), now.AddDays(-1).AddMinutes(-20));
            await InsertTokenAsync(account, "RETENTION@EXAMPLE.INVALID", oldExpired, now.AddDays(-8), null, now.AddDays(-8).AddMinutes(-20));
            await InsertTokenAsync(account, "RETENTION@EXAMPLE.INVALID", oldConsumed, now.AddDays(-8), now.AddDays(-8).AddMinutes(-10), now.AddDays(-8).AddMinutes(-20));
            await InsertTokenAsync(account, "RETENTION@EXAMPLE.INVALID", live, now.AddMinutes(20), null, now);

            await Outbox.MaintainAsync(now, CancellationToken.None);
            Assert.Equal(new[] { 1, 1, 0, 0, 1 }, await Task.WhenAll(
                TokenExistsAsync(recentExpired), TokenExistsAsync(recentConsumed), TokenExistsAsync(oldExpired),
                TokenExistsAsync(oldConsumed), TokenExistsAsync(live)));
            await Outbox.MaintainAsync(now, CancellationToken.None);
            Assert.Equal(3, await CountTokensAsync(account));
            await Outbox.MaintainAsync(now.AddDays(8).AddSeconds(1), CancellationToken.None);
            Assert.Equal(0, await CountTokensAsync(account));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recentExpired);
            CryptographicOperations.ZeroMemory(recentConsumed);
            CryptographicOperations.ZeroMemory(oldExpired);
            CryptographicOperations.ZeroMemory(oldConsumed);
            CryptographicOperations.ZeroMemory(live);
        }
    }

    [Fact]
    public async Task Concurrent_email_confirmation_and_cleanup_preserve_the_confirmation_and_durable_proof()
    {
        var now = DateTimeOffset.UtcNow;
        const string email = "confirm-race@example.invalid";
        var account = await CreateTokenAccountAsync(email);
        var random = RandomNumberGenerator.GetBytes(32);
        var tokenHash = SHA256.HashData(random);
        CryptographicOperations.ZeroMemory(random);
        try
        {
            await InsertTokenAsync(account, "CONFIRM-RACE@EXAMPLE.INVALID", tokenHash, now.AddMinutes(15), null, now);
            var store = new SqlServerAuthStore(_fixture.ConnectionString, Outbox);
            var confirmation = store.ApplyEmailTokenAsync(tokenHash, "verify", null, null, now, CancellationToken.None);
            var cleanup = Outbox.MaintainAsync(now, CancellationToken.None);
            await Task.WhenAll(confirmation, cleanup);

            Assert.True(await confirmation);
            Assert.Equal(1, await CountSqlAsync("SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account AND email_normalized=N'CONFIRM-RACE@EXAMPLE.INVALID';", account));
            Assert.Equal(1, await CountSqlAsync("SELECT COUNT(*) FROM account_email_tokens WHERE token_hash=@hash AND consumed_utc IS NOT NULL;", account, tokenHash));
        }
        finally { CryptographicOperations.ZeroMemory(tokenHash); }
    }

    [Fact]
    public async Task Cleanup_failure_rolls_back_token_and_outbox_maintenance_without_touching_email_proof()
    {
        var now = DateTimeOffset.UtcNow;
        var account = await CreateTokenAccountAsync("cleanup-fault@example.invalid", verified: true);
        var tokenHash = RandomNumberGenerator.GetBytes(32);
        try
        {
            await InsertTokenAsync(account, "CLEANUP-FAULT@EXAMPLE.INVALID", tokenHash, now.AddDays(-8), null, now.AddDays(-8).AddMinutes(-20));
            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,N'CLEANUP-FAULT@EXAMPLE.INVALID',@event,'verify',@now);";
                command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account;
                command.Parameters.Add("@event", System.Data.SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
                command.Parameters.Add("@now", System.Data.SqlDbType.DateTimeOffset).Value = now.AddDays(-10);
                await command.ExecuteNonQueryAsync();
            }
            await Outbox.EnqueueAsync(Message, CancellationToken.None);
            await ExecuteAsync("UPDATE dbo.transactional_email_outbox SET created_utc=DATEADD(day,-9,@now),expires_utc=DATEADD(day,-8,@now),next_attempt_utc=DATEADD(day,-9,@now);", now);
            await ExecuteAsync("CREATE TRIGGER dbo.pv_test_fail_email_token_cleanup ON dbo.account_email_tokens AFTER DELETE AS BEGIN ;THROW 51099, 'synthetic cleanup failure', 1; END;");

            try
            {
                await Assert.ThrowsAsync<SqlException>(() => Outbox.MaintainAsync(now, CancellationToken.None));
                Assert.Equal(1, await CountSqlAsync("SELECT COUNT(*) FROM account_email_tokens WHERE token_hash=@hash;", account, tokenHash));
                Assert.Equal("pending", (await ReadStateAsync(null)).State);
                Assert.Equal(1, await CountSqlAsync("SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account;", account));
            }
            finally { await ExecuteAsync("DROP TRIGGER IF EXISTS dbo.pv_test_fail_email_token_cleanup;"); }

            await Outbox.MaintainAsync(now, CancellationToken.None);
            Assert.Equal(0, await CountSqlAsync("SELECT COUNT(*) FROM account_email_tokens WHERE token_hash=@hash;", account, tokenHash));
            Assert.Equal("failed", (await ReadStateAsync(null)).State);
            Assert.Equal(1, await CountSqlAsync("SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account;", account));
        }
        finally { CryptographicOperations.ZeroMemory(tokenHash); }
    }

    [Fact]
    public async Task A_full_backlog_rejects_security_enqueue_and_rolls_back_account_token_issuance()
    {
        await Outbox.EnqueueAsync(Message, CancellationToken.None);
        await ExecuteAsync("""
            ;WITH digits(n) AS(SELECT n FROM(VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) d(n))
            INSERT INTO dbo.transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc)
            SELECT TOP(999) NEWID(),NULL,source.payload,'pending',0,source.created_utc,source.expires_utc,source.next_attempt_utc
            FROM digits a CROSS JOIN digits b CROSS JOIN digits c CROSS JOIN dbo.transactional_email_outbox source;
            """);
        Assert.Equal(1000, await CountAsync());
        // EF: a capacidade é recusada em código (após o application lock) com InvalidOperationException; no ADO era um THROW SQL.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Outbox.EnqueueAsync(Message, CancellationToken.None));
        // O pedido anónimo de reposição é descartado em silêncio (EmailOutboxQuotaTests cobre as quotas); não lança.
        await Outbox.EnqueueAsync(new AccountPasswordResetWorkItem("RESET-CAPACITY@EXAMPLE.INVALID", EmailLanguage.PortuguesePortugal),
            DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(1000, await CountAsync());
        var account = Guid.NewGuid();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account,N'Synthetic capacity account',1,N'CAPACITY@EXAMPLE.INVALID',N'synthetic-hash'); INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,N'CAPACITY@EXAMPLE.INVALID',NEWID(),'verify',SYSDATETIMEOFFSET());";
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        await command.ExecuteNonQueryAsync();
        var now = DateTimeOffset.UtcNow;
        var store = new SqlServerAuthStore(_fixture.ConnectionString, Outbox);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreateTokenAsync(account, "reset", null,
            SHA256.HashData("synthetic-capacity-token"u8), now, now.AddMinutes(30), CancellationToken.None,
            Message, expectedEmail: "CAPACITY@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-hash"));
        command.CommandText = "SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account;";
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync()));
        Assert.Equal(1000, await CountAsync());
    }

    [Fact]
    public async Task An_insert_failure_rolls_back_the_enqueued_message()
    {
        await ExecuteAsync("CREATE TRIGGER dbo.pv_test_fail_email_enqueue ON dbo.transactional_email_outbox AFTER INSERT AS BEGIN ;THROW 51099, 'synthetic enqueue fault', 1; END;");
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => Outbox.EnqueueAsync(Message, CancellationToken.None));
            Assert.Equal(0, await CountAsync());
        }
        finally { await ExecuteAsync("DROP TRIGGER IF EXISTS dbo.pv_test_fail_email_enqueue;"); }
    }

    private async Task<int> CountAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.transactional_email_outbox;";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<byte[]> ReadPendingPayloadAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TOP(1) payload FROM dbo.transactional_email_outbox WHERE state='pending' ORDER BY created_utc,message_id;";
        return Assert.IsType<byte[]>(await command.ExecuteScalarAsync());
    }

    private async Task<Guid> CreateTokenAccountAsync(string email, bool verified = false)
    {
        var account = Guid.NewGuid();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified) VALUES(@account,N'Synthetic email retention account',1,@email,N'synthetic-retention-password-hash',@verified);";
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        command.Parameters.Add("@email", System.Data.SqlDbType.NVarChar, 320).Value = email.ToUpperInvariant();
        command.Parameters.Add("@verified", System.Data.SqlDbType.Bit).Value = verified;
        await command.ExecuteNonQueryAsync();
        return account;
    }

    private async Task InsertTokenAsync(Guid account, string email, byte[] hash, DateTimeOffset expires, DateTimeOffset? consumed, DateTimeOffset created)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO account_email_tokens(token_hash,account_id,purpose,email_at_issue,target_email,created_utc,expires_utc,consumed_utc) VALUES(@hash,@account,'verify',@email,NULL,@created,@expires,@consumed);";
        command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = hash;
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        command.Parameters.Add("@email", System.Data.SqlDbType.NVarChar, 320).Value = email;
        command.Parameters.Add("@created", System.Data.SqlDbType.DateTimeOffset).Value = created;
        command.Parameters.Add("@expires", System.Data.SqlDbType.DateTimeOffset).Value = expires;
        command.Parameters.Add("@consumed", System.Data.SqlDbType.DateTimeOffset).Value = (object?)consumed ?? DBNull.Value;
        await command.ExecuteNonQueryAsync();
    }

    private Task<int> TokenExistsAsync(byte[] hash) => CountSqlAsync("SELECT COUNT(*) FROM account_email_tokens WHERE token_hash=@hash;", Guid.Empty, hash);

    private Task<int> CountTokensAsync(Guid account) => CountSqlAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account;", account);

    private async Task<int> CountSqlAsync(string sql, Guid account, byte[]? hash = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("@account", StringComparison.Ordinal)) command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = account;
        if (hash is not null) command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = hash;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private Task<StoredState> ReadOnlyStateAsync() => ReadStateAsync(null);

    private async Task<StoredState> ReadStateAsync(Guid? messageId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT state,attempts,IIF(payload IS NULL,0,1),failure_code,next_attempt_utc FROM dbo.transactional_email_outbox WHERE @id IS NULL OR message_id=@id;";
        command.Parameters.Add("@id", System.Data.SqlDbType.UniqueIdentifier).Value = (object?)messageId ?? DBNull.Value;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return new(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2) == 1, reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetDateTimeOffset(4));
    }

    private async Task ExecuteAsync(string sql, DateTimeOffset? now = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (now.HasValue) command.Parameters.Add("@now", System.Data.SqlDbType.DateTimeOffset).Value = now.Value;
        await command.ExecuteNonQueryAsync();
    }

    private sealed record StoredState(string State, int Attempts, bool HasPayload, string? Failure, DateTimeOffset NextAttempt);
}
