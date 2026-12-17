// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Feedback;

namespace PocketVault.UnitTests;

public sealed class FeedbackValidationTests
{
    private static FeedbackRequest Valid => new("experience", "Comentário sintético.", 4, TwoFactor: "yes", Language: "partly");

    [Fact]
    public void Minimal_private_feedback_requires_only_the_rating() =>
        Assert.Empty(FeedbackService.Validate(new FeedbackRequest("experience", "", 1)));

    [Fact]
    public void Only_the_rating_is_required_and_the_choices_accept_yes_partly_no()
    {
        Assert.Contains("rating", FeedbackService.Validate(Valid with { Rating = null }).Keys);
        Assert.Empty(FeedbackService.Validate(Valid with { Comment = "", TwoFactor = null, Language = null }));
        foreach (var answer in new[] { "yes", "partly", "no" }) Assert.Empty(FeedbackService.Validate(Valid with { TwoFactor = answer, Language = answer }));
        Assert.Contains("twoFactor", FeedbackService.Validate(Valid with { TwoFactor = "maybe" }).Keys);
        Assert.Contains("language", FeedbackService.Validate(Valid with { Language = "maybe" }).Keys);
    }

    [Fact]
    public void The_short_answers_are_bounded_to_500_characters()
    {
        Assert.Empty(FeedbackService.Validate(Valid with { Insecure = new string('a', 500), TwoFactorWhy = new string('b', 500), LanguageWhy = new string('c', 500) }));
        var errors = FeedbackService.Validate(Valid with { Insecure = new string('a', 501), TwoFactorWhy = new string('b', 501), LanguageWhy = new string('c', 501) });
        Assert.Contains("insecure", errors.Keys); Assert.Contains("twoFactorWhy", errors.Keys); Assert.Contains("languageWhy", errors.Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void Rejects_invalid_global_rating(int value) => Assert.Contains("rating", FeedbackService.Validate(Valid with { Rating = value }).Keys);

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Rejects_invalid_dimension_rating(int value) => Assert.Contains("ratings", FeedbackService.Validate(Valid with { Ratings = new(Design: value) }).Keys);

    [Fact]
    public void Support_rating_requires_support_used() => Assert.Contains("ratings.support", FeedbackService.Validate(Valid with { Ratings = new(Support: 4) }).Keys);

    [Fact]
    public void Not_applicable_does_not_become_zero_or_count_as_rating() => Assert.Empty(FeedbackService.Validate(Valid with { Ratings = new(Value: null, Support: null) }));

    [Fact]
    public void Value_rating_requires_explicit_free_or_paid_context() => Assert.Contains("ratings.value", FeedbackService.Validate(Valid with { Ratings = new(Value: 4) }).Keys);

    [Fact]
    public void Publishing_name_requires_independent_publication_consent_and_name()
    {
        Assert.Contains("consentToPublishName", FeedbackService.Validate(Valid with { Name = "Synthetic", ConsentToPublishName = true }).Keys);
        Assert.Contains("consentToPublishName", FeedbackService.Validate(Valid with { ConsentToPublishName = true, ConsentToPublish = true }).Keys);
        Assert.Empty(FeedbackService.Validate(Valid with { Name = "Synthetic", ConsentToPublishName = true, ConsentToPublish = true }));
    }

    [Fact]
    public void Bounds_and_honeypot_are_checked_server_side()
    {
        var errors = FeedbackService.Validate(Valid with { Comment = new string('a', 4001), Name = new string('b', 81), Version = new string('c', 41), Website = "spam" });
        Assert.Contains("comment", errors.Keys); Assert.Contains("name", errors.Keys); Assert.Contains("version", errors.Keys); Assert.Contains("website", errors.Keys);
    }

    [Theory]
    [InlineData("Synthetic <synthetic@example.invalid>")]
    [InlineData("not-an-email")]
    [InlineData("a@example.invalid,b@example.invalid")]
    [InlineData("\"quoted name\"@example.invalid")]
    [InlineData("synthetic@example.invalid>")]
    [InlineData("synthetic@example")]
    [InlineData("synthetic@example.invalid\r\nBcc:x@example.invalid")]
    public void Rejects_email_header_injection_and_display_names(string email) => Assert.Contains("email", FeedbackService.Validate(Valid with { Email = email }).Keys);

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void Recommendation_is_bounded(int value) => Assert.Contains("recommendation", FeedbackService.Validate(Valid with { Recommendation = value }).Keys);

    [Theory]
    [InlineData("=SUM(1,2)")]
    [InlineData("  +SUM(1,2)")]
    [InlineData("-2+3")]
    [InlineData("@SUM(1,2)")]
    [InlineData("\t=1+1")]
    public void Csv_prevents_formula_execution(string value) => Assert.StartsWith("\"'", FeedbackService.CsvCell(value));

    [Fact]
    public void Csv_quotes_quotes_and_commas() => Assert.Equal("\"a,\"\"b\"\"\"", FeedbackService.CsvCell("a,\"b\""));

    [Fact]
    public void Withdrawal_token_rejects_unbounded_or_malformed_values()
    {
        Assert.Null(FeedbackService.HashWithdrawalToken("x"));
        Assert.Null(FeedbackService.HashWithdrawalToken(new string('g', 64)));
        Assert.Equal(32, FeedbackService.HashWithdrawalToken(new string('a', 64))!.Length);
    }

    [Fact]
    public void Pagination_filters_and_ranges_are_bounded()
    {
        Assert.True(FeedbackService.ValidQuery(new()));
        Assert.False(FeedbackService.ValidQuery(new(Limit: 101)));
        Assert.False(FeedbackService.ValidQuery(new(Status: "invented")));
        Assert.False(FeedbackService.ValidQuery(new(Offset: -1)));
        Assert.False(FeedbackService.ValidQuery(new(From: DateTimeOffset.UtcNow, To: DateTimeOffset.UtcNow.AddDays(-1))));
    }
}
