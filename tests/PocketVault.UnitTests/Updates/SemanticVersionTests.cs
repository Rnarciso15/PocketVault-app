// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("0.5.0")]
    [InlineData("1.2.3-alpha.1")]
    [InlineData("1.2.3+build.42")]
    [InlineData("1.2.3-rc.1+build.42")]
    public void TryParse_AcceptsStrictSemanticVersions(string value)
    {
        Assert.True(SemanticVersion.TryParse(value, out _));
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("1.2.3-01")]
    [InlineData("v1.2.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3 trailing")]
    public void TryParse_RejectsNonSemanticOrAmbiguousVersions(string value)
    {
        Assert.False(SemanticVersion.TryParse(value, out _));
    }

    [Fact]
    public void CompareTo_OrdersPrereleasesBeforeStableAndIgnoresBuildMetadata()
    {
        Assert.True(SemanticVersion.Parse("1.0.0-rc.2").CompareTo(SemanticVersion.Parse("1.0.0-rc.10")) < 0);
        Assert.True(SemanticVersion.Parse("1.0.0-rc.10").CompareTo(SemanticVersion.Parse("1.0.0")) < 0);
        Assert.Equal(0, SemanticVersion.Parse("1.0.0+build.1").CompareTo(SemanticVersion.Parse("1.0.0+build.2")));
        Assert.True(SemanticVersion.Parse("1.0.1").CompareTo(SemanticVersion.Parse("1.0.0")) > 0);
    }
}
