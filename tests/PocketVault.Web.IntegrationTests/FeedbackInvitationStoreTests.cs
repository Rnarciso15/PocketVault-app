// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.Feedback;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// ADR-0098 em SQL Server descartável: idempotência por token de envio, estado do encaminhamento e o convite único
/// (7 dias depois da prova do email, só contas verificadas, janela, recusa e retenção). Dados sintéticos; o email vai
/// para o outbox e nunca para um SMTP real.
/// </summary>
public sealed class FeedbackInvitationStoreTests : IAsyncLifetime
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    // Relativo ao dia da corrida: o outbox compara a expiração do email com o relógio real, por isso uma data fixa envelhecia (falhava depois de 2026-12-11).
    private static readonly DateTimeOffset Now = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddHours(12), TimeSpan.Zero);
    private const string Origin = "https://pocketvault.pt";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();
    private SqlServerEmailOutbox _outbox = null!;
    private SqlServerFeedbackInvitationStore _invitations = null!;
    private SqlServerFeedbackStore _store = null!;
    private readonly FeedbackInvitationOptions _settings = new() { Enabled = true, EligibleSince = Now.AddDays(-60), BatchSize = 20 };

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
        _outbox = new(_fixture.ConnectionString, _protection);
        _invitations = new(_fixture.ConnectionString, _outbox);
        _store = new(provider);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    // ---- armazenamento: idempotência e estado do encaminhamento ----

    private static NewFeedbackEntry Entry(byte[]? key, string state = "pending") => new(new(Guid.NewGuid(), "feedback", "experience", "new", DateTimeOffset.UtcNow,
        "Synthetic", 4, null, "synthetic@example.invalid", null, false, false, false, new(), null, false, "not-applicable", null, null, null,
        PrivacyNoticeVersion: "feedback-v3", Insecure: "Synthetic insecure", TwoFactor: "partly", TwoFactorWhy: "Synthetic why", Language: "no", LanguageWhy: "Synthetic language", ForwardState: state), null, key, state == "pending");

    [Fact]
    public async Task Same_key_hash_creates_one_row_and_new_columns_round_trip()
    {
        var key = SHA256.HashData(Guid.NewGuid().ToByteArray());
        var first = Entry(key);
        var created = await _store.AddFeedbackAsync(first, Ct);
        var duplicate = await _store.AddFeedbackAsync(Entry(key), Ct);
        Assert.True(created.Created); Assert.False(duplicate.Created);
        Assert.Equal(first.Entry.Id, duplicate.Id); Assert.Equal("pending", duplicate.ForwardState);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM feedback_submissions"));
        var stored = await _store.FindAsync(first.Entry.Id, Ct);
        Assert.Equal(("Synthetic insecure", "partly", "Synthetic why", "no", "Synthetic language", "feedback-v3", "pending"), (stored!.Insecure, stored.TwoFactor, stored.TwoFactorWhy, stored.Language, stored.LanguageWhy, stored.PrivacyNoticeVersion, stored.ForwardState));
        await _store.MarkForwardedAsync(first.Entry.Id, Ct);
        await _store.MarkForwardedAsync(first.Entry.Id, Ct); // idempotente
        Assert.Equal("queued", (await _store.AddFeedbackAsync(Entry(key), Ct)).ForwardState);
    }

    [Fact]
    public async Task Parallel_submissions_with_the_same_key_leave_exactly_one_row()
    {
        var key = SHA256.HashData(Guid.NewGuid().ToByteArray());
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _store.AddFeedbackAsync(Entry(key), Ct)));
        Assert.Equal(1, outcomes.Count(o => o.Created));
        Assert.Single(outcomes.Select(o => o.Id).Distinct());
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM feedback_submissions"));
    }

    [Fact]
    public async Task The_outbox_enqueues_a_forwarding_key_at_most_once_even_in_parallel()
    {
        var key = Guid.NewGuid();
        var message = FeedbackEmailTemplates.Forward("support@example.invalid", Entry(null).Entry);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _outbox.EnqueueAsync(message, key, Ct)));
        await _outbox.EnqueueAsync(message, key, Ct);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox"));
        await _outbox.EnqueueAsync(message, Guid.NewGuid(), Ct);
        Assert.Equal(2, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox"));
    }

    [Fact]
    public async Task The_schema_rejects_out_of_range_answers_and_forwarding_states()
    {
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("INSERT INTO feedback_submissions(id,kind,category,status,created_utc,comment,consent_publish,consent_name,published,used_support,value_context,privacy_notice_version,answer_twofactor,forward_state) VALUES(NEWID(),'feedback','experience','new',SYSDATETIMEOFFSET(),N'x',0,0,0,0,'not-applicable','feedback-v3','maybe','none')"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("INSERT INTO feedback_submissions(id,kind,category,status,created_utc,comment,consent_publish,consent_name,published,used_support,value_context,privacy_notice_version,answer_language,forward_state) VALUES(NEWID(),'feedback','experience','new',SYSDATETIMEOFFSET(),N'x',0,0,0,0,'not-applicable','feedback-v3','maybe','none')"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("INSERT INTO feedback_submissions(id,kind,category,status,created_utc,comment,consent_publish,consent_name,published,used_support,value_context,privacy_notice_version,forward_state) VALUES(NEWID(),'feedback','experience','new',SYSDATETIMEOFFSET(),N'x',0,0,0,0,'not-applicable','feedback-v3','sent')"));
    }

    // ---- convite único ----

    private async Task<Guid> Account(string email, TimeSpan verifiedAgo, bool verified = true, bool deleted = false)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync("INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified,deleted_utc) VALUES(@id,N'Synthetic',@status,@email,N'synthetic-hash',@verified,@deleted);"
            + "INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@id,@email,NEWID(),'verify',@confirmed);",
            ("@id", id), ("@email", email.ToUpperInvariant()), ("@verified", verified), ("@status", deleted ? 2 : 1), ("@deleted", deleted ? Now : DBNull.Value), ("@confirmed", Now - verifiedAgo));
        return id;
    }

    private async Task<List<TransactionalEmail>> DrainAsync()
    {
        var messages = new List<TransactionalEmail>();
        await ExecuteAsync("UPDATE transactional_email_outbox SET next_attempt_utc=SYSDATETIMEOFFSET()");
        while (await _outbox.ClaimAsync(DateTimeOffset.UtcNow, Ct) is { } delivery)
        {
            messages.Add(_outbox.Read(delivery));
            await _outbox.FinishAsync(delivery, EmailDeliveryOutcome.Sent, DateTimeOffset.UtcNow, Ct);
            // O despachante espaça entregas pela lease; o teste só quer ler o conteúdo de todas.
            await ExecuteAsync("UPDATE transactional_email_outbox SET lease_until_utc=NULL");
        }
        return messages;
    }

    [Fact]
    public async Task Only_verified_active_accounts_inside_the_window_are_invited_once_seven_days_after_verification()
    {
        var due = await Account("due@example.invalid", TimeSpan.FromDays(8));
        await Account("recent@example.invalid", TimeSpan.FromDays(6) + TimeSpan.FromHours(23));
        await Account("unverified@example.invalid", TimeSpan.FromDays(8), verified: false);
        await Account("deleted@example.invalid", TimeSpan.FromDays(8), deleted: true);
        await Account("too-old@example.invalid", TimeSpan.FromDays(61));
        var queued = await _invitations.InviteDueAsync(Now, _settings, Origin, Ct);
        Assert.Equal(1, queued);
        var email = Assert.Single(await DrainAsync());
        Assert.Equal("DUE@EXAMPLE.INVALID", email.To);
        Assert.Contains("https://pocketvault.pt/feedback/#recusar=", email.TextBody);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM feedback_invitations"));
        Assert.Equal(due, await ScalarGuidAsync("SELECT account_id FROM feedback_invitations"));
        // O token em claro só existe no email: a base guarda apenas o hash.
        var token = email.TextBody.Split("#recusar=")[1][..64];
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Convert.FromHexString(token))), Convert.ToHexString((byte[])(await ScalarObjectAsync("SELECT token_hash FROM feedback_invitations"))!));
    }

    [Fact]
    public async Task Running_again_or_in_parallel_never_sends_a_second_invitation_and_there_are_no_reminders()
    {
        await Account("once@example.invalid", TimeSpan.FromDays(8));
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _invitations.InviteDueAsync(Now, _settings, Origin, Ct)));
        Assert.Equal(1, results.Sum());
        Assert.Equal(0, await _invitations.InviteDueAsync(Now.AddDays(10), _settings, Origin, Ct));
        Assert.Equal(0, await _invitations.InviteDueAsync(Now.AddDays(30), _settings, Origin, Ct));
        Assert.Single(await DrainAsync());
    }

    [Fact]
    public async Task Accounts_verified_before_the_eligibility_date_are_never_invited()
    {
        await Account("legacy@example.invalid", TimeSpan.FromDays(20));
        var settings = new FeedbackInvitationOptions { Enabled = true, EligibleSince = Now.AddDays(-10), BatchSize = 20 };
        Assert.Equal(0, await _invitations.InviteDueAsync(Now, settings, Origin, Ct));
        Assert.Empty(await DrainAsync());
    }

    [Fact]
    public async Task Decline_is_single_use_only_marks_the_matching_invitation_and_unknown_tokens_do_nothing()
    {
        await Account("decline@example.invalid", TimeSpan.FromDays(8));
        await Account("keeps@example.invalid", TimeSpan.FromDays(9));
        await _invitations.InviteDueAsync(Now, _settings, Origin, Ct);
        var emails = await DrainAsync();
        var token = emails.Single(e => e.To.StartsWith("DECLINE", StringComparison.Ordinal)).TextBody.Split("#recusar=")[1][..64];
        Assert.False(await _invitations.DeclineAsync(new string('0', 64), Ct));
        Assert.False(await _invitations.DeclineAsync("not-hex", Ct));
        Assert.True(await _invitations.DeclineAsync(token, Ct));
        Assert.False(await _invitations.DeclineAsync(token, Ct)); // uso único
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM feedback_invitations WHERE state='declined' AND declined_utc IS NOT NULL"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM feedback_invitations WHERE state='queued'"));
        Assert.Equal(0, await _invitations.InviteDueAsync(Now.AddDays(1), _settings, Origin, Ct)); // recusado não é reconvidado
    }

    [Fact]
    public async Task A_full_outbox_leaves_the_account_eligible_for_the_next_cycle_without_losing_or_duplicating_the_invitation()
    {
        await Account("later@example.invalid", TimeSpan.FromDays(8));
        await _outbox.EnqueueAsync(new TransactionalEmail("filler@example.invalid", "Synthetic", "x", "<p>x</p>"), Ct);
        await ExecuteAsync("""
            ;WITH n AS(SELECT TOP(999) ROW_NUMBER() OVER(ORDER BY(SELECT NULL)) r FROM sys.all_objects a CROSS JOIN sys.all_objects b),
            source AS(SELECT TOP(1) payload,created_utc,expires_utc,next_attempt_utc FROM dbo.transactional_email_outbox ORDER BY created_utc)
            INSERT INTO dbo.transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc,failure_code)
            SELECT NEWID(),NULL,source.payload,'pending',0,source.created_utc,source.expires_utc,source.next_attempt_utc,NULL FROM n CROSS JOIN source;
            """);
        Assert.Equal(0, await _invitations.InviteDueAsync(Now, _settings, Origin, Ct));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM feedback_invitations")); // nada gravado: continua elegível
        await ExecuteAsync("DELETE FROM transactional_email_outbox");
        Assert.Equal(1, await _invitations.InviteDueAsync(Now, _settings, Origin, Ct));
        Assert.Single(await DrainAsync());
    }

    [Fact]
    public async Task Retention_removes_invitation_rows_older_than_the_cutoff_in_bounded_batches()
    {
        await Account("old@example.invalid", TimeSpan.FromDays(8));
        await _invitations.InviteDueAsync(Now, _settings, Origin, Ct);
        Assert.Equal(0, await _invitations.PurgeAsync(Now.AddDays(-365), Ct));
        Assert.Equal(1, await _invitations.PurgeAsync(Now.AddDays(366), Ct));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM feedback_invitations"));
    }

    // ---- ajudantes ----

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_fixture.ConnectionString); await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }
    private async Task<object?> ScalarObjectAsync(string sql)
    {
        await using var connection = new SqlConnection(_fixture.ConnectionString); await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }
    private async Task<int> ScalarAsync(string sql) => Convert.ToInt32(await ScalarObjectAsync(sql), System.Globalization.CultureInfo.InvariantCulture);
    private async Task<Guid> ScalarGuidAsync(string sql) => (Guid)(await ScalarObjectAsync(sql))!;
    private async Task<string> ScalarStringAsync(string sql) => (string)(await ScalarObjectAsync(sql))!;
}
