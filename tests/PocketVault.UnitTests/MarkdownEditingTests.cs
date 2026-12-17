// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>
/// A lógica de edição de Markdown é pura: texto e seleção entram, texto e seleção saem. Os casos
/// escrevem-se com uma notação visual: «‸» é o cursor e «…» delimitam a seleção.
/// </summary>
public sealed class MarkdownEditingTests
{
    private static (string Text, int Start, int Length) Parse(string spec)
    {
        var open = spec.IndexOf('«');
        if (open >= 0)
        {
            var without = spec.Remove(open, 1);
            var close = without.IndexOf('»');
            Assert.True(close >= open, "Seleção sem fecho: " + spec);
            return (without.Remove(close, 1), open, close - open);
        }
        var caret = spec.IndexOf('‸');
        Assert.True(caret >= 0, "Sem cursor nem seleção: " + spec);
        return (spec.Remove(caret, 1), caret, 0);
    }

    private static string Render(MarkdownEdit edit) =>
        edit.SelectionLength == 0
            ? edit.Text.Insert(edit.SelectionStart, "‸")
            : edit.Text.Insert(edit.SelectionStart + edit.SelectionLength, "»").Insert(edit.SelectionStart, "«");

    private static string Run(string spec, Func<string, int, int, MarkdownEdit?> operation)
    {
        var (text, start, length) = Parse(spec);
        var edit = operation(text, start, length);
        return edit is null ? "<nulo>" : Render(edit);
    }

    private static string Inline(string spec, MarkdownInlineFormat format) =>
        Run(spec, (t, s, l) => MarkdownEditing.ToggleInline(t, s, l, format));

    [Theory]
    [InlineData("«hello» world", MarkdownInlineFormat.Bold, "**«hello»** world")]
    [InlineData("«hello» world", MarkdownInlineFormat.Italic, "*«hello»* world")]
    [InlineData("«hello» world", MarkdownInlineFormat.Strike, "~~«hello»~~ world")]
    [InlineData("«hello» world", MarkdownInlineFormat.Code, "`«hello»` world")]
    public void WrapsTheSelection(string spec, MarkdownInlineFormat format, string expected) =>
        Assert.Equal(expected, Inline(spec, format));

    [Theory]
    [InlineData("**«hello»** world", MarkdownInlineFormat.Bold, "«hello» world")]
    [InlineData("*«hello»* world", MarkdownInlineFormat.Italic, "«hello» world")]
    [InlineData("~~«hello»~~ world", MarkdownInlineFormat.Strike, "«hello» world")]
    [InlineData("`«hello»` world", MarkdownInlineFormat.Code, "«hello» world")]
    [InlineData("«**hello**» world", MarkdownInlineFormat.Bold, "«hello» world")]
    [InlineData("«*hello*» world", MarkdownInlineFormat.Italic, "«hello» world")]
    [InlineData("«~~hello~~» world", MarkdownInlineFormat.Strike, "«hello» world")]
    public void UnwrapsWhenAlreadyWrapped(string spec, MarkdownInlineFormat format, string expected) =>
        Assert.Equal(expected, Inline(spec, format));

    [Fact]
    public void WrapThenUnwrapIsTheIdentity()
    {
        var (text, start, length) = Parse("um «dois» três");
        var wrapped = MarkdownEditing.ToggleInline(text, start, length, MarkdownInlineFormat.Bold);
        var back = MarkdownEditing.ToggleInline(wrapped.Text, wrapped.SelectionStart, wrapped.SelectionLength, MarkdownInlineFormat.Bold);
        Assert.Equal(new MarkdownEdit(text, start, length), back);
    }

    [Theory]
    [InlineData("hel‸lo", "**hel‸lo**")]
    [InlineData("hello‸ world", "**hello‸** world")]
    [InlineData("hello ‸world", "hello **‸world**")]
    [InlineData("a ‸ b", "a **‸** b")]
    [InlineData("‸", "**‸**")]
    [InlineData("a😀‸b", "**a😀‸b**")]
    [InlineData("olá‸ 😀", "**olá‸** 😀")]
    public void WithoutSelectionWrapsTheWordUnderTheCursorOrOpensEmptyMarkers(string spec, string expected) =>
        Assert.Equal(expected, Inline(spec, MarkdownInlineFormat.Bold));

    [Fact]
    public void WithoutSelectionUnwrapsTheWordUnderTheCursor() =>
        Assert.Equal("hel‸lo", Inline("**hel‸lo**", MarkdownInlineFormat.Bold));

    [Fact]
    public void ItalicIsRefusedInsideBoldBecauseTheReaderCannotNestThem() =>
        Assert.Equal("**«x»**", Inline("**«x»**", MarkdownInlineFormat.Italic));

    [Theory]
    [InlineData(MarkdownInlineFormat.Bold, "*«x»*")]
    [InlineData(MarkdownInlineFormat.Italic, "**«x»**")]
    public void BoldItalicRunsAreToggledOneLevelAtATime(MarkdownInlineFormat format, string expected) =>
        Assert.Equal(expected, Inline("***«x»***", format));

    [Theory]
    [InlineData("«a`b»", MarkdownInlineFormat.Code)]
    [InlineData("«a*b»", MarkdownInlineFormat.Bold)]
    [InlineData("«a~b»", MarkdownInlineFormat.Strike)]
    public void RefusesWhenTheSelectionAlreadyContainsTheDelimiter(string spec, MarkdownInlineFormat format) =>
        Assert.Equal(spec, Inline(spec, format));

    [Fact]
    public void LeadingAndTrailingSpacesStayOutsideTheMarkers() =>
        Assert.Equal(" **«hi»** ", Inline("« hi »", MarkdownInlineFormat.Bold));

    [Fact]
    public void EachLineOfAMultiLineSelectionIsWrappedOnItsOwn() =>
        Assert.Equal("«**a**\n**b**»", Inline("«a\nb»", MarkdownInlineFormat.Bold));

    [Fact]
    public void MultiLineWrappingKeepsCrlfAndSkipsBlankLines() =>
        Assert.Equal("«**a**\r\n\r\n**b**»", Inline("«a\r\n\r\nb»", MarkdownInlineFormat.Bold));

    [Fact]
    public void MultiLineUnwrapNeedsEveryLineWrapped() =>
        Assert.Equal("«a\nb»", Inline("«**a**\n**b**»", MarkdownInlineFormat.Bold));

    [Fact]
    public void MultiLineWrapCompletesAPartiallyWrappedSelection() =>
        Assert.Equal("«**a**\n**b**»", Inline("«**a**\nb»", MarkdownInlineFormat.Bold));

    [Fact]
    public void OutOfRangeSelectionsThrow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownEditing.ToggleInline("abc", 4, 0, MarkdownInlineFormat.Bold));
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownEditing.ToggleInline("abc", 1, 3, MarkdownInlineFormat.Bold));
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownEditing.ToggleInline("abc", -1, 0, MarkdownInlineFormat.Bold));
        Assert.Throws<ArgumentNullException>(() => MarkdownEditing.ToggleInline(null!, 0, 0, MarkdownInlineFormat.Bold));
    }

    private static string Heading(string spec, int level) => Run(spec, (t, s, l) => MarkdownEditing.ToggleHeading(t, s, l, level));

    [Theory]
    [InlineData("‸Título", 1, "# ‸Título")]
    [InlineData("Tít‸ulo", 2, "## Tít‸ulo")]
    [InlineData("## Tít‸ulo", 2, "Tít‸ulo")]
    [InlineData("# a‸", 2, "## a‸")]
    [InlineData("### a‸", 1, "# a‸")]
    [InlineData("- a‸", 1, "# a‸")]
    [InlineData("> a‸", 3, "### a‸")]
    [InlineData("‸", 1, "# ‸")]
    [InlineData("«a\nb»", 1, "«# a\n# b»")]
    [InlineData("«a\n\nb»", 1, "«# a\n\n# b»")]
    [InlineData("«# a\nb»", 1, "«# a\n# b»")]
    [InlineData("«# a\n# b»", 1, "«a\nb»")]
    [InlineData("«a\r\nb»", 2, "«## a\r\n## b»")]
    [InlineData("x\n‸y\nz", 1, "x\n# ‸y\nz")]
    public void HeadingsApplyToEverySelectedLineAndToggleOrSwapLevel(string spec, int level, string expected) =>
        Assert.Equal(expected, Heading(spec, level));

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    // Desktop 2: os níveis passaram a ir até 6 (H4–H6 pedidos pelo proprietário); fora de 1–6 continua a recusar.
    public void HeadingLevelsAreOneToSix(int level) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownEditing.ToggleHeading("a", 0, 0, level));

    private static string Line(string spec, MarkdownLineFormat format) => Run(spec, (t, s, l) => MarkdownEditing.ToggleLine(t, s, l, format));

    [Theory]
    [InlineData("«a\nb»", MarkdownLineFormat.Bullet, "«- a\n- b»")]
    [InlineData("«- a\n- b»", MarkdownLineFormat.Bullet, "«a\nb»")]
    [InlineData("«a\nb\nc»", MarkdownLineFormat.Numbered, "«1. a\n2. b\n3. c»")]
    [InlineData("«1. a\n2. b»", MarkdownLineFormat.Numbered, "«a\nb»")]
    [InlineData("a‸", MarkdownLineFormat.Task, "- [ ] a‸")]
    [InlineData("- a‸", MarkdownLineFormat.Task, "- [ ] a‸")]
    [InlineData("- [x] a‸", MarkdownLineFormat.Task, "a‸")]
    [InlineData("«a\nb»", MarkdownLineFormat.Quote, "«> a\n> b»")]
    [InlineData("«> a\n> b»", MarkdownLineFormat.Quote, "«a\nb»")]
    [InlineData("«1. a\n2. b»", MarkdownLineFormat.Bullet, "«- a\n- b»")]
    [InlineData("# a‸", MarkdownLineFormat.Bullet, "- a‸")]
    [InlineData("  a‸", MarkdownLineFormat.Bullet, "  - a‸")]
    [InlineData("«  - a\n  - b»", MarkdownLineFormat.Bullet, "«  a\n  b»")]
    [InlineData("«a\r\nb»", MarkdownLineFormat.Bullet, "«- a\r\n- b»")]
    [InlineData("«a\n\nb»", MarkdownLineFormat.Bullet, "«- a\n\n- b»")]
    [InlineData("a\n‸", MarkdownLineFormat.Bullet, "a\n- ‸")]
    [InlineData("‸", MarkdownLineFormat.Numbered, "1. ‸")]
    [InlineData("«a\n  b\n  c\nd»", MarkdownLineFormat.Numbered, "«1. a\n  1. b\n  2. c\n2. d»")]
    [InlineData("«- 😀 a\n- b»", MarkdownLineFormat.Bullet, "«😀 a\nb»")]
    [InlineData("«a\n»b", MarkdownLineFormat.Bullet, "- «a»\nb")]
    [InlineData("«* a\n* b»", MarkdownLineFormat.Bullet, "«a\nb»")]
    [InlineData("«- [ ] a\n- [x] b»", MarkdownLineFormat.Task, "«a\nb»")]
    public void ListsAndQuotesApplyToEverySelectedLine(string spec, MarkdownLineFormat format, string expected) =>
        Assert.Equal(expected, Line(spec, format));

    [Fact]
    public void MixedSelectionsBecomeTheRequestedList() =>
        Assert.Equal("«- a\n- b\n- c»", Line("«- a\nb\n1. c»", MarkdownLineFormat.Bullet));

    private static string Enter(string spec) => Run(spec, MarkdownEditing.Enter);

    [Theory]
    [InlineData("- a‸", "- a\n- ‸")]
    [InlineData("* a‸", "* a\n* ‸")]
    [InlineData("- a‸b", "- a\n- ‸b")]
    [InlineData("  - a‸", "  - a\n  - ‸")]
    [InlineData("1. a‸", "1. a\n2. ‸")]
    [InlineData("9. a‸", "9. a\n10. ‸")]
    [InlineData("- [x] feito‸", "- [x] feito\n- [ ] ‸")]
    [InlineData("- [ ] a‸", "- [ ] a\n- [ ] ‸")]
    [InlineData("> q‸", "> q\n> ‸")]
    [InlineData("- 😀‸", "- 😀\n- ‸")]
    [InlineData("x\r\n- a‸", "x\r\n- a\r\n- ‸")]
    [InlineData("- a‸\n- b", "- a\n- ‸\n- b")]
    [InlineData("- a«b»", "- a\n- ‸")]
    public void EnterContinuesTheListOrQuote(string spec, string expected) => Assert.Equal(expected, Enter(spec));

    [Theory]
    [InlineData("- ‸", "‸")]
    [InlineData("1. ‸", "‸")]
    [InlineData("- [ ] ‸", "‸")]
    [InlineData("> ‸", "‸")]
    [InlineData("a\n- ‸", "a\n‸")]
    [InlineData("- a\n  - ‸", "- a\n- ‸")]
    public void EnterOnAnEmptyItemEndsTheListOrLeavesOneLevel(string spec, string expected) => Assert.Equal(expected, Enter(spec));

    [Fact]
    public void EnterRenumbersTheFollowingItemsOfTheSameLevel() =>
        Assert.Equal("1. a\n2. ‸\n3. b\n4. c", Enter("1. a‸\n2. b\n3. c"));

    [Fact]
    public void RenumberingSkipsNestedItemsAndStopsAtTheEndOfTheList() =>
        Assert.Equal("1. a\n2. ‸\n3. b\n  1. x\n4. c\n\n5. fora", Enter("1. a‸\n2. b\n  1. x\n3. c\n\n5. fora"));

    [Theory]
    [InlineData("abc‸")]
    [InlineData("# t‸")]
    [InlineData("‸- a")]
    [InlineData("-‸ a")]
    [InlineData("```\n- a‸\n```")]
    [InlineData("‸")]
    public void EnterElsewhereIsLeftToTheTextBox(string spec) => Assert.Equal("<nulo>", Enter(spec));

    private static string Tab(string spec, bool outdent) => Run(spec, (t, s, l) => MarkdownEditing.Indent(t, s, l, outdent));

    [Theory]
    [InlineData("- a\n- b‸", false, "- a\n  - b‸")]
    [InlineData("1. a\n2. b‸", false, "1. a\n   2. b‸")]
    [InlineData("- [ ] a\n- [ ] b‸", false, "- [ ] a\n  - [ ] b‸")]
    [InlineData("- a\n«- b\n- c»", false, "- a\n«  - b\n  - c»")]
    [InlineData("- a\n  - b‸", true, "- a\n- b‸")]
    [InlineData("1. a\n   2. b‸", true, "1. a\n2. b‸")]
    [InlineData("- a\n\t- b‸", true, "- a\n- b‸")]
    [InlineData("- a\n x‸", true, "<nulo>")]
    public void TabIndentsAndShiftTabOutdentsListItems(string spec, bool outdent, string expected) =>
        Assert.Equal(expected, Tab(spec, outdent));

    [Theory]
    [InlineData("- a‸", false)]
    [InlineData("texto‸", false)]
    [InlineData("texto‸", true)]
    [InlineData("- a‸", true)]
    [InlineData("‸", false)]
    public void TabLeavesFocusNavigationAloneWhenThereIsNothingToIndent(string spec, bool outdent) =>
        Assert.Equal("<nulo>", Tab(spec, outdent));

    [Theory]
    [InlineData("«texto»", "https://exemplo.test/a", "[texto](https://exemplo.test/a)‸")]
    [InlineData("a «b c» d", " http://exemplo.test \n", "a [b c](http://exemplo.test)‸ d")]
    [InlineData("«mail»", "mailto:eu@exemplo.test", "[mail](mailto:eu@exemplo.test)‸")]
    [InlineData("«x»", "https://exemplo.test/a_(b)", "[x](https://exemplo.test/a_%28b%29)‸")]
    public void PastingAnUrlOverASelectionMakesALink(string spec, string pasted, string expected) =>
        Assert.Equal(expected, Run(spec, (t, s, l) => MarkdownEditing.PasteUrl(t, s, l, pasted)));

    [Theory]
    [InlineData("‸", "https://exemplo.test")]
    [InlineData("«a»", "texto normal")]
    [InlineData("«a»", "javascript:alert(1)")]
    [InlineData("«a»", "https://exemplo.test/ a")]
    [InlineData("«a»", "ftp://exemplo.test")]
    [InlineData("«a\nb»", "https://exemplo.test")]
    [InlineData("«a]b»", "https://exemplo.test")]
    [InlineData("«a»", "")]
    public void OtherPastesAreLeftToTheTextBox(string spec, string pasted) =>
        Assert.Equal("<nulo>", Run(spec, (t, s, l) => MarkdownEditing.PasteUrl(t, s, l, pasted)));

    [Theory]
    [InlineData("«texto» fim", "[texto](«https://») fim")]
    [InlineData("tex‸to", "[texto](«https://»)")]
    [InlineData("‸", "[«texto»](https://)")]
    [InlineData("«https://exemplo.test»", "[‸](https://exemplo.test)")]
    [InlineData("[texto](https://exemplo.test)‸", "texto‸")]
    [InlineData("[te‸xto](https://exemplo.test) fim", "te‸xto fim")]
    public void TheLinkShortcutWrapsSelectsThePlaceholderOrUnwraps(string spec, string expected) =>
        Assert.Equal(expected, Run(spec, MarkdownEditing.InsertLink));

    [Theory]
    [InlineData("a‸", "```\n«a»\n```")]
    [InlineData("«a\nb»", "```\n«a\nb»\n```")]
    [InlineData("‸", "```\n‸\n```")]
    [InlineData("```\n«a»\n```", "«a»")]
    [InlineData("x\n```\n«a»\n```\ny", "x\n«a»\ny")]
    [InlineData("«a\r\nb»", "```\r\n«a\r\nb»\r\n```")]
    public void CodeBlocksWrapOrUnwrapWholeLines(string spec, string expected) =>
        Assert.Equal(expected, Run(spec, MarkdownEditing.ToggleCodeBlock));

    [Fact]
    public void TheTableIsInsertedAfterTheCurrentLineWithBlankLinesAround()
    {
        var edit = MarkdownEditing.InsertTable("abc\nseguinte", 3, 0);
        const string table = "| Coluna 1 | Coluna 2 | Coluna 3 |\n| --- | --- | --- |\n|   |   |   |\n|   |   |   |";
        Assert.Equal("abc\n\n" + table + "\n\nseguinte", edit.Text);
        Assert.Equal("Coluna 1", edit.Text.Substring(edit.SelectionStart, edit.SelectionLength));
    }

    [Fact]
    public void TheTableReplacesAnEmptyLine()
    {
        var edit = MarkdownEditing.InsertTable("", 0, 0);
        Assert.StartsWith("| Coluna 1 |", edit.Text);
        Assert.EndsWith("|   |   |   |\n\n", edit.Text);
    }

    [Fact]
    public void TheTableKeepsTheDocumentLineEnding()
    {
        var edit = MarkdownEditing.InsertTable("abc\r\nz", 0, 0);
        Assert.DoesNotContain("\n", edit.Text.Replace("\r\n", ""));
    }

    [Theory]
    [InlineData("abc‸", "abc\n\n---\n\n‸")]
    [InlineData("abc‸\nseguinte", "abc\n\n---\n\n‸seguinte")]
    [InlineData("‸", "---\n\n‸")]
    [InlineData("a\r\nb‸", "a\r\nb\r\n\r\n---\r\n\r\n‸")]
    public void TheRuleHasBlankLinesAroundIt(string spec, string expected) =>
        Assert.Equal(expected, Run(spec, MarkdownEditing.InsertRule));

    [Theory]
    [InlineData("- [ ] a", 0, "- [x] a")]
    [InlineData("- [x] a", 0, "- [ ] a")]
    [InlineData("- [X] a", 0, "- [ ] a")]
    [InlineData("t\n  * [ ] a\n", 1, "t\n  * [x] a\n")]
    [InlineData("x\r\n- [ ] a\r\n", 1, "x\r\n- [x] a\r\n")]
    public void TogglingATaskLineFlipsOnlyItsBox(string text, int line, string expected) =>
        Assert.Equal(expected, MarkdownEditing.ToggleTaskLine(text, line));

    [Theory]
    [InlineData("- a", 0)]
    [InlineData("- [ ] a", 1)]
    [InlineData("- [ ] a", -1)]
    public void TogglingALineThatIsNotATaskChangesNothing(string text, int line) =>
        Assert.Null(MarkdownEditing.ToggleTaskLine(text, line));

    [Fact]
    public void TheStateReflectsTheFormatUnderTheCursor()
    {
        var (text, start, length) = Parse("# um **ne‸grito** e ~~r~~ e `c` e [l](https://x.test)");
        var state = MarkdownEditing.StateAt(text, start, length);
        Assert.True(state.Bold);
        Assert.False(state.Italic);
        Assert.False(state.Strike);
        Assert.False(state.Code);
        Assert.False(state.Link);
        Assert.Equal(1, state.HeadingLevel);
        Assert.Null(state.Line);
    }

    [Theory]
    [InlineData("a *i‸* b", false, true)]
    [InlineData("a ***x‸*** b", true, true)]
    [InlineData("a «**b**» b", true, false)]
    public void TheStateSeesBoldAndItalicApart(string spec, bool bold, bool italic)
    {
        var (text, start, length) = Parse(spec);
        var state = MarkdownEditing.StateAt(text, start, length);
        Assert.Equal(bold, state.Bold);
        Assert.Equal(italic, state.Italic);
    }

    [Theory]
    [InlineData("~~a‸~~", "strike")]
    [InlineData("`a‸`", "code")]
    [InlineData("[a‸](https://x.test)", "link")]
    [InlineData("- a‸", "bullet")]
    [InlineData("3. a‸", "numbered")]
    [InlineData("- [ ] a‸", "task")]
    [InlineData("> a‸", "quote")]
    [InlineData("## a‸", "h2")]
    public void TheStateSeesEveryFormat(string spec, string what)
    {
        var (text, start, length) = Parse(spec);
        var state = MarkdownEditing.StateAt(text, start, length);
        Assert.True(what switch
        {
            "strike" => state.Strike,
            "code" => state.Code,
            "link" => state.Link,
            "bullet" => state.Line == MarkdownLineFormat.Bullet,
            "numbered" => state.Line == MarkdownLineFormat.Numbered,
            "task" => state.Line == MarkdownLineFormat.Task,
            "quote" => state.Line == MarkdownLineFormat.Quote,
            _ => state.HeadingLevel == 2
        });
    }

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("olá mundo", 2, 9)]
    [InlineData("# Título\n\n- item um\n1. dois", 4, 24)]
    [InlineData("a\r\nb", 2, 2)]
    [InlineData("😀 ok", 2, 4)]
    [InlineData("---\n***\n| a | b |", 2, 15)]
    [InlineData("- [ ] tarefa", 1, 12)]
    public void CountsIgnoreMarkdownDecorationButNotTheText(string text, int words, int characters)
    {
        var stats = MarkdownEditing.Count(text);
        Assert.Equal(words, stats.Words);
        Assert.Equal(characters, stats.Characters);
    }

    [Fact]
    public void RandomHostileInputsNeverThrowAndNeverLoseAnyOrdinaryCharacter()
    {
        var random = new Random(20261111);
        var alphabet = new[] { "a", "b", " ", "\n", "\r\n", "*", "**", "`", "~~", "- ", "1. ", "[ ] ", "> ", "# ", "[", "](", ")", "😀", "é", "```", "|", "\t" };
        for (var i = 0; i < 400; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(0, 24)).Select(_ => alphabet[random.Next(alphabet.Length)]));
            var start = random.Next(0, text.Length + 1);
            var length = random.Next(0, text.Length - start + 1);
            foreach (var format in Enum.GetValues<MarkdownInlineFormat>())
                AssertLossless(text, MarkdownEditing.ToggleInline(text, start, length, format));
            AssertLossless(text, MarkdownEditing.ToggleHeading(text, start, length, 1 + i % 3));
            foreach (var format in Enum.GetValues<MarkdownLineFormat>())
                AssertLossless(text, MarkdownEditing.ToggleLine(text, start, length, format));
            if (MarkdownEditing.Enter(text, start, length) is { } entered) AssertInRange(entered);
            if (MarkdownEditing.Indent(text, start, length, i % 2 == 0) is { } tabbed) AssertInRange(tabbed);
            AssertInRange(MarkdownEditing.ToggleCodeBlock(text, start, length));
            AssertInRange(MarkdownEditing.InsertLink(text, start, length));
            AssertInRange(MarkdownEditing.InsertTable(text, start, length));
            AssertInRange(MarkdownEditing.InsertRule(text, start, length));
            _ = MarkdownEditing.StateAt(text, start, length);
            _ = MarkdownEditing.Count(text);
        }
    }

    /// <summary>Uma operação de formatação só acrescenta ou retira marcadores: as letras ficam todas.</summary>
    private static void AssertLossless(string before, MarkdownEdit after)
    {
        AssertInRange(after);
        static string Letters(string value) => new(value.Where(char.IsLetter).ToArray());
        Assert.Equal(Letters(before), Letters(after.Text));
    }

    private static void AssertInRange(MarkdownEdit edit)
    {
        Assert.InRange(edit.SelectionStart, 0, edit.Text.Length);
        Assert.InRange(edit.SelectionLength, 0, edit.Text.Length - edit.SelectionStart);
    }
}
