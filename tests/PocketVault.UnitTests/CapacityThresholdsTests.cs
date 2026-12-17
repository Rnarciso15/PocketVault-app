// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Quotas;
using Xunit;

namespace PocketVault.UnitTests;

public sealed class CapacityThresholdsTests
{
    [Theory]
    [InlineData(0, 100, CapacityLevel.Normal)]
    [InlineData(69, 100, CapacityLevel.Normal)]
    [InlineData(70, 100, CapacityLevel.Watch)]
    [InlineData(84, 100, CapacityLevel.Watch)]
    [InlineData(85, 100, CapacityLevel.Warning)]
    [InlineData(94, 100, CapacityLevel.Warning)]
    [InlineData(95, 100, CapacityLevel.Critical)]
    [InlineData(250, 100, CapacityLevel.Critical)]
    public void Levels_follow_the_70_85_95_thresholds(long used, long limit, CapacityLevel expected) =>
        Assert.Equal(expected, CapacityThresholds.Evaluate(used, limit));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_non_positive_limit_fails_safe_as_critical(long limit) =>
        Assert.Equal(CapacityLevel.Critical, CapacityThresholds.Evaluate(1, limit));

    [Fact]
    public void Negative_usage_never_lowers_the_level_below_normal() =>
        Assert.Equal(CapacityLevel.Normal, CapacityThresholds.Evaluate(-10, 100));
}
