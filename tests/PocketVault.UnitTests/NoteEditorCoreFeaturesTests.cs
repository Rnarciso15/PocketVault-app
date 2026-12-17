// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>
/// As regras puras do editor «à Word» (Desktop 2): tabelas, procurar/substituir, mover/duplicar,
/// títulos 4–6, tipografia opcional e exportação HTML. Notas sintéticas.
/// </summary>
public sealed class NoteEditorCoreFeaturesTests
{
    [Fact]
    public void AWellFormedTableIsReadWithAlignments()
    {
        var table = MarkdownTable.TryParse("| Nome | Valor | Nota |\n|:--|:-:|--:|\n| a | 1 |\n| b \\| c | 2 | x | extra |")!;
        Assert.Equal(3, table.ColumnCount);
        Assert.Equal(3, table.RowCount);
        Assert.Equal([MarkdownTableAlignment.Left, MarkdownTableAlignment.Center, MarkdownTableAlignment.Right], table.Alignments);
        Assert.Equal(["a", "1", ""], table.Grid[1]);
        Assert.Equal(["b | c", "2", "x"], table.Grid[2]);
    }

    [Theory]
    [InlineData("| a | b |")]
    [InlineData("| a | b |\n| c | d |")]
    [InlineData("| a | b |\n| --- |")]
    [InlineData("| a | b |\n| --- | --- |\nlinha sem barra")]
    [InlineData("a\n| a | b |\n| --- | --- |")]
    [InlineData("| a | b |\n| -:-- | --- |")]
    [InlineData("texto simples")]
    [InlineData("")]
    public void MalformedTablesStayRawText(string text) => Assert.Null(MarkdownTable.TryParse(text));

    [Fact]
    public void TableOperationsAndCanonicalOutput()
    {
        var table = MarkdownTable.TryParse("|a|b|\n|-|-|\n|1|2|")!;
        table.SetCell(1, 1, "x|y\nz");
        Assert.True(table.InsertRow(2));
        Assert.True(table.InsertColumn(1));
        Assert.True(table.SetAlignment(2, MarkdownTableAlignment.Right));
        Assert.Equal("| a | Coluna 3 | b |\n| --- | --- | --: |\n| 1 |  | x\\|y z |\n|  |  |  |", table.ToMarkdown());
        Assert.True(table.RemoveColumn(1));
        Assert.True(table.RemoveRow(2));
        Assert.False(table.RemoveRow(0));
        Assert.Equal("| a | b |\n| --- | --: |\n| 1 | x\\|y z |", table.ToMarkdown());
    }

    [Fact]
    public void TheLastColumnAndTheHeaderNeverGo()
    {
        var table = MarkdownTable.Create(1, 0);
        Assert.False(table.RemoveColumn(0));
        Assert.False(table.RemoveRow(0));
        Assert.Equal("| Coluna 1 |\n| --- |", table.ToMarkdown());
    }

    [Fact]
    public void FindHonoursCaseAndWholeWord()
    {
        Assert.Equal(3, NoteFind.FindAll("Casa casa CASA", "casa", new NoteFindOptions()).Count);
        Assert.Single(NoteFind.FindAll("Casa casa CASA", "casa", new NoteFindOptions(MatchCase: true)));
        Assert.Equal([(0, 4)], NoteFind.FindAll("casa casamento acasa", "casa", new NoteFindOptions(WholeWord: true)));
        Assert.Equal([(0, 2), (2, 2)], NoteFind.FindAll("aaaa", "aa", new NoteFindOptions()));
        Assert.Empty(NoteFind.FindAll("abc", "", new NoteFindOptions()));
    }

    [Fact]
    public void FindAcrossBlocksAndWrapAround()
    {
        var matches = NoteFind.FindAll(["um dois", "", "dois dois"], "dois", new NoteFindOptions());
        Assert.Equal([new NoteFindMatch(0, 3, 4), new NoteFindMatch(2, 0, 4), new NoteFindMatch(2, 5, 4)], matches);
        Assert.Equal(1, NoteFind.NextIndex(matches, 1, 0, backwards: false));
        Assert.Equal(0, NoteFind.NextIndex(matches, 2, 9, backwards: false));
        Assert.Equal(0, NoteFind.NextIndex(matches, 2, 0, backwards: true));
        Assert.Equal(2, NoteFind.NextIndex(matches, 0, 0, backwards: true));
    }

    [Fact]
    public void ReplaceAllCountsAndDoesNotRescanTheReplacement()
    {
        Assert.Equal(("bb bb", 2), NoteFind.ReplaceAll("a a", "a", "bb", new NoteFindOptions()));
        Assert.Equal(("aa", 1), NoteFind.ReplaceAll("a", "a", "aa", new NoteFindOptions()));
        Assert.Equal(("x", 0), NoteFind.ReplaceAll("x", "y", "z", new NoteFindOptions()));
    }

    private static string Moved(string markdown, int index, bool up)
    {
        var move = NoteBlockMoves.Move(NoteDocument.Split(markdown), index, up);
        return move is null ? "(nada)" : NoteDocument.Join(move.Blocks);
    }

    [Fact]
    public void AListItemMovesWithItsSubitemsAmongSiblings()
    {
        const string md = "- a\n  - a1\n- b\n";
        Assert.Equal("- b\n- a\n  - a1\n", Moved(md, 2, up: true));
        Assert.Equal("- b\n- a\n  - a1\n", Moved(md, 0, up: false));
        Assert.Equal("(nada)", Moved(md, 0, up: true));
        Assert.Equal("(nada)", Moved(md, 1, up: true));
    }

    [Fact]
    public void NumberedListsAreRenumberedAfterAMove()
    {
        Assert.Equal("1. dois\n2. um\n3. três\n", Moved("1. um\n2. dois\n3. três\n", 1, up: true));
        Assert.Equal("4) b\n5) a\n", Moved("4) a\n5) b\n", 1, up: true));
    }

    [Fact]
    public void BlocksSwapAcrossBlankLinesAndWholeLists()
    {
        Assert.Equal("b\n\na\n", Moved("a\n\nb\n", 2, up: true));
        Assert.Equal("# T\n\n- x\n- y\n", Moved("- x\n- y\n\n# T\n", 3, up: true));
        Assert.Equal("(nada)", Moved("a\n\nb\n", 0, up: true));
        Assert.Equal("(nada)", Moved("a\n\nb\n", 2, up: false));
    }

    [Fact]
    public void AdjacentUnitsGetABlankLineSoNothingChangesShape()
    {
        // Sem a linha em branco, «texto» seguido de «---» passava a ser um título por sublinhado.
        Assert.Equal("---\n\n# t\n", Moved("# t\n---\n", 1, up: true));
        Assert.Equal("# t\n\ntexto\n", Moved("texto\n# t\n", 0, up: false));
    }

    [Fact]
    public void TheLastBlockWithoutTerminatorGetsOneWhenItMovesUp()
    {
        Assert.Equal("b\n\na\n", Moved("a\n\nb", 2, up: true));
    }

    [Fact]
    public void DuplicateBlocksAndLines()
    {
        var duplicated = NoteBlockMoves.Duplicate(NoteDocument.Split("1. a\n2. b\n"), 0)!;
        Assert.Equal("1. a\n2. a\n3. b\n", NoteDocument.Join(duplicated.Blocks));
        Assert.Equal(1, duplicated.Index);

        Assert.Equal("p\n\np\n", NoteDocument.Join(NoteBlockMoves.Duplicate(NoteDocument.Split("p"), 0)!.Blocks));
        Assert.Equal("um\ndois\ndois\ntrês", NoteBlockMoves.DuplicateLine("um\ndois\ntrês", 5, out var caret));
        Assert.Equal(10, caret);
        Assert.Equal("um\num", NoteBlockMoves.DuplicateLine("um", 0, out _));
    }

    [Theory]
    [InlineData("#### Quatro\n", 4)]
    [InlineData("##### Cinco\n", 5)]
    [InlineData("###### Seis\n", 6)]
    public void HeadingsFourToSixAreBlocksAndRoundTrip(string md, int level)
    {
        var blocks = NoteDocument.Split(md);
        Assert.Equal(NoteBlockKind.Heading, blocks[0].Kind);
        Assert.Equal(level, blocks[0].HeadingLevel);
        Assert.Equal(md, NoteDocument.Join(blocks));
        Assert.Equal(md.Replace(md[(level + 1)..^1], "Outro"), NoteDocument.WithText(blocks[0], "Outro").Source);
    }

    [Fact]
    public void SevenHashesStayAParagraph() => Assert.Equal(NoteBlockKind.Paragraph, NoteDocument.Split("####### x")[0].Kind);

    [Theory]
    [InlineData("####", 4)]
    [InlineData("#####", 5)]
    [InlineData("######", 6)]
    public void TypingFourToSixHashesAndASpaceMakesTheHeading(string trigger, int level)
    {
        // No editor de painel único o texto é a verdade: «#### » já é, por si, um título de nível 4 (sem conversão).
        var typed = NoteEditorEngine.Type("", 0, 0, trigger + " ");
        var line = LiveMarkdown.Classify(typed.Text, null).Line;
        Assert.Equal(LiveLineKind.Heading, line.Kind);
        Assert.Equal(level, line.Level);
        Assert.Equal(NoteBlockKind.Heading, NoteDocument.Split(typed.Text + "x")[0].Kind);
    }

    [Fact]
    public void ToggleHeadingAcceptsLevelsUpToSix()
    {
        Assert.Equal("##### a", MarkdownEditing.ToggleHeading("a", 0, 0, 5).Text);
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownEditing.ToggleHeading("a", 0, 0, 7));
    }

    [Theory]
    [InlineData("", 0, "\"", "«")]
    [InlineData("disse ", 6, "\"", "disse «")]
    [InlineData("disse «olá", 10, "\"", "disse «olá»")]
    [InlineData("d", 1, "'", "d’")]
    [InlineData("um ", 3, "'", "um ‘")]
    [InlineData("a -", 3, "-", "a –")]
    [InlineData("a –", 3, "-", "a —")]
    public void SmartTypographyRules(string text, int caret, string typed, string expected) =>
        Assert.Equal(expected, SmartTypography.OnInput(text, caret, 0, typed)!.Text);

    [Theory]
    [InlineData("-", 1, "-")]
    [InlineData("  -", 3, "-")]
    [InlineData("`a -", 4, "-")]
    [InlineData("`x", 2, "\"")]
    [InlineData("a", 1, "x")]
    public void SmartTypographyLeavesListsRulesAndCodeAlone(string text, int caret, string typed) =>
        Assert.Null(SmartTypography.OnInput(text, caret, 0, typed));

    [Fact]
    public void HtmlExportIsStaticEscapedAndSelfContained()
    {
        var html = NoteHtmlExport.Render("<Título & \"x\">",
            "# Um\n\ntexto **forte** <script>alert(1)</script> [ok](https://exemplo.test/?a=1&b=2) [mau](javascript:alert(1))\n\n"
            + "- a\n  - b\n- [x] feito\n\n> citação\n\n```html\n<b>código</b>\n```\n\n| c1 | c2 |\n|:-:|--:|\n| <i>x</i> | 2 |\n\n---\n\n![logótipo](pv-doc:0123abcd)\n");

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("Content-Security-Policy\" content=\"default-src 'none'; img-src data:", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:alert(1)\"", html);
        Assert.Contains("<title>&lt;Título &amp; &quot;x&quot;&gt;</title>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("<strong>forte</strong>", html);
        Assert.Contains("<a href=\"https://exemplo.test/?a=1&amp;b=2\" rel=\"noopener noreferrer\">ok</a>", html);
        Assert.Contains("<h1>Um</h1>", html);
        Assert.Contains("<ul>\n<li>a<ul>\n<li>b</li></ul>", html);
        Assert.Contains("☑", html);
        Assert.Contains("<blockquote>\n<p>citação</p>\n</blockquote>", html);
        Assert.Contains("<pre><code class=\"language-html\">&lt;b&gt;código&lt;/b&gt;</code></pre>", html);
        Assert.Contains("<th style=\"text-align:center\">c1</th>", html);
        Assert.Contains("<td style=\"text-align:center\">&lt;i&gt;x&lt;/i&gt;</td>", html);
        Assert.Contains("<hr>", html);
        Assert.Contains("<span class=\"image\">[logótipo]</span>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain(" on", html.Replace(" only", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void HtmlExportEmbedsImagesOnlyThroughTheResolverAndOnlyKnownTypes()
    {
        const string md = "![a](pv-doc:img1) ![b](pv-doc:img2)";
        var html = NoteHtmlExport.Render("n", md, id => id == "img1" ? new NoteHtmlImage("image/png", [1, 2, 3]) : new NoteHtmlImage("text/html", [1]));
        Assert.Contains("<img alt=\"a\" src=\"data:image/png;base64,AQID\">", html);
        Assert.Contains("<span class=\"image\">[b]</span>", html);
        Assert.Equal(["img1", "img2"], NoteHtmlExport.ImageReferences(md + " ![c](pv-doc:img1)"));
    }
}
