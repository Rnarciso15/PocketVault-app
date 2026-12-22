// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Feedback;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>Respostas de escolha do questionário: facilidade por área, o que falta ou incomoda e há quanto tempo usa. Dados sintéticos.</summary>
public sealed class FeedbackExtendedAnswersTests
{
    private static FeedbackRequest Request(string? areaEase = null, string? painPoints = null, string? usageDuration = null, int? recommendation = null) =>
        new("experience", "", Rating: 4, AreaEase: areaEase, PainPoints: painPoints, UsageDuration: usageDuration, Recommendation: recommendation);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("install:4")]
    [InlineData("install:1,account:5,import:3,extension:2,web:4")]
    public void Valid_area_ease_is_accepted(string? value) => Assert.DoesNotContain("areaEase", FeedbackService.Validate(Request(areaEase: value)).Keys);

    [Theory]
    [InlineData("install:0")]
    [InlineData("install:6")]
    [InlineData("install:10")]
    [InlineData("bank:3")]
    [InlineData("install:3,install:4")]
    [InlineData("install")]
    [InlineData("install:3,")]
    [InlineData("install:3;account:4")]
    public void Invalid_area_ease_is_rejected(string value) => Assert.Contains("areaEase", FeedbackService.Validate(Request(areaEase: value)).Keys);

    [Theory]
    [InlineData("sync")]
    [InlineData("sync,import,sharing,design,speed,extension,other")]
    [InlineData("none")]
    public void Valid_pain_points_are_accepted(string value) => Assert.DoesNotContain("painPoints", FeedbackService.Validate(Request(painPoints: value)).Keys);

    [Theory]
    [InlineData("pricing")]
    [InlineData("sync,sync")]
    [InlineData("none,sync")]
    [InlineData("sync,")]
    [InlineData("sync,import,sharing,design,speed,extension,other,none,sync,import,sharing")]
    public void Invalid_pain_points_are_rejected(string value) => Assert.Contains("painPoints", FeedbackService.Validate(Request(painPoints: value)).Keys);

    [Theory]
    [InlineData("first-day", true)]
    [InlineData("week", true)]
    [InlineData("month", true)]
    [InlineData("longer", true)]
    [InlineData("yesterday", false)]
    public void Usage_duration_accepts_only_the_known_choices(string value, bool valid) =>
        Assert.Equal(valid, !FeedbackService.Validate(Request(usageDuration: value)).ContainsKey("usageDuration"));

    [Theory]
    [InlineData(0, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    [InlineData(-1, false)]
    public void Recommendation_is_zero_to_ten(int value, bool valid) =>
        Assert.Equal(valid, !FeedbackService.Validate(Request(recommendation: value)).ContainsKey("recommendation"));
}
