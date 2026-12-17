// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Core.Accounts;

namespace PocketVault.Web.IntegrationTests;

public sealed class DesktopAccountAuthorizationPolicyTests
{
    [Theory]
    [InlineData("http://127.0.0.1:49152/oauth/callback", true)]
    [InlineData("http://[::1]:49152/oauth/callback", true)]
    [InlineData("http://localhost:49152/oauth/callback", false)]
    [InlineData("http://127.0.0.2:49152/oauth/callback", false)]
    [InlineData("http://192.168.1.3:49152/oauth/callback", false)]
    [InlineData("https://127.0.0.1:49152/oauth/callback", false)]
    [InlineData("http://127.0.0.1:49152/oauth/callback?x=1", false)]
    public void Native_callback_redirect_accepts_only_exact_loopback_ip_literals(string redirect, bool expected) =>
        Assert.Equal(expected, DesktopAccountProtocol.IsValidRedirectUri(redirect));

    [Fact]
    public void Pkce_s256_uses_the_sha256_digest_of_a_valid_verifier()
    {
        var verifier = new string('a', 43);
        Assert.Equal("ZtNPunH49FD35FWYhT5Tv8I7vRKQJ8uxMaL0_9eHjNA", DesktopAccountProtocol.CreateChallenge(verifier));
    }
}

