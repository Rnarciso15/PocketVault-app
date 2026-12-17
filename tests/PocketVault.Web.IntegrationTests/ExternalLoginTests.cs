// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.ExternalLogin;
using PocketVault.Web.Infrastructure.ExternalLogin;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>ADR-0111: validação do id_token, PKCE, o fornecedor Google e o armazenamento das identidades ligadas. Só dados sintéticos.</summary>
public sealed class ExternalIdTokenValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Google = ["https://accounts.google.com", "accounts.google.com"];
    private const string Audience = "synthetic-client.apps.example.invalid";
    private const string Nonce = "synthetic-nonce-value";

    private static string Token(object claims) =>
        "e30." + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    private static Dictionary<string, object> Valid() => new()
    {
        ["iss"] = "https://accounts.google.com", ["aud"] = Audience, ["sub"] = "synthetic-subject-1", ["nonce"] = Nonce,
        ["exp"] = Now.AddMinutes(30).ToUnixTimeSeconds(), ["iat"] = Now.AddMinutes(-1).ToUnixTimeSeconds()
    };

    private static string? Check(Dictionary<string, object> claims) =>
        ExternalIdTokenValidator.ValidateAndGetSubject(Token(claims), Google, Audience, Nonce, Now);

    [Fact]
    public void A_correct_token_yields_its_subject() => Assert.Equal("synthetic-subject-1", Check(Valid()));

    [Fact]
    public void An_audience_array_is_accepted_only_when_it_is_exactly_ours()
    {
        var one = Valid(); one["aud"] = new[] { Audience };
        Assert.Equal("synthetic-subject-1", Check(one));
        var two = Valid(); two["aud"] = new[] { Audience, "another-client" };
        Assert.Null(Check(two));
    }

    [Theory]
    [InlineData("iss", "https://evil.example")]
    [InlineData("aud", "another-client")]
    [InlineData("nonce", "other-nonce")]
    [InlineData("sub", "")]
    public void Wrong_issuer_audience_nonce_or_subject_is_refused(string claim, string value)
    {
        var claims = Valid(); claims[claim] = value;
        Assert.Null(Check(claims));
    }

    [Fact]
    public void Missing_claims_are_refused()
    {
        foreach (var claim in new[] { "iss", "aud", "sub", "nonce", "exp" })
        {
            var claims = Valid(); claims.Remove(claim);
            Assert.Null(Check(claims));
        }
    }

    [Fact]
    public void An_expired_token_is_refused_but_small_clock_skew_is_tolerated()
    {
        var expired = Valid(); expired["exp"] = Now.AddMinutes(-3).ToUnixTimeSeconds();
        Assert.Null(Check(expired));
        var skewed = Valid(); skewed["exp"] = Now.AddMinutes(-1).ToUnixTimeSeconds();
        Assert.Equal("synthetic-subject-1", Check(skewed));
        var future = Valid(); future["iat"] = Now.AddMinutes(10).ToUnixTimeSeconds();
        Assert.Null(Check(future));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a.b")]
    [InlineData("a.%%%.c")]
    [InlineData("a.bm90LWpzb24.c")]
    [InlineData("a.W10.c")]
    public void Malformed_tokens_are_refused_without_throwing(string? token) =>
        Assert.Null(ExternalIdTokenValidator.ValidateAndGetSubject(token, Google, Audience, Nonce, Now));

    [Fact]
    public void A_subject_longer_than_the_column_is_refused()
    {
        var claims = Valid(); claims["sub"] = new string('x', 256);
        Assert.Null(Check(claims));
    }
}

public sealed class ExternalLoginTransactionTests
{
    [Fact]
    public void The_pkce_challenge_is_the_s256_of_the_verifier_and_values_are_unique()
    {
        var now = DateTimeOffset.UtcNow;
        var a = ExternalLoginTransaction.Create(ExternalProvider.Google, ExternalLoginPurpose.SignIn, null, now);
        var b = ExternalLoginTransaction.Create(ExternalProvider.Google, ExternalLoginPurpose.SignIn, null, now);
        var expected = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(a.CodeVerifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(expected, a.CodeChallenge);
        Assert.NotEqual(a.State, b.State);
        Assert.NotEqual(a.Nonce, b.Nonce);
        Assert.NotEqual(a.CodeVerifier, b.CodeVerifier);
        Assert.InRange(a.CodeVerifier.Length, 43, 128);   // RFC 7636
        Assert.Equal(now + ExternalLoginTransaction.Lifetime, a.ExpiresUtc);
    }

    [Fact]
    public void State_is_compared_exactly()
    {
        var transaction = ExternalLoginTransaction.Create(ExternalProvider.Google, ExternalLoginPurpose.Link, Guid.NewGuid(), DateTimeOffset.UtcNow);
        Assert.True(transaction.StateMatches(transaction.State));
        Assert.False(transaction.StateMatches(transaction.State + "x"));
        Assert.False(transaction.StateMatches(null));
        Assert.False(transaction.StateMatches(""));
    }

    [Fact]
    public void The_redirect_uri_needs_an_https_public_origin_and_providers_parse_strictly()
    {
        Assert.Null(new ExternalLoginOptions { PublicOrigin = "http://example.invalid" }.RedirectUri(ExternalProvider.Google));
        Assert.Null(new ExternalLoginOptions().RedirectUri(ExternalProvider.Google));
        Assert.Equal("https://example.invalid/api/auth/external/google/callback",
            new ExternalLoginOptions { PublicOrigin = "https://example.invalid" }.RedirectUri(ExternalProvider.Google)!.AbsoluteUri);
        Assert.True(ExternalLoginOptions.TryParseProvider("google", out _));
        Assert.False(ExternalLoginOptions.TryParseProvider("apple", out _));
        Assert.False(ExternalLoginOptions.TryParseProvider("Google", out _));
        Assert.False(ExternalLoginOptions.TryParseProvider("../", out _));
    }
}

public sealed class OidcProviderTests
{
    private static IOptions<ExternalLoginOptions> Options(ExternalLoginOptions value) => Microsoft.Extensions.Options.Options.Create(value);

    [Fact]
    public void Providers_without_credentials_are_not_configured_and_never_exchange()
    {
        var google = new GoogleExternalIdentityProvider(new HttpClient(), Options(new ExternalLoginOptions { PublicOrigin = "https://example.invalid" }),
            TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<GoogleExternalIdentityProvider>.Instance);
        Assert.False(google.IsConfigured);
        Assert.Null(google.ExchangeForSubjectAsync("code", "https://example.invalid/cb", "verifier", "nonce", default).GetAwaiter().GetResult());
    }

    [Fact]
    public void The_google_authorization_url_carries_state_nonce_pkce_and_only_the_openid_scope()
    {
        var google = new GoogleExternalIdentityProvider(new HttpClient(), Options(new ExternalLoginOptions
        {
            PublicOrigin = "https://example.invalid", Google = { ClientId = "synthetic-id", ClientSecret = "synthetic-secret" }
        }), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<GoogleExternalIdentityProvider>.Instance);
        Assert.True(google.IsConfigured);
        var url = new Uri(google.BuildAuthorizationUrl("https://example.invalid/api/auth/external/google/callback", "st", "no", "ch"));
        Assert.Equal("accounts.google.com", url.Host);
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("openid", query["scope"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("st", query["state"]);
        Assert.Equal("no", query["nonce"]);
        Assert.DoesNotContain("synthetic-secret", url.ToString());
    }
}

public sealed class SqlServerExternalIdentityStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerExternalIdentityStore _store = null!;
    private CustomerAccountPair _accounts = null!;
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _store = new SqlServerExternalIdentityStore(_fixture.ConnectionString);
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Linking_finding_listing_and_unlinking_work_and_never_cross_accounts()
    {
        Assert.Null(await _store.FindAccountAsync(ExternalProvider.Google, "sub-a", default));
        Assert.Equal(ExternalLinkResult.Linked, await _store.LinkAsync(_accounts.AccountA, ExternalProvider.Google, "sub-a", Now, default));
        Assert.Equal(_accounts.AccountA, await _store.FindAccountAsync(ExternalProvider.Google, "sub-a", default));
        Assert.Equal([ExternalProvider.Google], await _store.ListAsync(_accounts.AccountA, default));
        Assert.Empty(await _store.ListAsync(_accounts.AccountB, default));

        Assert.Equal(ExternalLinkResult.AlreadyLinkedToThisAccount, await _store.LinkAsync(_accounts.AccountA, ExternalProvider.Google, "sub-a", Now, default));
        // Uma identidade externa nunca passa de uma conta para outra, nem uma conta tem dois do mesmo fornecedor.
        Assert.Equal(ExternalLinkResult.LinkedToAnotherAccount, await _store.LinkAsync(_accounts.AccountB, ExternalProvider.Google, "sub-a", Now, default));
        Assert.Equal(ExternalLinkResult.AccountAlreadyHasProvider, await _store.LinkAsync(_accounts.AccountA, ExternalProvider.Google, "sub-other", Now, default));
        Assert.Equal(_accounts.AccountA, await _store.FindAccountAsync(ExternalProvider.Google, "sub-a", default));

        Assert.False(await _store.UnlinkAsync(_accounts.AccountB, ExternalProvider.Google, default));
        Assert.True(await _store.UnlinkAsync(_accounts.AccountA, ExternalProvider.Google, default));
        Assert.False(await _store.UnlinkAsync(_accounts.AccountA, ExternalProvider.Google, default));
        Assert.Null(await _store.FindAccountAsync(ExternalProvider.Google, "sub-a", default));
    }

    [Fact]
    public async Task Invalid_arguments_are_rejected_and_subjects_are_stored_verbatim()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.LinkAsync(Guid.Empty, ExternalProvider.Google, "x", Now, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.LinkAsync(_accounts.AccountA, ExternalProvider.Google, "", Now, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.LinkAsync(_accounts.AccountA, (ExternalProvider)9, "x", Now, default));
        Assert.Null(await _store.FindAccountAsync(ExternalProvider.Google, new string('x', 300), default));
        const string subject = "000123.AbC-_def.4567";
        Assert.Equal(ExternalLinkResult.Linked, await _store.LinkAsync(_accounts.AccountA, ExternalProvider.Google, subject, Now, default));
        Assert.Equal(_accounts.AccountA, await _store.FindAccountAsync(ExternalProvider.Google, subject, default));
        // O `sub` é opaco: a comparação é binária (maiúsculas e minúsculas distinguem identidades).
        Assert.Null(await _store.FindAccountAsync(ExternalProvider.Google, subject.ToUpperInvariant(), default));
        Assert.Equal(ExternalLinkResult.Linked, await _store.LinkAsync(_accounts.AccountB, ExternalProvider.Google, subject.ToUpperInvariant(), Now, default));
    }
}
