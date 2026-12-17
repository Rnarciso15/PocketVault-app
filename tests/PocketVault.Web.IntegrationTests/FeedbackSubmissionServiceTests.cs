// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MimeKit;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Serviço, token de envio, modelos de email e opções do feedback (ADR-0098) com dados sintéticos e transporte falso:
/// nenhum destes testes envia email real.
/// </summary>
public sealed class FeedbackSubmissionServiceTests
{
    private const string Recipient = "support@example.invalid";
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-11-24T10:00:00Z");

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class MemoryStore : IFeedbackStore
    {
        internal List<FeedbackEntry> Entries { get; } = [];
        private readonly Dictionary<string, Guid> _keys = [];
        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) { Entries.Add(entry.Entry); return Task.CompletedTask; }
        public Task<FeedbackAddOutcome> AddFeedbackAsync(NewFeedbackEntry item, CancellationToken ct)
        {
            var key = Convert.ToHexString(item.SubmissionKeyHash!);
            if (_keys.TryGetValue(key, out var id)) return Task.FromResult(new FeedbackAddOutcome(false, id, Entries.Single(e => e.Id == id).ForwardState));
            Entries.Add(item.Entry); _keys[key] = item.Entry.Id;
            return Task.FromResult(new FeedbackAddOutcome(true, item.Entry.Id, item.Entry.ForwardState));
        }
        internal int MarkFailures { get; set; }
        public Task MarkForwardedAsync(Guid id, CancellationToken ct)
        {
            if (MarkFailures > 0) { MarkFailures--; throw new InvalidOperationException("synthetic"); }
            var i = Entries.FindIndex(e => e.Id == id); Entries[i] = Entries[i] with { ForwardState = "queued" }; return Task.CompletedTask;
        }
        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(Entries.FirstOrDefault(e => e.Id == id));
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Forwarder(bool enabled) : IFeedbackForwarder
    {
        internal bool Failing { get; set; }
        internal List<TransactionalEmail> Sent { get; } = [];
        internal List<Guid> Keys { get; } = [];
        public bool Enabled => enabled;
        // Como o outbox real: a mesma chave de idempotência nunca enfileira uma segunda cópia.
        public Task EnqueueAsync(FeedbackEntry entry, Guid idempotencyKey, CancellationToken ct)
        {
            if (Failing) throw new InvalidOperationException("synthetic");
            Keys.Add(idempotencyKey);
            if (Sent.Count < Keys.Distinct().Count()) Sent.Add(FeedbackEmailTemplates.Forward(Recipient, entry));
            return Task.CompletedTask;
        }
    }

    private sealed class Notification : ISupportNotification { public Task NotifyAsync(Guid requestId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(Guid requestId, string email, string? locale, CancellationToken ct) => Task.FromResult(false); }

    private static (FeedbackService Service, MemoryStore Store, Forwarder Forwarder, Clock Clock, FeedbackSubmissionTokens Tokens) Create(bool forwarding = true, int minimumSeconds = 3)
    {
        var clock = new Clock(Start); var store = new MemoryStore(); var forwarder = new Forwarder(forwarding);
        var tokens = new FeedbackSubmissionTokens(new EphemeralDataProtectionProvider(), clock);
        var options = Options.Create(new FeedbackOptions { MinimumFillSeconds = minimumSeconds, TokenLifetimeMinutes = 120 });
        return (new FeedbackService(store, new Notification(), clock, forwarder, tokens, options), store, forwarder, clock, tokens);
    }

    private static FeedbackRequest Body(string token) => new("experience", "Synthetic comment", 5, Insecure: "Synthetic", TwoFactor: "yes", TwoFactorWhy: "Synthetic", Language: "no", LanguageWhy: "Synthetic", SubmissionToken: token);

    [Fact]
    public async Task Submission_before_the_minimum_fill_time_is_rejected_and_nothing_is_stored()
    {
        var (service, store, _, clock, tokens) = Create();
        var token = tokens.Issue();
        clock.Now = Start.AddSeconds(2);
        var failure = await Assert.ThrowsAsync<FeedbackValidationException>(() => service.SubmitAsync(Body(token), default));
        Assert.Equal("submitted-too-fast", failure.Errors["submissionToken"]);
        Assert.Empty(store.Entries);
        clock.Now = Start.AddSeconds(4);
        await service.SubmitAsync(Body(token), default);
        Assert.Single(store.Entries);
    }

    [Fact]
    public async Task Tokens_expire_and_tampered_or_foreign_tokens_are_rejected()
    {
        var (service, store, _, clock, tokens) = Create();
        var token = tokens.Issue();
        clock.Now = Start.AddHours(3);
        Assert.Equal("submission-token-expired", (await Assert.ThrowsAsync<FeedbackValidationException>(() => service.SubmitAsync(Body(token), default))).Errors["submissionToken"]);
        clock.Now = Start.AddMinutes(1);
        foreach (var bad in new[] { token[..^2] + "AA", "", "not-a-token", new string('x', 600) })
            Assert.Equal("invalid-submission-token", (await Assert.ThrowsAsync<FeedbackValidationException>(() => service.SubmitAsync(Body(bad), default))).Errors["submissionToken"]);
        var foreign = new FeedbackSubmissionTokens(new EphemeralDataProtectionProvider(), clock).Issue();
        Assert.Null(tokens.Read(foreign));
        Assert.Empty(store.Entries);
    }

    [Fact]
    public async Task Idempotency_by_token_creates_one_row_and_one_email()
    {
        var (service, store, forwarder, clock, tokens) = Create();
        var token = tokens.Issue(); clock.Now = Start.AddMinutes(1);
        var first = await service.SubmitAsync(Body(token), default);
        var second = await service.SubmitAsync(Body(token), default);
        Assert.False(first.Duplicate); Assert.True(second.Duplicate);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("queued", first.Delivery); Assert.Equal("queued", second.Delivery);
        Assert.Single(store.Entries); Assert.Single(forwarder.Sent);
        // Tokens diferentes são envios diferentes.
        var other = tokens.Issue(); clock.Now = Start.AddMinutes(2);
        await service.SubmitAsync(Body(other), default);
        Assert.Equal(2, store.Entries.Count);
    }

    [Fact]
    public async Task A_forwarding_failure_throws_keeps_the_row_pending_and_a_retry_delivers_exactly_once()
    {
        var (service, store, forwarder, clock, tokens) = Create();
        var token = tokens.Issue(); clock.Now = Start.AddMinutes(1);
        forwarder.Failing = true;
        await Assert.ThrowsAsync<FeedbackForwardingException>(() => service.SubmitAsync(Body(token), default));
        Assert.Equal("pending", Assert.Single(store.Entries).ForwardState);
        Assert.Empty(forwarder.Sent);
        forwarder.Failing = false;
        var receipt = await service.SubmitAsync(Body(token), default);
        Assert.Equal("queued", receipt.Delivery); Assert.True(receipt.Duplicate);
        Assert.Single(store.Entries); Assert.Single(forwarder.Sent);
        Assert.Equal("queued", store.Entries[0].ForwardState);
    }

    [Fact]
    public async Task A_failure_after_queueing_then_a_retry_never_queues_a_second_copy_and_uses_one_stable_key()
    {
        var (service, store, forwarder, clock, tokens) = Create();
        var token = tokens.Issue(); clock.Now = Start.AddMinutes(1);
        store.MarkFailures = 1; // a mensagem entra no outbox, mas marcar o estado falha: a linha continua «pending»
        var first = await service.SubmitAsync(Body(token), default);
        Assert.Equal("queued", first.Delivery);
        Assert.Equal("pending", Assert.Single(store.Entries).ForwardState);
        var second = await service.SubmitAsync(Body(token), default);
        Assert.Equal("queued", second.Delivery);
        Assert.Equal(2, forwarder.Keys.Count);
        Assert.Single(forwarder.Keys.Distinct()); // a chave deriva do identificador de envio, não do acaso
        Assert.Single(forwarder.Sent);
        // Outro envio tem outra chave.
        var other = tokens.Issue(); clock.Now = Start.AddMinutes(2);
        await service.SubmitAsync(Body(other), default);
        Assert.Equal(2, forwarder.Keys.Distinct().Count());
    }

    [Fact]
    public async Task Without_forwarding_the_receipt_says_stored_and_no_email_is_prepared()
    {
        var (service, store, forwarder, clock, tokens) = Create(forwarding: false);
        var token = tokens.Issue(); clock.Now = Start.AddMinutes(1);
        var receipt = await service.SubmitAsync(Body(token), default);
        Assert.Equal("stored", receipt.Delivery); Assert.Empty(forwarder.Sent);
        Assert.Equal("none", Assert.Single(store.Entries).ForwardState);
    }

    [Fact]
    public async Task Stored_entry_keeps_the_new_answers_and_the_v3_privacy_notice_version()
    {
        var (service, store, _, clock, tokens) = Create();
        var token = tokens.Issue(); clock.Now = Start.AddMinutes(1);
        await service.SubmitAsync(Body(token) with { TwoFactor = "partly" }, default);
        var entry = Assert.Single(store.Entries);
        Assert.Equal(("Synthetic", "partly", "Synthetic", "no", "Synthetic"), (entry.Insecure, entry.TwoFactor, entry.TwoFactorWhy, entry.Language, entry.LanguageWhy));
        Assert.Equal("feedback-v4", entry.PrivacyNoticeVersion);
    }

    private static FeedbackEntry Entry(string? email, string comment = "Synthetic comment", string? name = null) =>
        new(Guid.NewGuid(), "feedback", "experience", "new", Start, comment, 4, name, email, null, false, false, false, new(), null, false,
            "not-applicable", null, null, null, Insecure: "i", TwoFactor: "yes", TwoFactorWhy: "t", Language: "no", LanguageWhy: "l");

    [Fact]
    public void Forwarded_email_goes_only_to_the_configured_recipient_with_the_user_email_only_in_reply_to()
    {
        var email = FeedbackEmailTemplates.Forward(Recipient, Entry("reader@example.invalid"));
        Assert.Equal(Recipient, email.To);
        Assert.Equal("reader@example.invalid", email.ReplyTo);
        var settings = new MonsterAspSmtpOptions { From = "notifications@example.invalid", Username = "notifications@example.invalid", Password = "synthetic-not-a-secret", Host = MonsterAspSmtpOptions.RequiredHost };
        var mime = MailKitEmailSender.BuildMessage(email, settings);
        Assert.Equal("notifications@example.invalid", Assert.Single(mime.From.Mailboxes).Address);
        Assert.Equal(Recipient, Assert.Single(mime.To.Mailboxes).Address);
        Assert.Equal("reader@example.invalid", Assert.Single(mime.ReplyTo.Mailboxes).Address);
        Assert.Empty(mime.Cc); Assert.Empty(mime.Bcc); Assert.Null(mime.Sender);
    }

    [Theory]
    [InlineData("reader@example.invalid\r\nBcc: attacker@example.invalid")]
    [InlineData("reader@example.invalid\nBcc: attacker@example.invalid")]
    [InlineData("a@example.invalid, b@example.invalid")]
    [InlineData("Name <reader@example.invalid>")]
    [InlineData("reader@example.invalid>")]
    [InlineData(" reader@example.invalid")]
    public void An_unsafe_user_email_never_becomes_a_header(string unsafeAddress)
    {
        Assert.False(FeedbackAddress.IsSafeMailbox(unsafeAddress));
        var email = FeedbackEmailTemplates.Forward(Recipient, Entry(unsafeAddress));
        Assert.Null(email.ReplyTo);
        var mime = MailKitEmailSender.BuildMessage(email, new MonsterAspSmtpOptions { From = "notifications@example.invalid", Host = MonsterAspSmtpOptions.RequiredHost });
        Assert.Empty(mime.ReplyTo); Assert.Empty(mime.Bcc);
        Assert.DoesNotContain("attacker", string.Join("\n", mime.Headers.Select(h => h.Field + ": " + h.Value)));
    }

    [Fact]
    public void Free_text_never_reaches_the_subject_and_html_is_escaped_while_crlf_stays_in_the_body()
    {
        var hostile = "<script>alert(1)</script>\r\nBcc: attacker@example.invalid\r\nSubject: hijack";
        var email = FeedbackEmailTemplates.Forward(Recipient, Entry("reader@example.invalid", hostile, name: "Mallory\r\nBcc: attacker@example.invalid"));
        Assert.Equal("PocketVault: novo feedback (4/5)", email.Subject);
        Assert.DoesNotContain("<script>", email.HtmlBody);
        Assert.Contains("&lt;script&gt;", email.HtmlBody);
        var mime = MailKitEmailSender.BuildMessage(email, new MonsterAspSmtpOptions { From = "notifications@example.invalid", Host = MonsterAspSmtpOptions.RequiredHost });
        Assert.Empty(mime.Bcc);
        Assert.Equal("PocketVault: novo feedback (4/5)", mime.Subject);
        Assert.DoesNotContain(mime.Headers, h => h.Field.Equals("Bcc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Forwarding_refuses_an_unsafe_configured_recipient()
    {
        foreach (var bad in new[] { "", "a@example.invalid,b@example.invalid", "Support <support@example.invalid>", "support@example.invalid\r\nBcc: x@example.invalid" })
            Assert.Throws<ArgumentException>(() => FeedbackEmailTemplates.Forward(bad, Entry(null)));
    }

    [Fact]
    public void Invitation_email_is_pt_pt_informal_https_only_escaped_and_free_of_secrets()
    {
        var token = new string('a', 64);
        var email = FeedbackEmailTemplates.Invitation("member@example.invalid", "https://pocketvault.pt", token);
        Assert.Equal("member@example.invalid", email.To);
        Assert.Null(email.ReplyTo);
        Assert.Contains("https://pocketvault.pt/feedback/", email.TextBody);
        Assert.Contains("https://pocketvault.pt/feedback/#recusar=" + token, email.TextBody);
        Assert.Contains("href=\"https://pocketvault.pt/feedback/\"", email.HtmlBody);
        Assert.Contains("href=\"https://pocketvault.pt/feedback/#recusar=" + token + "\"", email.HtmlBody);
        Assert.DoesNotContain("http://", email.TextBody + email.HtmlBody);
        // Segunda pessoa do singular (tu), sem senhoria; sem lembretes nem segredos.
        Assert.Contains("confirmaste o teu email", email.TextBody);
        Assert.DoesNotContain("confirmou", email.TextBody);
        Assert.Contains("Enviamos este convite uma única vez", email.TextBody);
        Assert.DoesNotContain("password", email.TextBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<html lang=\"pt-PT\">", email.HtmlBody);
        foreach (var bad in new[] { "http://pocketvault.pt", "https://user:pw@pocketvault.pt", "https://pocketvault.pt/path", "https://pocketvault.pt/?x=1", "javascript:alert(1)" })
            Assert.Throws<ArgumentException>(() => FeedbackEmailTemplates.Invitation("member@example.invalid", bad, token));
        Assert.Throws<ArgumentException>(() => FeedbackEmailTemplates.Invitation("member@example.invalid", "https://pocketvault.pt", "short"));
        Assert.Throws<ArgumentException>(() => FeedbackEmailTemplates.Invitation("a@example.invalid\r\nBcc: b@example.invalid", "https://pocketvault.pt", token));
    }

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(FeedbackOptions options, params (string Key, string? Value)[] configuration) =>
        new FeedbackOptionsValidator(new ConfigurationBuilder().AddInMemoryCollection(configuration.ToDictionary(c => c.Key, c => c.Value)).Build()).Validate(null, options);

    [Fact]
    public void Options_default_to_everything_off_and_validate()
    {
        Assert.True(Validate(new FeedbackOptions()).Succeeded);
    }

    [Fact]
    public void Forwarding_needs_a_plain_recipient_and_enabled_email_delivery()
    {
        Assert.True(Validate(new() { ForwardingEnabled = true, SupportRecipient = Recipient }, ("PocketVault:Email:DeliveryEnabled", "true")).Succeeded);
        Assert.False(Validate(new() { ForwardingEnabled = true, SupportRecipient = Recipient }).Succeeded);
        Assert.False(Validate(new() { ForwardingEnabled = true }, ("PocketVault:Email:DeliveryEnabled", "true")).Succeeded);
        Assert.False(Validate(new() { ForwardingEnabled = true, SupportRecipient = "a@example.invalid,b@example.invalid" }, ("PocketVault:Email:DeliveryEnabled", "true")).Succeeded);
    }

    [Fact]
    public void Invitations_need_eligibility_date_bounded_windows_https_origin_and_enabled_delivery()
    {
        FeedbackOptions Valid() => new() { Invitations = { Enabled = true, EligibleSince = Start } };
        var delivery = ("PocketVault:Email:DeliveryEnabled", (string?)"true");
        Assert.True(Validate(Valid(), delivery).Succeeded);
        Assert.False(Validate(Valid()).Succeeded);
        Assert.False(Validate(new() { Invitations = { Enabled = true } }, delivery).Succeeded);
        var shortWindow = Valid(); shortWindow.Invitations.MaxAgeDays = 7;
        Assert.False(Validate(shortWindow, delivery).Succeeded);
        var farDelay = Valid(); farDelay.Invitations.DelayDays = 90;
        Assert.False(Validate(farDelay, delivery).Succeeded);
        Assert.False(Validate(Valid(), delivery, ("PocketVault:Email:PublicOrigin", "http://pocketvault.pt")).Succeeded);
    }

    [Fact]
    public void Mailbox_validation_rejects_injection_controls_and_non_ascii_but_accepts_plain_addresses()
    {
        foreach (var ok in new[] { "a@example.invalid", "first.last+tag@sub.example.invalid" }) Assert.True(FeedbackAddress.IsSafeMailbox(ok), ok);
        foreach (var bad in new[] { "", null, "a", "@example.invalid", "a@", "a@@example.invalid", "a b@example.invalid", "a@example.invalid\0", "ä@example.invalid", "a@example..invalid", new string('a', 250) + "@example.invalid" })
            Assert.False(FeedbackAddress.IsSafeMailbox(bad), bad);
    }
}
