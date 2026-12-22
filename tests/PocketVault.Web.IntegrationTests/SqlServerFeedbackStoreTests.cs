// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Feedback;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerFeedbackStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerFeedbackStore _store = null!;
    private FeedbackService _service = null!;
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static FeedbackMutation Mutation(string action) => new(Guid.NewGuid(), action, DateTimeOffset.UtcNow);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
        _store = new(provider);
        _service = new(_store, new Notification(), TimeProvider.System, new NoForwarder(), new FeedbackTestTokens(), Microsoft.Extensions.Options.Options.Create(new FeedbackOptions()));
    }
    public Task DisposeAsync() => _fixture.DisposeAsync();

    private static FeedbackEntry SyntheticEntry(DateTimeOffset created, string comment = "Synthetic feedback") =>
        new(Guid.NewGuid(), "feedback", "experience", "new", created, comment, null, null, null, null,
            false, false, false, new(), null, false, "not-applicable", null, null, null);

    [Fact]
    public async Task Empty_statistics_have_no_invented_averages_or_responses()
    {
        var stats = await _store.StatisticsAsync(7, DateTimeOffset.UtcNow, null, null, Ct);
        Assert.Equal(0, stats.TotalSubmissions);
        Assert.Equal(0, stats.TotalFeedback);
        Assert.Equal(0, stats.NumberOfEvaluations);
        Assert.Null(stats.AverageRating);
        Assert.Null(stats.RecommendationIndex);
        Assert.Empty(stats.Dimensions);
        Assert.Empty(stats.FeedbackTrend);
        Assert.Empty(stats.Opportunities);
    }

    [Fact]
    public async Task Filters_use_literal_search_and_stable_server_order_for_tied_timestamps()
    {
        var created = DateTimeOffset.UtcNow.AddDays(-1);
        var entries = new[]
        {
            SyntheticEntry(created, "Synthetic literal_%[test]"),
            SyntheticEntry(created, "Synthetic ordinary text"),
            SyntheticEntry(created, "Synthetic second text") with { Plan = "pro-cloud", Version = "synthetic-v1" }
        };
        foreach (var entry in entries) await _store.AddAsync(new(entry, null), Ct);
        Assert.Single((await _store.ReadAsync(new(Search: "%[test]"), Ct)).Items);
        Assert.Single((await _store.ReadAsync(new(Plan: "pro-cloud", Version: "synthetic-v1"), Ct)).Items);
        Assert.Empty((await _store.ReadAsync(new(To: created), Ct)).Items);
        var expected = entries.OrderBy(x => new System.Data.SqlTypes.SqlGuid(x.Id)).Select(x => x.Id).ToArray();
        var actual = new List<Guid>();
        for (var offset = 0; offset < entries.Length; offset++)
        {
            var page = await _store.ReadAsync(new(From: created, Offset: offset, Limit: 1), Ct);
            Assert.Equal(3, page.Total);
            actual.Add(Assert.Single(page.Items).Id);
        }
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task Failed_audit_rolls_back_the_mutation()
    {
        var entry = SyntheticEntry(DateTimeOffset.UtcNow);
        await _store.AddAsync(new(entry, null), Ct);
        await Assert.ThrowsAsync<FeedbackUnavailableException>(() => _store.SetStatusAsync(entry.Id, "resolved",
            Mutation(null!), Ct));
        Assert.Equal("new", (await _store.FindAsync(entry.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Retention_is_bounded_to_one_thousand_and_respects_the_exclusive_cutoff()
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-1);
        for (var i = 0; i < 1001; i++) await _store.AddAsync(new(SyntheticEntry(cutoff.AddDays(-1)), null), Ct);
        var boundary = SyntheticEntry(cutoff);
        await _store.AddAsync(new(boundary, null), Ct);
        Assert.Equal(1000, await _store.DeleteExpiredAsync(cutoff, Mutation("retention"), Ct));
        Assert.Equal(2, (await _store.ReadAsync(new(), Ct)).Total);
        Assert.Equal(1, await _store.DeleteExpiredAsync(cutoff, Mutation("retention"), Ct));
        Assert.Equal(0, await _store.DeleteExpiredAsync(cutoff, Mutation("retention"), Ct));
        Assert.Equal(boundary.Id, Assert.Single((await _store.ReadAsync(new(), Ct)).Items).Id);
    }

    [Fact]
    public async Task Concurrent_publication_cannot_restore_withdrawn_consent()
    {
        for (var i = 0; i < 8; i++)
        {
            var receipt = await SeedLegacyTestimonialAsync("Synthetic concurrent consent");
            var publication = _store.SetPublishedAsync(receipt.Id, true, Mutation("publish"), Ct);
            var withdrawal = _store.WithdrawAsync(receipt.Id, FeedbackService.HashWithdrawalToken(receipt.WithdrawalToken!)!, Ct);
            await Task.WhenAll(publication, withdrawal);
            Assert.True(await withdrawal);
            var entry = await _store.FindAsync(receipt.Id, Ct);
            Assert.NotNull(entry);
            Assert.False(entry.Published);
            Assert.False(entry.ConsentToPublish);
            Assert.False(entry.ConsentToPublishName);
        }
        Assert.Empty(await _store.ReadTestimonialsAsync(Ct));
    }

    [Fact]
    public async Task Stored_privacy_notice_version_is_returned_instead_of_the_current_default()
    {
        var entry = SyntheticEntry(DateTimeOffset.UtcNow) with { PrivacyNoticeVersion = "synthetic-notice-v2" };
        await _store.AddAsync(new(entry, null), Ct);
        Assert.Equal(entry.PrivacyNoticeVersion, (await _store.FindAsync(entry.Id, Ct))!.PrivacyNoticeVersion);
        Assert.Equal(entry.PrivacyNoticeVersion, Assert.Single((await _store.ReadAsync(new(), Ct)).Items).PrivacyNoticeVersion);
    }

    [Fact]
    public async Task Cancellation_does_not_insert_a_submission()
    {
        var entry = SyntheticEntry(DateTimeOffset.UtcNow);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.AddAsync(new(entry, null), cancelled.Token));
        Assert.Null(await _store.FindAsync(entry.Id, Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.ReadAsync(new(), cancelled.Token));
    }

    [Fact]
    public async Task Missing_or_malformed_withdrawal_hash_never_authorizes_a_withdrawal()
    {
        var entry = SyntheticEntry(DateTimeOffset.UtcNow);
        await _store.AddAsync(new(entry, null), Ct);
        Assert.False(await _store.WithdrawAsync(entry.Id, null!, Ct));
        Assert.False(await _store.WithdrawAsync(entry.Id, [], Ct));
        Assert.False(await _store.WithdrawAsync(entry.Id, new byte[31], Ct));
    }

    [Fact]
    public async Task Private_feedback_cannot_be_published_and_is_server_paginated()
    {
        var first = await Submit(new("problem", "Comentário sintético", Email: "synthetic@example.invalid"));
        await Submit(new("suggestion", "Sugestão sintética"));
        Assert.Null(first.WithdrawalToken);
        Assert.False(await _store.SetPublishedAsync(first.Id, true, Mutation("publish"), Ct));
        Assert.Empty(await _store.ReadTestimonialsAsync(Ct));
        var page = await _store.ReadAsync(new(Kind: "feedback", Limit: 1), Ct);
        Assert.Equal(2, page.Total); Assert.Single(page.Items);
        Assert.Single((await _store.ReadAsync(new(Category: "problem", Search: "sintético"), Ct)).Items);
        Assert.Empty((await _store.ReadAsync(new(Search: "' OR 1=1 --"), Ct)).Items);
    }

    [Fact]
    public async Task Publication_requires_consent_name_is_independent_and_revocation_is_immediate()
    {
        var receipt = await SeedLegacyTestimonialAsync("Comentário de teste", "Synthetic name");
        Assert.NotNull(receipt.WithdrawalToken);
        Assert.Empty(await _store.ReadTestimonialsAsync(Ct));
        Assert.True(await _store.SetPublishedAsync(receipt.Id, true, Mutation("publish"), Ct));
        var published = Assert.Single(await _store.ReadTestimonialsAsync(Ct));
        Assert.Equal("Anonymous", published.Name);
        Assert.False(await _store.WithdrawAsync(receipt.Id, new byte[32], Ct));
        Assert.Single(await _store.ReadTestimonialsAsync(Ct));
        Assert.True(await _store.WithdrawAsync(receipt.Id, FeedbackService.HashWithdrawalToken(receipt.WithdrawalToken)!, Ct));
        Assert.Empty(await _store.ReadTestimonialsAsync(Ct));
        Assert.False(await _store.SetPublishedAsync(receipt.Id, true, Mutation("republish"), Ct));
        Assert.True(await _store.WithdrawAsync(receipt.Id, FeedbackService.HashWithdrawalToken(receipt.WithdrawalToken)!, Ct));
        await using var connection = new SqlConnection(_fixture.ConnectionString); await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT withdrawal_hash FROM feedback_submissions WHERE id=@id", connection);
        command.Parameters.AddWithValue("@id", receipt.Id);
        Assert.Equal(FeedbackService.HashWithdrawalToken(receipt.WithdrawalToken), (byte[])(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Explicit_name_consent_is_respected()
    {
        var receipt = await SeedLegacyTestimonialAsync("Comentário de teste", "Synthetic", publishName: true);
        await _store.SetPublishedAsync(receipt.Id, true, Mutation("publish"), Ct);
        Assert.Equal("Synthetic", Assert.Single(await _store.ReadTestimonialsAsync(Ct)).Name);
    }

    [Fact]
    public async Task Statistics_exclude_nulls_and_distinguish_value_context_and_submissions()
    {
        await Submit(new("problem", "A", Rating: 2, Ratings: new(Usability: 2, Value: 2), ValueContext: "free", Recommendation: 0));
        await Submit(new("experience", "B", Rating: 4, Ratings: new(Usability: 4, Value: 4), ValueContext: "paid", Plan: "pro-cloud", Version: "0.5.3", Recommendation: 10));
        // Linha anterior ao formulário simples: sem classificação (continua válida na base e fora das médias).
        await _store.AddAsync(new(SyntheticEntry(DateTimeOffset.UtcNow, "C") with { Category = "suggestion" }, null), Ct);
        await _service.SubmitSupportAsync(new("synthetic@example.invalid", "Assunto sintético", "technical", "Mensagem sintética"), Ct);
        var stats = await _store.StatisticsAsync(30, DateTimeOffset.UtcNow.AddSeconds(1), null, null, Ct);
        Assert.Equal(3, stats.TotalFeedback); Assert.Equal(4, stats.TotalSubmissions); Assert.Equal(2, stats.NumberOfRatings);
        Assert.Equal(3d, stats.AverageRating); Assert.Equal(1, stats.PendingSupport); Assert.Equal(2, stats.RecommendationResponses); Assert.Null(stats.RecommendationIndex);
        Assert.Equal(2d, stats.Dimensions.Single(d => d.Key == "value-free").Average);
        Assert.Equal(4d, stats.Dimensions.Single(d => d.Key == "value-paid").Average);
        Assert.Equal(2, stats.Dimensions.Single(d => d.Key == "usability").Responses);
        Assert.Equal(0, stats.Dimensions.Single(d => d.Key == "support").Responses);
        Assert.Equal(1, (await _store.StatisticsAsync(30, DateTimeOffset.UtcNow.AddSeconds(1), "pro-cloud", "0.5.3", Ct)).TotalFeedback);
    }

    [Fact]
    public async Task Recommendation_index_uses_promoters_minus_detractors_after_ten_valid_responses()
    {
        for (var i = 0; i < 10; i++) await Submit(new("experience", "Synthetic", Recommendation: i < 6 ? 10 : i < 9 ? 2 : 8));
        var stats = await _store.StatisticsAsync(7, DateTimeOffset.UtcNow.AddSeconds(1), null, null, Ct);
        Assert.Equal(10, stats.RecommendationResponses); Assert.Equal(30d, stats.RecommendationIndex);
    }

    [Fact]
    public async Task Status_deletion_and_retention_are_explicit_audited_and_remove_public_content()
    {
        var receipt = await SeedLegacyTestimonialAsync("Synthetic");
        await _store.SetPublishedAsync(receipt.Id, true, Mutation("publish"), Ct);
        Assert.True(await _store.SetStatusAsync(receipt.Id, "reviewing", Mutation("status-reviewing"), Ct));
        Assert.Equal("reviewing", (await _store.FindAsync(receipt.Id, Ct))!.Status);
        Assert.Equal(0, await _store.DeleteExpiredAsync(DateTimeOffset.UtcNow.AddDays(-365), Mutation("retention-delete"), Ct));
        Assert.True(await _store.DeleteAsync(receipt.Id, Mutation("delete"), Ct));
        Assert.Null(await _store.FindAsync(receipt.Id, Ct)); Assert.Empty(await _store.ReadTestimonialsAsync(Ct));
        await using var connection = new SqlConnection(_fixture.ConnectionString); await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM feedback_admin_audit WHERE submission_id=@id", connection);
        command.Parameters.AddWithValue("@id", receipt.Id);
        Assert.Equal(3, (int)(await command.ExecuteScalarAsync())!);
    }

    // Formulário simples (ADR-0098): classificação, «Gostou?» e token de envio são obrigatórios; estes testes só variam o resto.
    [Fact]
    public async Task Internal_questionnaire_answers_round_trip_without_publication_rights()
    {
        var receipt = await Submit(new("experience", "", Rating: 4, ConsentToPublish: true, Ratings: new(Usability: 5),
            UsageContext: "multiple", GuidanceNeeded: "recovery", ImprovementPriority: "instructions",
            AreaEase: "install:4,import:2", PainPoints: "sync,speed", UsageDuration: "week", Recommendation: 9));
        var entry = Assert.IsType<FeedbackEntry>(await _store.FindAsync(receipt.Id, Ct));
        Assert.Equal(("multiple", "recovery", "instructions"), (entry.UsageContext, entry.GuidanceNeeded, entry.ImprovementPriority));
        Assert.Equal(("install:4,import:2", "sync,speed", "week", 9), (entry.AreaEase, entry.PainPoints, entry.UsageDuration, entry.Recommendation));
        Assert.Equal(5, entry.Ratings.Usability);
        Assert.Null(receipt.WithdrawalToken);
        Assert.False(await _store.SetPublishedAsync(receipt.Id, true, Mutation("publish"), Ct));
    }

    private async Task<SubmissionReceipt> SeedLegacyTestimonialAsync(string comment, string? name = null, bool publishName = false)
    {
        var entry = SyntheticEntry(DateTimeOffset.UtcNow) with { Comment = comment, Name = name, ConsentToPublish = true, ConsentToPublishName = publishName };
        var token = new string('a', 64);
        await _store.AddAsync(new(entry, FeedbackService.HashWithdrawalToken(token)), Ct);
        return new(entry.Id, token);
    }

    private async Task<SubmissionReceipt> Submit(FeedbackRequest request) => await _service.SubmitAsync(
        request with { Rating = request.Rating ?? 3, SubmissionToken = Guid.NewGuid().ToString("N") }, Ct);

    private sealed class NoForwarder : IFeedbackForwarder
    {
        public bool Enabled => false;
        public Task EnqueueAsync(FeedbackEntry entry, Guid idempotencyKey, CancellationToken ct) => throw new InvalidOperationException();
    }

    private sealed class Notification : ISupportNotification
    {
        public Task NotifyAsync(Guid requestId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(Guid requestId, string email, string? locale, CancellationToken ct) => Task.FromResult(false);
    }
}
