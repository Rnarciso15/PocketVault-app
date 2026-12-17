// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

public sealed class NoteInlineEditorTests
{
    [Theory]
    [InlineData(MarkdownInlineStyle.Bold, "antes **meio** depois", 8)]
    [InlineData(MarkdownInlineStyle.Italic, "antes *meio* depois", 7)]
    [InlineData(MarkdownInlineStyle.InlineCode, "antes `meio` depois", 7)]
    public void FormattingWrapsOnlyTheSelection(MarkdownInlineStyle style, string expected, int start)
    {
        var edit = NoteInlineEditor.Apply("antes meio depois", 6, 4, style);

        Assert.Equal(expected, edit.Text);
        Assert.Equal(start, edit.SelectionStart);
        Assert.Equal(4, edit.SelectionLength);
    }

    [Theory]
    [InlineData(MarkdownInlineStyle.Bold, "antes ****depois", 8)]
    [InlineData(MarkdownInlineStyle.Italic, "antes **depois", 7)]
    [InlineData(MarkdownInlineStyle.InlineCode, "antes ``depois", 7)]
    public void EmptySelectionLeavesTheCursorBetweenTheMarkers(MarkdownInlineStyle style, string expected, int start)
    {
        var edit = NoteInlineEditor.Apply("antes depois", 6, 0, style);

        Assert.Equal(expected, edit.Text);
        Assert.Equal(start, edit.SelectionStart);
        Assert.Equal(0, edit.SelectionLength);
    }

    [Theory]
    [InlineData("", 0, 0, "****", 2, 0)]
    [InlineData("abc", 0, 3, "**abc**", 2, 3)]
    [InlineData("abc", 0, 0, "****abc", 2, 0)]
    [InlineData("abc", 3, 0, "abc****", 5, 0)]
    [InlineData("linha\r\ntexto", 7, 5, "linha\r\n**texto**", 9, 5)]
    public void SelectionBoundariesKeepSurroundingText(string text, int start, int length, string expected, int newStart, int newLength)
    {
        var edit = NoteInlineEditor.Apply(text, start, length, MarkdownInlineStyle.Bold);

        Assert.Equal(expected, edit.Text);
        Assert.Equal(newStart, edit.SelectionStart);
        Assert.Equal(newLength, edit.SelectionLength);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(4, 0)]
    [InlineData(0, -1)]
    [InlineData(2, 2)]
    [InlineData(1, int.MaxValue)]
    public void InvalidSelectionIsRejectedBeforeEditing(int start, int length)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NoteInlineEditor.Apply("abc", start, length, MarkdownInlineStyle.Bold));
    }

    [Fact]
    public void UnknownStyleIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NoteInlineEditor.Apply("abc", 0, 3, (MarkdownInlineStyle)99));
    }

    [Theory]
    [InlineData("a*b", MarkdownInlineStyle.Bold)]
    [InlineData("a*b", MarkdownInlineStyle.Italic)]
    [InlineData("a`b", MarkdownInlineStyle.InlineCode)]
    public void DelimitersUnsupportedByTheRendererLeaveTheSelectionUnchanged(string selected, MarkdownInlineStyle style)
    {
        var edit = NoteInlineEditor.Apply(selected, 0, selected.Length, style);

        Assert.Equal(selected, edit.Text);
        Assert.Equal(0, edit.SelectionStart);
        Assert.Equal(selected.Length, edit.SelectionLength);
    }

    [Theory]
    [InlineData("*word*", MarkdownInlineStyle.Bold)]
    [InlineData("*word*", MarkdownInlineStyle.Italic)]
    [InlineData("`word`", MarkdownInlineStyle.InlineCode)]
    public void FormattingAtADelimiterBoundaryDoesNotCreateNestedMarkers(string text, MarkdownInlineStyle style)
    {
        var edit = NoteInlineEditor.Apply(text, 1, 4, style);

        Assert.Equal(text, edit.Text);
        Assert.Equal(1, edit.SelectionStart);
        Assert.Equal(4, edit.SelectionLength);
    }
}
