// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>
/// The Markdown reader and the code highlighter. Both are small and both fail quietly if wrong:
/// a note that renders slightly differently is not an exception, it is a note that lost content.
/// </summary>
public sealed class NoteMarkdownTests
{
    [Fact]
    public void HeadingsListsAndParagraphsAreRecognised()
    {
        var blocks = MarkdownDocument.Parse("# Título\n\nUm parágrafo.\n\n- primeiro\n- segundo\n\n1. um\n2. dois");

        Assert.Equal(MarkdownBlockKind.Heading, blocks[0].Kind);
        Assert.Equal(1, blocks[0].HeadingLevel);
        Assert.Equal("Título", blocks[0].Inlines[0].Text);
        Assert.Equal(MarkdownBlockKind.Paragraph, blocks[1].Kind);
        Assert.Equal(MarkdownBlockKind.BulletItem, blocks[2].Kind);
        Assert.Equal(MarkdownBlockKind.BulletItem, blocks[3].Kind);
        Assert.Equal(MarkdownBlockKind.NumberedItem, blocks[4].Kind);
        Assert.Equal("dois", blocks[5].Inlines[0].Text);
    }

    [Fact]
    public void AFencedBlockKeepsItsLanguageAndIsNeverReadAsMarkdown()
    {
        // The asterisks inside the fence are C#, not emphasis. Re-interpreting them would
        // silently corrupt the snippet someone pasted.
        var blocks = MarkdownDocument.Parse("```csharp\nvar x = a * b * c;\n// **não é bold**\n```");

        var code = Assert.Single(blocks);
        Assert.Equal(MarkdownBlockKind.CodeBlock, code.Kind);
        Assert.Equal("csharp", code.Language);
        Assert.Empty(code.Inlines);
        Assert.Contains("a * b * c", code.Code);
        Assert.Contains("**não é bold**", code.Code);
    }

    [Fact]
    public void AnUnclosedFenceKeepsItsContentInsteadOfDroppingIt()
    {
        var blocks = MarkdownDocument.Parse("texto\n\n```sql\nSELECT 1");

        Assert.Equal(MarkdownBlockKind.Paragraph, blocks[0].Kind);
        Assert.Equal(MarkdownBlockKind.CodeBlock, blocks[1].Kind);
        Assert.Equal("SELECT 1", blocks[1].Code);
    }

    [Theory]
    [InlineData("**forte**", MarkdownInlineKind.Bold, "forte")]
    [InlineData("*itálico*", MarkdownInlineKind.Italic, "itálico")]
    [InlineData("_itálico_", MarkdownInlineKind.Italic, "itálico")]
    [InlineData("`código`", MarkdownInlineKind.Code, "código")]
    public void EmphasisIsRecognised(string markdown, MarkdownInlineKind kind, string text)
    {
        var inline = Assert.Single(MarkdownDocument.ParseInlines(markdown));
        Assert.Equal(kind, inline.Kind);
        Assert.Equal(text, inline.Text);
    }

    [Fact]
    public void AnUnclosedMarkerStaysLiteralInsteadOfSwallowingTheLine()
    {
        var inlines = MarkdownDocument.ParseInlines("2 * 3 = 6 e depois texto");

        Assert.Single(inlines);
        Assert.Equal(MarkdownInlineKind.Text, inlines[0].Kind);
        Assert.Equal("2 * 3 = 6 e depois texto", inlines[0].Text);
    }

    [Fact]
    public void ParsingNeverLosesCharactersFromPlainText()
    {
        const string text = "Sem formatação nenhuma, com acentuação e pontuação: à, ç, ê!";
        var inlines = MarkdownDocument.ParseInlines(text);
        Assert.Equal(text, string.Concat(inlines.Select(i => i.Text)));
    }

    [Fact]
    public void EmptyInputIsAnEmptyDocumentAndNotAnError()
    {
        Assert.Empty(MarkdownDocument.Parse(null));
        Assert.Empty(MarkdownDocument.Parse(""));
        Assert.Empty(MarkdownDocument.ParseInlines(""));
    }

    [Fact]
    public void EveryLanguageTheUserCanPickResolvesToItself()
    {
        foreach (var language in CodeHighlighter.Languages)
            Assert.Equal(language.Id, CodeHighlighter.Resolve(language.Id).Id);
    }

    [Theory]
    [InlineData("cs", "csharp")]
    [InlineData("C#", "csharp")]
    [InlineData("kusto", "kql")]
    [InlineData("tsql", "sql")]
    [InlineData("ps1", "powershell")]
    [InlineData("html", "xml")]
    [InlineData("inventada", "text")]
    [InlineData(null, "text")]
    public void FenceLabelsResolveOrFallBackToPlainText(string? label, string expected)
        => Assert.Equal(expected, CodeHighlighter.Resolve(label).Id);

    [Fact]
    public void CSharpIsCaseSensitiveButSqlIsNot()
    {
        // `Public` is an identifier in C#; `SELECT` is the same word as `select` in SQL.
        Assert.DoesNotContain(CodeHighlighter.Tokenize("Public", "csharp"), t => t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(CodeHighlighter.Tokenize("public", "csharp"), t => t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(CodeHighlighter.Tokenize("SELECT", "sql"), t => t.Kind == CodeTokenKind.Keyword);
    }

    [Fact]
    public void CommentsStringsAndNumbersAreSeparated()
    {
        var tokens = CodeHighlighter.Tokenize("var n = 42; // nota\nvar s = \"texto\";", "csharp");

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("nota"));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.String && t.Text.Contains("texto"));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Number && t.Text == "42");
    }

    [Fact]
    public void AnUnterminatedStringStopsAtTheLineEnd()
    {
        // One stray quote must not turn the rest of the snippet into a string.
        var tokens = CodeHighlighter.Tokenize("var s = \"aberta\nvar n = 7;", "csharp");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Number && t.Text == "7");
    }

    [Fact]
    public void PowerShellVariablesAndKqlPipelinesAreColoured()
    {
        Assert.Contains(CodeHighlighter.Tokenize("$path = 'C:\\temp'", "powershell"), t => t.Kind == CodeTokenKind.Keyword && t.Text == "$path");
        Assert.Contains(CodeHighlighter.Tokenize("SecurityEvent | where EventID == 4625", "kql"), t => t.Kind == CodeTokenKind.Keyword && t.Text == "where");
    }

    [Fact]
    public void XmlTagsAndCommentsAreSeparated()
    {
        var tokens = CodeHighlighter.Tokenize("<!-- nota -->\n<item id=\"1\">texto</item>", "xml");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Comment);
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Tag && t.Text.StartsWith("<item"));
    }

    [Fact]
    public void JsonKeywordsAreRecognisedAndNothingIsLost()
    {
        const string json = "{ \"activo\": true, \"n\": 12.5, \"x\": null }";
        var tokens = CodeHighlighter.Tokenize(json, "json");

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "true");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "null");
        Assert.Equal(json, string.Concat(tokens.Select(t => t.Text)));
    }

    [Fact]
    public void HighlightingIsLosslessForEveryLanguage()
    {
        // The renderer draws tokens and nothing else, so a scanner that drops a character drops
        // it from the note. This is the property that matters most here.
        const string sample = "a\t<b> 'c' \"d\" /* e */ // f\n$g 1.5 -- h # i\n";
        foreach (var language in CodeHighlighter.Languages)
        {
            var tokens = CodeHighlighter.Tokenize(sample, language);
            Assert.Equal(sample, string.Concat(tokens.Select(t => t.Text)));
        }
    }

    [Fact]
    public void EmptyCodeIsNoTokens()
    {
        Assert.Empty(CodeHighlighter.Tokenize("", "csharp"));
        Assert.Empty(CodeHighlighter.Tokenize(null, "sql"));
    }
}
