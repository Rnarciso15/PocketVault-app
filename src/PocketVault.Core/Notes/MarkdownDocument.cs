// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

public enum MarkdownBlockKind { Paragraph, Heading, BulletItem, NumberedItem, CodeBlock }

public enum MarkdownInlineKind { Text, Bold, Italic, Code, Strike, Link }

/// <summary>
/// A run of text inside a block, already classified for rendering.
/// </summary>
/// <remarks>
/// <see cref="Open"/> + <see cref="Text"/> + <see cref="Close"/> is always the exact source slice, so a
/// view can draw the markers (greyed, in the active element) or hide them (everywhere else) without
/// ever disagreeing with the text it sits on. <see cref="Url"/> is only set for a <c>Link</c>, and only
/// for http, https and mailto targets; any other target stays literal text.
/// </remarks>
public sealed record MarkdownInline(MarkdownInlineKind Kind, string Text, string? Url = null, string Open = "", string Close = "");

/// <summary>
/// One block. <see cref="Inlines"/> is empty for a code block, whose text is
/// <see cref="Code"/> verbatim — code is never re-interpreted as Markdown.
/// </summary>
public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    IReadOnlyList<MarkdownInline> Inlines,
    int HeadingLevel = 0,
    string? Language = null,
    string Code = "");

/// <summary>
/// A deliberately small Markdown reader: headings, lists, emphasis, inline code and fenced
/// code blocks.
/// </summary>
/// <remarks>
/// Hand-written on purpose: a full CommonMark implementation brings HTML passthrough, a rendering
/// surface the note editor must not interpret. What is not recognised stays literal text.
/// </remarks>
public static class MarkdownDocument
{
    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        var blocks = new List<MarkdownBlock>();
        if (string.IsNullOrEmpty(markdown)) return blocks;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraph = new List<string>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                Flush(paragraph, blocks);
                var language = trimmed[3..].Trim();
                var code = new List<string>();
                i++;
                // An unclosed fence runs to the end of the note instead of being discarded.
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    code.Add(lines[i++]);
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.CodeBlock, [],
                    Language: string.IsNullOrWhiteSpace(language) ? null : language.ToLowerInvariant(),
                    Code: string.Join("\n", code)));
                continue;
            }

            if (trimmed.Length == 0) { Flush(paragraph, blocks); continue; }

            var heading = HeadingLevel(trimmed);
            if (heading > 0)
            {
                Flush(paragraph, blocks);
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, ParseInlines(trimmed[(heading + 1)..].Trim()), heading));
                continue;
            }

            if (trimmed.Length > 1 && (trimmed[0] is '-' or '*') && trimmed[1] == ' ')
            {
                Flush(paragraph, blocks);
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.BulletItem, ParseInlines(trimmed[2..].Trim())));
                continue;
            }

            var numbered = NumberedItemContent(trimmed);
            if (numbered is not null)
            {
                Flush(paragraph, blocks);
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.NumberedItem, ParseInlines(numbered)));
                continue;
            }

            paragraph.Add(trimmed);
        }

        Flush(paragraph, blocks);
        return blocks;
    }

    /// <summary>Inline spans. Unclosed markers stay literal rather than swallowing the rest.</summary>
    public static IReadOnlyList<MarkdownInline> ParseInlines(string text)
    {
        var inlines = new List<MarkdownInline>();
        if (string.IsNullOrEmpty(text)) return inlines;

        var plain = new System.Text.StringBuilder();
        var index = 0;
        while (index < text.Length)
        {
            if (text[index] == '[' && TryLink(text, index, out var link, out var length))
            {
                if (plain.Length > 0) { inlines.Add(new MarkdownInline(MarkdownInlineKind.Text, plain.ToString())); plain.Clear(); }
                inlines.Add(link);
                index += length;
                continue;
            }

            var (kind, marker) = MarkerAt(text, index);
            if (kind is null) { plain.Append(text[index++]); continue; }

            var close = text.IndexOf(marker, index + marker.Length, StringComparison.Ordinal);
            if (close < 0) { plain.Append(text[index++]); continue; }

            var inner = text[(index + marker.Length)..close];
            if (inner.Length == 0) { plain.Append(text[index++]); continue; }

            if (plain.Length > 0) { inlines.Add(new MarkdownInline(MarkdownInlineKind.Text, plain.ToString())); plain.Clear(); }
            inlines.Add(new MarkdownInline(kind.Value, inner, null, marker, marker));
            index = close + marker.Length;
        }

        if (plain.Length > 0) inlines.Add(new MarkdownInline(MarkdownInlineKind.Text, plain.ToString()));
        return inlines;
    }

    /// <summary>
    /// <c>[texto](endereço)</c> numa só linha. Só vira ligação com http, https ou mailto e texto não vazio:
    /// o resto fica como o utilizador o escreveu, que é o lado seguro de falhar.
    /// </summary>
    private static bool TryLink(string text, int index, out MarkdownInline link, out int length)
    {
        link = null!;
        length = 0;
        var labelEnd = text.IndexOf(']', index + 1);
        if (labelEnd < 0 || labelEnd == index + 1) return false;
        if (labelEnd + 1 >= text.Length || text[labelEnd + 1] != '(') return false;
        var label = text.AsSpan(index + 1, labelEnd - index - 1);
        if (label.IndexOfAny("[]\r\n") >= 0) return false;
        var urlEnd = text.IndexOf(')', labelEnd + 2);
        if (urlEnd < 0) return false;
        var url = text[(labelEnd + 2)..urlEnd];
        if (url.Contains('(') || !MarkdownEditing.IsSafeLinkTarget(url)) return false;

        length = urlEnd + 1 - index;
        link = new MarkdownInline(MarkdownInlineKind.Link, label.ToString(), url, "[", "](" + url + ")");
        return true;
    }

    private static (MarkdownInlineKind? Kind, string Marker) MarkerAt(string text, int index)
    {
        if (text[index] == '`') return (MarkdownInlineKind.Code, "`");
        if (text[index] == '~' && index + 1 < text.Length && text[index + 1] == '~') return (MarkdownInlineKind.Strike, "~~");
        if (text[index] == '*' && index + 1 < text.Length && text[index + 1] == '*') return (MarkdownInlineKind.Bold, "**");
        if (text[index] is '*' or '_') return (MarkdownInlineKind.Italic, text[index].ToString());
        return (null, "");
    }

    private static int HeadingLevel(string trimmed)
    {
        var level = 0;
        while (level < trimmed.Length && trimmed[level] == '#') level++;
        return level is > 0 and <= 6 && level < trimmed.Length && trimmed[level] == ' ' ? level : 0;
    }

    private static string? NumberedItemContent(string trimmed)
    {
        var digits = 0;
        while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits])) digits++;
        if (digits == 0 || digits + 1 >= trimmed.Length) return null;
        return trimmed[digits] == '.' && trimmed[digits + 1] == ' ' ? trimmed[(digits + 2)..].Trim() : null;
    }

    private static void Flush(List<string> paragraph, List<MarkdownBlock> blocks)
    {
        if (paragraph.Count == 0) return;
        blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, ParseInlines(string.Join(" ", paragraph))));
        paragraph.Clear();
    }
}
