// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

public enum MarkdownInlineStyle
{
    Bold,
    Italic,
    InlineCode
}

public sealed record MarkdownInlineEdit(string Text, int SelectionStart, int SelectionLength);

/// <summary>Aplica marcadores apenas à seleção indicada, devolvendo a seleção editável.</summary>
public static class NoteInlineEditor
{
    public static MarkdownInlineEdit Apply(string text, int selectionStart, int selectionLength, MarkdownInlineStyle style)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (selectionStart < 0 || selectionStart > text.Length)
            throw new ArgumentOutOfRangeException(nameof(selectionStart));
        if (selectionLength < 0 || selectionLength > text.Length - selectionStart)
            throw new ArgumentOutOfRangeException(nameof(selectionLength));

        var marker = style switch
        {
            MarkdownInlineStyle.Bold => "**",
            MarkdownInlineStyle.Italic => "*",
            MarkdownInlineStyle.InlineCode => "`",
            _ => throw new ArgumentOutOfRangeException(nameof(style))
        };
        // O leitor atual não suporta cercas maiores nem ênfase aninhada.
        // Conservar a seleção evita criar marcadores que mudem o conteúdo desenhado.
        var delimiter = marker[0];
        if (text.AsSpan(selectionStart, selectionLength).Contains(delimiter)
            || (selectionStart > 0 && text[selectionStart - 1] == delimiter)
            || (selectionStart + selectionLength < text.Length && text[selectionStart + selectionLength] == delimiter))
            return new MarkdownInlineEdit(text, selectionStart, selectionLength);
        var edited = text.Insert(selectionStart + selectionLength, marker).Insert(selectionStart, marker);
        return new MarkdownInlineEdit(edited, selectionStart + marker.Length, selectionLength);
    }
}
