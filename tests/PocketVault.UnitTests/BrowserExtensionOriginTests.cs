// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.BrowserIntegration;

namespace PocketVault.UnitTests;

public sealed class BrowserExtensionOriginTests
{
    private const string Id = "abcdefghijklmnopabcdefghijklmnop";

    [Fact]
    public void AcceptsOnlyAnExactAllowedExtensionOrigin()
    {
        Assert.True(BrowserExtensionOrigin.IsAllowed("chrome-extension://" + Id, [Id]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("https://abcdefghijklmnopabcdefghijklmnop")]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop/")]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop.example")]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop:80")]
    [InlineData("chrome-extension://ABCDEFGHIJKLMNOPABCDEFGHIJKLMNOP")]
    [InlineData("chrome-extension://bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    public void RejectsAbsentMalformedAndUnlistedOrigins(string? origin)
    {
        Assert.False(BrowserExtensionOrigin.IsAllowed(origin, [Id]));
    }

    [Fact]
    public void DoesNotAcceptAnInvalidConfiguredIdentifier()
    {
        Assert.False(BrowserExtensionOrigin.IsAllowed("chrome-extension://invalid", ["invalid"]));
    }
}
