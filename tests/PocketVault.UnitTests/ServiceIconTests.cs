// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// The icon must be resolvable with no network at all: every case here is decided
/// from the entry name and the host alone.
/// </summary>
public sealed class ServiceIconTests
{
    [Fact]
    public void OfficialAssetIsPackagedAndRenderedLocally()
    {
        WpfTestHost.Run(() =>
        {
            var view = new PocketVault.App.Views.ServiceIconView { EntryName = "Conta sintética", Website = "https://codeberg.org" };
            var image = Assert.IsType<System.Windows.Controls.Image>(view.FindName("BrandImage"));
            Assert.Equal(System.Windows.Visibility.Visible, image.Visibility);
            var bitmap = Assert.IsType<System.Windows.Media.Imaging.BitmapImage>(image.Source);
            Assert.Equal(64, bitmap.PixelWidth);
            Assert.Equal(64, bitmap.PixelHeight);
        });
    }

    [Theory]
    [InlineData("codeberg.org")]
    [InlineData("https://forum.godotengine.org/example")]
    public void ApprovedBrandUsesItsLocalAsset(string website)
    {
        Assert.NotNull(ServiceIcon.Resolve("Conta", website).ImageResource);
    }

    [Theory]
    [InlineData("https://evil.test@linkedin.com")]
    [InlineData("https://linkedin.com@evil.test")]
    [InlineData("https://linkedin.com.example.test")]
    [InlineData("https://lınkedin.com")]
    [InlineData("https://linkedin.com:invalid")]
    public void AmbiguousOrLookalikeUrlsDoNotReceiveTheLinkedInMark(string website)
    {
        Assert.False(ServiceIcon.Resolve("LinkedIn", website).IsKnownBrand);
    }

    // Paridade com tests/client/service-icon.test.js: as mesmas entradas hostis nunca recebem o recurso aprovado nem lançam.
    [Theory]
    [InlineData("https://xn--cdeberg-5ve.org")]
    [InlineData("https://code%2eberg.org.evil.test")]
    [InlineData("https://codeberg.org%2eevil.test")]
    [InlineData("https://www.www.codeberg.org")]
    [InlineData("https://evil.codeberg.org")]
    [InlineData("ftp://codeberg.org")]
    [InlineData("file:///codeberg.org")]
    [InlineData("https://[::1]/codeberg.org")]
    [InlineData("https://127.0.0.1/codeberg.org")]
    [InlineData("https://codeberg.org\0.evil.test")]
    [InlineData("https://codeberg .org")]
    [InlineData("https://localhost")]
    [InlineData("https://.")]
    [InlineData("https://cоdeberg.org")]
    [InlineData("https://codeberg.org@evil.test")]
    public void HostileUrlsNeverReceiveAnApprovedBrandAsset(string website)
    {
        var visual = ServiceIcon.Resolve("Codeberg", website);

        Assert.Null(visual.ImageResource);
        Assert.False(visual.IsKnownBrand && visual.ImageResource is not null);
    }

    [Fact]
    public void AVeryLongHostileHostResolvesWithoutThrowing()
    {
        var visual = ServiceIcon.Resolve("Codeberg", $"https://{new string('a', 10_000)}.codeberg.org.evil.test");

        Assert.Null(visual.ImageResource);
    }

    [Theory]
    [InlineData("microsoft.com")]
    [InlineData("login.microsoft.com")]
    [InlineData("https://login.microsoft.com/oauth2/authorize?client_id=x")]
    [InlineData("WWW.Microsoft.COM")]
    public void AKnownBrandIsRecognisedThroughSubdomainsSchemeAndCase(string website)
    {
        var visual = ServiceIcon.Resolve("Conta Microsoft", website);

        Assert.True(visual.IsKnownBrand);
        Assert.Null(visual.ImageResource);
    }

    [Fact]
    public void AKnownBrandWithoutAGlyphStillGetsItsBrandColour()
    {
        var github = ServiceIcon.Resolve("GitHub", "github.com");
        var unknown = ServiceIcon.Resolve("GitHub", "algo.invalid");

        Assert.True(github.IsKnownBrand);
        Assert.Null(github.ImageResource);
        Assert.NotEqual(unknown.Background, github.Background);
    }

    [Fact]
    public void TheLongestMatchingBrandWins()
    {
        // sns.gov.pt must not be painted with the generic gov.pt colour.
        var health = ServiceIcon.Resolve("SNS", "sns.gov.pt");
        var generic = ServiceIcon.Resolve("Outro serviço", "qualquercoisa.gov.pt");

        Assert.True(health.IsKnownBrand);
        Assert.True(generic.IsKnownBrand);
        Assert.NotEqual(generic.Background, health.Background);
    }

    [Fact]
    public void AnUnknownDomainFallsBackToAMonogram()
    {
        var visual = ServiceIcon.Resolve("Conta de exemplo", "exemplo.invalid");

        Assert.False(visual.IsKnownBrand);
        Assert.Null(visual.ImageResource);
        Assert.Equal("C", visual.Initial);
    }

    [Theory]
    [InlineData("", 2166136261u)]        // 0x811c9dc5, the FNV-1a 32-bit offset basis
    [InlineData("a", 3826002220u)]       // 0xe40c292c
    [InlineData("foobar", 3214735720u)]  // 0xbf9cf968
    public void TheHashMatchesThePublishedFnv1aVectors(string value, uint expected)
    {
        // string.GetHashCode is randomised per process, so a naive hash would repaint
        // every entry on each launch. Checking against the published FNV-1a vectors
        // proves this is the real algorithm and not merely something self-consistent.
        Assert.Equal(expected, ServiceIcon.StableHash(value));
    }

    [Fact]
    public void TheColourDependsOnlyOnTheDomain()
    {
        Assert.Equal(ServiceIcon.Resolve("A", "exemplo.invalid").Background, ServiceIcon.Resolve("B", "exemplo.invalid").Background);
        Assert.Equal(0u, ServiceIcon.StableHash(null));
    }

    [Fact]
    public void DifferentDomainsGenerallyGetDifferentColours()
    {
        var colours = new[] { "a.invalid", "b.invalid", "c.invalid", "d.invalid", "e.invalid", "f.invalid" }
            .Select(host => ServiceIcon.Resolve("Conta", host).Background)
            .Distinct()
            .Count();

        Assert.True(colours >= 4, $"Esperava variedade de cores, obtive {colours} distintas em 6 domínios.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nao-e-um-url")]
    [InlineData("ftp://exemplo.invalid/ficheiro")]
    [InlineData("javascript:alert(1)")]
    public void AMissingOrUnusableWebsiteStillResolves(string? website)
    {
        var visual = ServiceIcon.Resolve("Conta sem site", website);

        Assert.False(visual.IsKnownBrand);
        Assert.Null(visual.ImageResource);
        Assert.Equal("C", visual.Initial);
        Assert.False(string.IsNullOrWhiteSpace(visual.Background));
    }

    [Fact]
    public void TheInitialComesFromTheNameNotTheDomain()
    {
        // google.co.uk would give "C" for "co" without the public suffix list; the name
        // the user typed avoids the problem entirely.
        Assert.Equal("G", ServiceIcon.Resolve("GitHub pessoal", "github.com").Initial);
        Assert.Equal("B", ServiceIcon.Resolve("Banco", "https://www.google.co.uk").Initial);
    }

    [Theory]
    [InlineData("  espaço à frente", "E")]
    [InlineData("!!!importante", "I")]
    [InlineData("123 conta", "1")]
    [InlineData("!!!", "?")]
    [InlineData("", "?")]
    public void TheInitialSkipsPunctuationAndFallsBackWhenThereIsNoLetter(string name, string expected) =>
        Assert.Equal(expected, ServiceIcon.Resolve(name, null).Initial);

    [Fact]
    public void AnEntryWithNoNameFallsBackToTheHost()
    {
        Assert.Equal("E", ServiceIcon.Resolve(null, "exemplo.invalid").Initial);
        Assert.Equal("?", ServiceIcon.Resolve(null, null).Initial);
    }

    [Theory]
    [InlineData("https://www.github.com/user/repo", "github.com")]
    [InlineData("http://sub.exemplo.invalid:8080/x?y=1", "sub.exemplo.invalid")]
    [InlineData("exemplo.invalid.", "exemplo.invalid")]
    [InlineData("semponto", null)]
    [InlineData("caminho/relativo", null)]
    public void HostNormalisationKeepsOnlyTheHost(string value, string? expected) =>
        Assert.Equal(expected, ServiceIcon.NormaliseHost(value));
}
