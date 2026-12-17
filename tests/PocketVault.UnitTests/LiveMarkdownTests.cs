// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>O modelo do editor de painel único (porta do modelo da Web). Texto sintético.</summary>
public sealed class LiveMarkdownTests
{
    [Theory]
    [InlineData("", LiveLineKind.Blank)]
    [InlineData("   ", LiveLineKind.Blank)]
    [InlineData("# Título", LiveLineKind.Heading)]
    [InlineData("###### Seis", LiveLineKind.Heading)]
    [InlineData("####### Sete", LiveLineKind.Paragraph)]
    [InlineData("---", LiveLineKind.Rule)]
    [InlineData("- item", LiveLineKind.Bullet)]
    [InlineData("* item", LiveLineKind.Bullet)]
    [InlineData("+ item", LiveLineKind.Paragraph)]
    [InlineData("- [ ] tarefa", LiveLineKind.Task)]
    [InlineData("- [x] feita", LiveLineKind.Task)]
    [InlineData("12. passo", LiveLineKind.Ordered)]
    [InlineData("> citação", LiveLineKind.Quote)]
    [InlineData("<b>html</b>", LiveLineKind.Paragraph)]
    public void LinesAreClassifiedAndAnythingUnknownStaysAParagraph(string raw, LiveLineKind kind)
    {
        Assert.Equal(kind, LiveMarkdown.Classify(raw, null).Line.Kind);
    }

    [Fact]
    public void MarkersEndWhereTheContentStarts()
    {
        Assert.Equal(3, LiveMarkdown.Classify("## x", null).Line.Prefix);
        Assert.Equal(2, LiveMarkdown.Classify("## x", null).Line.Level);
        Assert.Equal(6, LiveMarkdown.Classify("- [ ] x", null).Line.Prefix);
        Assert.True(LiveMarkdown.Classify("- [X] x", null).Line.Checked);
        Assert.Equal(2, LiveMarkdown.Classify("> x", null).Line.Prefix);
        Assert.Equal(2, LiveMarkdown.Classify(">> x", null).Line.Depth);
        Assert.Equal(3, LiveMarkdown.Classify("  - x", null).Line.Indent + 1);
    }

    [Fact]
    public void FencesOpenAndCloseAndTheirContentIsCode()
    {
        var lines = LiveMarkdown.ClassifyAll(["```csharp", "# não é título", "```", "# título"]);
        Assert.Equal(LiveLineKind.Fence, lines[0].Kind);
        Assert.Equal("csharp", lines[0].Language);
        Assert.Equal(LiveLineKind.Code, lines[1].Kind);
        Assert.Equal(LiveLineKind.FenceClose, lines[2].Kind);
        Assert.Equal(LiveLineKind.Heading, lines[3].Kind);
    }

    [Fact]
    public void ALongerFenceIsOnlyClosedByAnEqualOrLongerOne()
    {
        var lines = LiveMarkdown.ClassifyAll(["````", "```", "````"]);
        Assert.Equal(LiveLineKind.Code, lines[1].Kind);
        Assert.Equal(LiveLineKind.FenceClose, lines[2].Kind);
    }

    [Theory]
    [InlineData("a\nb\nc")]
    [InlineData("a\r\nb\rc\n")]
    [InlineData("")]
    [InlineData("\n\n")]
    public void SplittingAndJoiningNeverChangesAByte(string text)
    {
        var (lines, eols) = LiveMarkdown.SplitLines(text);
        Assert.Equal(text, LiveMarkdown.JoinLines(lines, eols));
    }

    private static void AssertCovers(string raw, List<LiveInline> nodes, int from, int to)
    {
        var at = from;
        foreach (var node in nodes)
        {
            Assert.Equal(at, node.Start);
            at = node.End;
            if (node.Kind != LiveInlineKind.Text && node.Kind != LiveInlineKind.Code)
                AssertCovers(raw, node.Children, node.OpenEnd, node.CloseStart);
        }
        Assert.Equal(to, at);
    }

    [Theory]
    [InlineData("um **negrito** e *itálico* e ~~riscado~~ e `código`")]
    [InlineData("[ligação](https://exemplo.pt) e ***tudo***")]
    [InlineData("a * b * c, 2*3*4, snake_case_name")]
    [InlineData("**aberto sem fecho e [partido](")]
    public void InlineNodesCoverTheWholeLineWithoutGaps(string raw)
    {
        AssertCovers(raw, LiveMarkdown.ParseInlines(raw), 0, raw.Length);
    }

    [Fact]
    public void EmphasisCodeAndLinksAreRecognisedWithTheirMarkers()
    {
        var nodes = LiveMarkdown.ParseInlines("a **b** [c](https://x.pt)");
        var strong = nodes.Single(n => n.Kind == LiveInlineKind.Strong);
        Assert.Equal((2, 4, 5, 7), (strong.OpenStart, strong.OpenEnd, strong.CloseStart, strong.CloseEnd));
        var link = nodes.Single(n => n.Kind == LiveInlineKind.Link);
        Assert.Equal("https://x.pt/", link.Href);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("file:///c:/segredo")]
    [InlineData("/relativo")]
    [InlineData("https://utilizador:chave@exemplo.pt")]
    [InlineData("https://exemplo.pt/com espaço")]
    [InlineData(" https://exemplo.pt")]
    [InlineData("")]
    public void OnlyHttpHttpsAndMailtoLinksAreSafe(string href)
    {
        Assert.Null(LiveMarkdown.SafeHref(href));
        Assert.DoesNotContain(LiveMarkdown.ParseInlines($"[x]({href})"), n => n.Kind == LiveInlineKind.Link);
    }

    [Theory]
    [InlineData("https://exemplo.pt")]
    [InlineData("http://exemplo.pt/a?b=c")]
    [InlineData("mailto:ola@exemplo.pt")]
    public void SafeLinksAreAccepted(string href) => Assert.NotNull(LiveMarkdown.SafeHref(href));

    [Fact]
    public void AVeryLongLineIsNotParsedForInlines()
    {
        var raw = "**" + new string('a', LiveMarkdown.MaxInlineLine) + "**";
        Assert.Single(LiveMarkdown.ParseInlines(raw));
    }
}
