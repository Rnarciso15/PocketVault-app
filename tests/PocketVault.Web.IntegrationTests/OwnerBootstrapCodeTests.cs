// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class OwnerBootstrapCodeTests
{
    [Fact]
    public void MissingOrMalformedConfiguredCodeCannotAuthorizeOwner()
    {
        var expiresUtc = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O");
        Assert.False(OwnerBootstrapCodeValidator.Matches(null, ValidCode, expiresUtc, DateTimeOffset.UtcNow));
        Assert.False(OwnerBootstrapCodeValidator.Matches("short", "short", expiresUtc, DateTimeOffset.UtcNow));
        Assert.False(OwnerBootstrapCodeValidator.Matches(ValidCode, ValidCode, null, DateTimeOffset.UtcNow));
        Assert.False(OwnerBootstrapCodeValidator.Matches(ValidCode, ValidCode, "not-a-date", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void OnlyTheConfiguredCodeAuthorizesOwnerAndIsNotReturned()
    {
        var now = DateTimeOffset.Parse("2026-10-21T12:00:00.0000000+00:00");
        var expiresUtc = now.AddMinutes(10).ToString("O");
        Assert.False(OwnerBootstrapCodeValidator.Matches(ValidCode, DifferentCode, expiresUtc, now));
        Assert.True(OwnerBootstrapCodeValidator.Matches(ValidCode, ValidCode, expiresUtc, now));
    }

    [Fact]
    public void ExpiredOrNonUtcCodeCannotAuthorizeOwner()
    {
        var now = DateTimeOffset.Parse("2026-10-21T12:00:00.0000000+00:00");

        Assert.False(OwnerBootstrapCodeValidator.Matches(ValidCode, ValidCode, now.ToString("O"), now));
        Assert.False(OwnerBootstrapCodeValidator.Matches(ValidCode, ValidCode,
            now.AddMinutes(1).ToOffset(TimeSpan.FromHours(1)).ToString("O"), now));
    }

    private const string ValidCode = "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE";
    private const string DifferentCode = "AgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgI";
}
