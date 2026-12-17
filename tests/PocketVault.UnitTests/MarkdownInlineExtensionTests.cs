// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>
/// Riscado e ligações no leitor em linha, e a propriedade que o editor usa para pintar os marcadores:
/// abrir + texto + fechar de todos os pedaços reconstrói a entrada.
/// </summary>
public sealed class MarkdownInlineExtensionTests
{
    [Fact]
    public void StrikethroughIsRecognised()
    {
        var inline = Assert.Single(MarkdownDocument.ParseInlines("~~riscado~~"));
        Assert.Equal(MarkdownInlineKind.Strike, inline.Kind);
        Assert.Equal("riscado", inline.Text);
        Assert.Equal("~~", inline.Open);
        Assert.Equal("~~", inline.Close);
    }

    [Fact]
    public void ALinkWithASafeTargetIsRecognised()
    {
        var inline = Assert.Single(MarkdownDocument.ParseInlines("[texto](https://exemplo.test/a)"));
        Assert.Equal(MarkdownInlineKind.Link, inline.Kind);
        Assert.Equal("texto", inline.Text);
        Assert.Equal("https://exemplo.test/a", inline.Url);
        Assert.Equal("[", inline.Open);
        Assert.Equal("](https://exemplo.test/a)", inline.Close);
    }

    [Theory]
    [InlineData("[x](mailto:eu@exemplo.test)")]
    [InlineData("[x](http://exemplo.test)")]
    [InlineData("[x](https://exemplo.test/a%28b%29)")]
    public void HttpHttpsAndMailtoAreTheOnlyLinkTargets(string markdown) =>
        Assert.Equal(MarkdownInlineKind.Link, Assert.Single(MarkdownDocument.ParseInlines(markdown)).Kind);

    [Theory]
    [InlineData("[x](javascript:alert(1))")]
    [InlineData("[x](ftp://exemplo.test)")]
    [InlineData("[x](file:///c:/segredo)")]
    [InlineData("[x](data:text/html,<b>)")]
    [InlineData("[](https://exemplo.test)")]
    [InlineData("[x](https://exemplo.test")]
    [InlineData("[x] (https://exemplo.test)")]
    [InlineData("[x](https://exemplo.test/a b)")]
    [InlineData("[x](/relativo)")]
    public void AnythingElseStaysLiteralText(string markdown)
    {
        var inline = Assert.Single(MarkdownDocument.ParseInlines(markdown));
        Assert.Equal(MarkdownInlineKind.Text, inline.Kind);
        Assert.Equal(markdown, inline.Text);
    }

    [Fact]
    public void SingleTildesAndEmptyStrikesAreLiteral()
    {
        Assert.All(MarkdownDocument.ParseInlines("a ~b~ c ~~~~ d"), inline => Assert.Equal(MarkdownInlineKind.Text, inline.Kind));
    }

    [Theory]
    [InlineData("a **b** *c* _d_ `e` ~~f~~ [g](https://x.test) h")]
    [InlineData("**sem fecho e ~~outro [x](")]
    [InlineData("😀 **😀** ~~é~~ [😀](mailto:a@b.test)")]
    [InlineData("***x***")]
    [InlineData("[[x]](https://a.test)")]
    [InlineData("")]
    public void OpenTextAndCloseRebuildTheInputExactly(string markdown) =>
        Assert.Equal(markdown, Rebuild(markdown));

    [Fact]
    public void RandomHostileInputRebuildsExactly()
    {
        var random = new Random(20261113);
        var alphabet = new[] { "a", "😀", " ", "*", "**", "_", "`", "~", "~~", "[", "]", "](", ")", "(", "https://x.test", "javascript:", "\\", "\n" };
        for (var i = 0; i < 2000; i++)
        {
            var markdown = string.Concat(Enumerable.Range(0, random.Next(0, 24)).Select(_ => alphabet[random.Next(alphabet.Length)]));
            Assert.Equal(markdown, Rebuild(markdown));
        }
    }

    private static string Rebuild(string markdown) =>
        string.Concat(MarkdownDocument.ParseInlines(markdown).Select(inline => inline.Open + inline.Text + inline.Close));
}
