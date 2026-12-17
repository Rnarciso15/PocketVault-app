// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>As operações puras do editor de painel único. Texto sintético.</summary>
public sealed class NoteEditorEngineTests
{
    [Fact]
    public void TypingReplacesTheSelectionAndMovesTheCaret()
    {
        var edit = NoteEditorEngine.Type("olá mundo", 4, 5, "PT");
        Assert.Equal("olá PT", edit.Text);
        Assert.Equal(6, edit.SelectionStart);
        Assert.Equal(0, edit.SelectionLength);
    }

    [Fact]
    public void ABracketTriggerPlusSpaceBecomesATask()
    {
        var edit = NoteEditorEngine.Type("[]", 2, 0, " ");
        Assert.Equal("- [ ] ", edit.Text);
        Assert.Equal(6, edit.SelectionStart);
    }

    [Fact]
    public void TheTaskTriggerIsIgnoredInsideACodeFence()
    {
        var edit = NoteEditorEngine.Type("```\n[]", 6, 0, " ");
        Assert.Equal("```\n[] ", edit.Text);
    }

    [Fact]
    public void TypedLineBreaksUseTheNoteTerminator()
    {
        Assert.Equal("a\r\nb\r\nc", NoteEditorEngine.Type("a\r\nb", 4, 0, "\nc").Text.Replace("b\r\nc", "b\r\nc"));
        Assert.Equal("x\r\ny", NoteEditorEngine.Type("a\r\n", 0, 1, "x\ny").Text.Replace("x\r\ny\r\n", "x\r\ny"));
    }

    [Fact]
    public void BackspaceRemovesOneTextElementNotAHalfOfASurrogatePair()
    {
        var edit = NoteEditorEngine.Backspace("a😀", 3, 0)!;
        Assert.Equal("a", edit.Text);
        Assert.Equal(1, edit.SelectionStart);
        Assert.Equal("é", NoteEditorEngine.Backspace("éé", 3, 0)!.Text);
    }

    [Fact]
    public void BackspaceAtTheStartOfALineJoinsItWithThePreviousOneEvenWithCrLf()
    {
        Assert.Equal("ab", NoteEditorEngine.Backspace("a\r\nb", 3, 0)!.Text);
        Assert.Equal("ab", NoteEditorEngine.Backspace("a\nb", 2, 0)!.Text);
        Assert.Null(NoteEditorEngine.Backspace("abc", 0, 0));
    }

    [Theory]
    [InlineData("- item", 2, "item")]
    [InlineData("- [ ] tarefa", 6, "tarefa")]
    [InlineData("1. passo", 3, "passo")]
    [InlineData("## título", 3, "título")]
    [InlineData("> citação", 2, "citação")]
    public void BackspaceAtTheEndOfAMarkerRemovesTheMarker(string line, int caret, string expected)
    {
        var edit = NoteEditorEngine.Backspace(line, caret, 0)!;
        Assert.Equal(expected, edit.Text);
        Assert.Equal(0, edit.SelectionStart);
    }

    [Fact]
    public void BackspaceAtTheMarkerOfANestedItemOnlyOutdents()
    {
        var edit = NoteEditorEngine.Backspace("  - filho", 4, 0)!;
        Assert.Equal("- filho", edit.Text);
        Assert.Equal(2, edit.SelectionStart);
    }

    [Fact]
    public void BackspaceInsideACodeFenceNeverTouchesWhatLooksLikeAMarker()
    {
        var edit = NoteEditorEngine.Backspace("```\n- x", 6, 0)!;
        Assert.Equal("```\n-x", edit.Text);
    }

    [Fact]
    public void CtrlBackspaceAndCtrlDeleteRemoveWholeWordsInsideTheLine()
    {
        Assert.Equal("um dois ", NoteEditorEngine.Backspace("um dois três", 12, 0, word: true)!.Text);
        Assert.Equal("um três", NoteEditorEngine.Delete("um dois três", 2, 0, word: true)!.Text);
    }

    [Fact]
    public void DeleteJoinsLinesAndStopsAtTheEnd()
    {
        Assert.Equal("ab", NoteEditorEngine.Delete("a\r\nb", 1, 0)!.Text);
        Assert.Null(NoteEditorEngine.Delete("abc", 3, 0));
    }

    [Fact]
    public void EnterContinuesListsTasksAndQuotesAndEndsEmptyItems()
    {
        Assert.Equal("- a\n- ", NoteEditorEngine.Enter("- a", 3, 0).Text);
        Assert.Equal("1. a\n2. ", NoteEditorEngine.Enter("1. a", 4, 0).Text);
        Assert.Equal("- [x] a\n- [ ] ", NoteEditorEngine.Enter("- [x] a", 7, 0).Text);
        Assert.Equal("", NoteEditorEngine.Enter("- ", 2, 0).Text);
    }

    [Fact]
    public void EnterOnPlainTextBreaksTheLineWithTheNoteTerminator()
    {
        Assert.Equal("ab\r\ncd\r\n", NoteEditorEngine.Enter("abcd\r\n", 2, 0).Text.Replace("ab\r\ncd\r\n", "ab\r\ncd\r\n"));
        Assert.Equal("ab\r\ncd\r\n", NoteEditorEngine.Enter("abcd\r\n", 2, 0).Text);
    }

    [Fact]
    public void TabIndentsListItemsAndLeavesOtherTextToTheFocus()
    {
        Assert.Equal("  - b", NoteEditorEngine.Tab("- a\n- b", 6, 0, outdent: false) is { } e ? e.Text.Split('\n')[1] : null);
        Assert.Null(NoteEditorEngine.Tab("texto simples", 3, 0, outdent: false));
    }

    private const string Table3 = "| A | B |\n| --- | --- |\n| 1 | 2 |";

    [Fact]
    public void TabInATableMovesToTheNextCellSelectingItsContent()
    {
        var edit = NoteEditorEngine.Tab(Table3, 2, 0, outdent: false)!;
        Assert.Equal("B", edit.Text.Substring(edit.SelectionStart, edit.SelectionLength));
    }

    [Fact]
    public void TabInTheLastCellAddsARow()
    {
        var edit = NoteEditorEngine.Tab(Table3, Table3.Length - 2, 0, outdent: false)!;
        Assert.Equal(Table3 + "\n|  |  |", edit.Text);
    }

    [Fact]
    public void ShiftTabInTheFirstCellDoesNothing()
    {
        Assert.Null(NoteEditorEngine.Tab(Table3, 2, 0, outdent: true));
    }

    [Fact]
    public void EnterInATableMovesDownTheSameColumnAndLeavesFromTheLastRow()
    {
        var down = NoteEditorEngine.Enter(Table3, 2, 0);
        Assert.Equal("1", down.Text.Substring(down.SelectionStart, down.SelectionLength));
        var leave = NoteEditorEngine.Enter(Table3, Table3.Length - 2, 0);
        Assert.Equal(Table3 + "\n", leave.Text);
        Assert.Equal(Table3.Length + 1, leave.SelectionStart);
    }

    [Fact]
    public void ATableWithRaggedRowsIsPlainText()
    {
        Assert.Null(NoteEditorEngine.TableAt("| A | B |\n| --- |\n| 1 |", 2));
    }

    [Theory]
    [InlineData("row-below", 4)]
    [InlineData("row-above", 4)]
    [InlineData("delete-row", 2)]
    [InlineData("col-right", 3)]
    public void TableActionsRewriteTheTableInCanonicalForm(string action, int expectedLines)
    {
        var edit = NoteEditorEngine.Table(Table3, Table3.Length - 2, 0, action)!;
        Assert.Equal(expectedLines, edit.Text.Split('\n').Length);
        Assert.NotNull(MarkdownTable.TryParse(edit.Text));
    }

    [Fact]
    public void TheHeaderRowCannotBeDeletedAndAlignmentChangesTheDelimiter()
    {
        Assert.Null(NoteEditorEngine.Table(Table3, 2, 0, "delete-row"));
        var aligned = NoteEditorEngine.Table(Table3, 2, 0, "align-center")!;
        Assert.Contains(":-:", aligned.Text);
    }

    [Fact]
    public void InsertTableAddsAThreeByThreeTable()
    {
        var edit = NoteEditorEngine.Table("", 0, 0, "insert")!;
        Assert.NotNull(NoteEditorEngine.TableAt(edit.Text, edit.SelectionStart));
    }

    [Fact]
    public void MoveBlockSwapsParagraphsAndKeepsTheCaretInTheMovedOne()
    {
        var edit = NoteEditorEngine.MoveBlock("um\n\ndois\n", 7, 0, up: true)!;
        Assert.StartsWith("dois", edit.Text);
        Assert.InRange(edit.SelectionStart, 0, 4);
        Assert.Null(NoteEditorEngine.MoveBlock("um\n\ndois\n", 1, 0, up: true));
    }

    [Fact]
    public void DuplicateRepeatsABlockOrALineOfCode()
    {
        Assert.Equal("- a\n- a\n", NoteEditorEngine.Duplicate("- a\n", 1, 0)!.Text);
        var code = NoteEditorEngine.Duplicate("```\nx = 1\ny\n```\n", 6, 0)!;
        Assert.Equal("```\nx = 1\nx = 1\ny\n```\n", code.Text);
    }

    [Fact]
    public void ACodeBlockCarriesTheChosenLanguageAndTextIsDefault()
    {
        Assert.Equal("```csharp\nx\n```", NoteEditorEngine.InsertCodeBlock("x", 0, 1, "csharp").Text);
        Assert.StartsWith("```\n", NoteEditorEngine.InsertCodeBlock("x", 0, 1, "text").Text);
    }

    [Fact]
    public void PastingASafeUrlOverASelectionCreatesALinkAndAnythingElseIsPlainText()
    {
        Assert.Equal("[site](https://exemplo.pt)", NoteEditorEngine.Paste("site", 0, 4, "https://exemplo.pt").Text);
        Assert.Equal("javascript:x", NoteEditorEngine.Paste("site", 0, 4, "javascript:x").Text);
    }
}
