// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;

namespace PocketVault.Core.Notes.Paste;

/// <summary>O estilo de um pedaço de texto colado. Só o que o editor sabe guardar em Markdown.</summary>
[Flags]
public enum PasteStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Strike = 4,
    Code = 8
}

/// <summary>Um pedaço de texto com um só estilo e, opcionalmente, uma ligação já validada.</summary>
public sealed record PasteRun(string Text, PasteStyle Style = PasteStyle.None, string? Url = null);

public enum PasteBlockKind { Paragraph, Heading, ListItem, Code, Rule, Table }

/// <summary>
/// Um bloco do documento intermédio: o que o HTML ou o RTF colado quer dizer, já sem nada executável.
/// </summary>
/// <remarks>
/// Os dois leitores (<see cref="HtmlPasteReader"/>, <see cref="RtfPasteReader"/>) produzem isto e um só
/// escritor (<see cref="PastedMarkdownWriter"/>) gera o Markdown — as regras de escape e de marcadores
/// estão num sítio só. Ligações chegam aqui só se <see cref="MarkdownEditing.CleanLinkTarget"/> as aceitou.
/// </remarks>
public sealed class PasteBlock
{
    public PasteBlockKind Kind { get; init; }
    /// <summary>Nível do título (1–6) ou profundidade da lista (0 = primeiro nível).</summary>
    public int Level { get; init; }
    public bool Ordered { get; init; }
    public int QuoteDepth { get; init; }
    public List<PasteRun> Runs { get; init; } = [];
    public string? Code { get; init; }
    public string? Language { get; init; }
    public List<List<List<PasteRun>>>? Rows { get; init; }
}

/// <summary>Escreve o documento intermédio como Markdown simples, com escape do que seria lido como marcador.</summary>
public static class PastedMarkdownWriter
{
    /// <summary>O Markdown do documento; texto vazio quando não sobrou nada.</summary>
    public static string Write(IReadOnlyList<PasteBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var output = new StringBuilder();
        PasteBlock? previous = null;
        var ordinals = new Dictionary<int, int>();
        bool? topOrdered = null;

        foreach (var block in blocks)
        {
            // Itens da mesma lista seguem-se sem linha em branco; tudo o resto separa-se por uma.
            // Mudar de lista com marcas para numerada (ou o contrário) no primeiro nível começa outra lista.
            var tight = previous is not null && previous.Kind == PasteBlockKind.ListItem && block.Kind == PasteBlockKind.ListItem
                && previous.QuoteDepth == block.QuoteDepth && !(block.Level == 0 && topOrdered is { } top && top != block.Ordered);
            if (!tight) ordinals.Clear();
            var body = Render(block, ordinals);
            if (body is null) continue;
            if (previous is not null) output.Append(tight ? "\n" : "\n\n");
            if (block.Kind != PasteBlockKind.ListItem) topOrdered = null;
            else if (block.Level == 0) topOrdered = block.Ordered;
            var quote = block.QuoteDepth > 0 ? string.Concat(Enumerable.Repeat("> ", Math.Min(block.QuoteDepth, 8))) : "";
            output.Append(quote.Length == 0 ? body : string.Join("\n", body.Split('\n').Select(line => (quote + line).TrimEnd())));
            previous = block;
        }
        return output.ToString();
    }

    private static string? Render(PasteBlock block, Dictionary<int, int> ordinals)
    {
        switch (block.Kind)
        {
            case PasteBlockKind.Rule:
                return "---";
            case PasteBlockKind.Code:
            {
                var code = (block.Code ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
                if (code.Length == 0) return null;
                var fence = new string('`', Math.Max(3, LongestRun(code, '`') + 1));
                var language = block.Language is { Length: > 0 and <= 32 } lang && lang.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '#' or '-' or '_' or '.') ? lang.ToLowerInvariant() : "";
                return fence + language + "\n" + code + "\n" + fence;
            }
            case PasteBlockKind.Table:
                return RenderTable(block.Rows);
            case PasteBlockKind.Heading:
            {
                var text = Inline(block.Runs, singleLine: true);
                if (text.Length == 0) return null;
                return new string('#', Math.Clamp(block.Level, 1, 6)) + " " + text;
            }
            case PasteBlockKind.ListItem:
            {
                var depth = Math.Clamp(block.Level, 0, 8);
                foreach (var deeper in ordinals.Keys.Where(k => k > depth).ToList()) ordinals.Remove(deeper);
                var text = Inline(block.Runs, singleLine: true, lineStart: false);
                var indent = new string(' ', depth * (block.Ordered ? 3 : 2));
                if (block.Ordered)
                {
                    var number = ordinals.TryGetValue(depth, out var n) ? n + 1 : 1;
                    ordinals[depth] = number;
                    return indent + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " + text;
                }
                ordinals.Remove(depth);
                return indent + "- " + text;
            }
            default:
            {
                var text = Inline(block.Runs, singleLine: false);
                return text.Length == 0 ? null : text;
            }
        }
    }

    private static string? RenderTable(List<List<List<PasteRun>>>? rows)
    {
        if (rows is null) return null;
        var cells = rows.Select(row => row.Select(cell => Inline(cell, singleLine: true, lineStart: false, table: true)).ToList())
            .Where(row => row.Count > 0).ToList();
        if (cells.Count == 0) return null;
        var columns = Math.Min(cells.Max(row => row.Count), 64);
        if (columns == 0 || cells.All(row => row.All(cell => cell.Length == 0))) return null;
        foreach (var row in cells)
        {
            while (row.Count < columns) row.Add("");
            if (row.Count > columns) row.RemoveRange(columns, row.Count - columns);
        }
        // A primeira linha é sempre o cabeçalho: uma tabela GFM não existe sem ele.
        var output = new StringBuilder();
        output.Append(Row(cells[0])).Append('\n');
        output.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", columns)));
        foreach (var row in cells.Skip(1)) output.Append('\n').Append(Row(row));
        return output.ToString();

        static string Row(List<string> row) => "| " + string.Join(" | ", row) + " |";
    }

    /// <summary>
    /// Escreve os pedaços com os marcadores certos. O espaço nas pontas de um pedaço fica de fora dos
    /// marcadores («** x**» não é negrito em Markdown); estilos seguidos abrem e fecham por ordem.
    /// </summary>
    internal static string Inline(IReadOnlyList<PasteRun> runs, bool singleLine, bool lineStart = true, bool table = false)
    {
        // 1) Um caractere de cada vez, com o seu estilo; espaços em branco normalizados.
        var chars = new List<(char C, PasteStyle Style, string? Url)>();
        foreach (var run in runs)
        {
            foreach (var raw in run.Text)
            {
                var c = raw switch { ' ' or '\t' or '\f' or '\v' => ' ', '\r' => '\n', _ => raw };
                if (char.IsControl(c) && c != '\n') continue;
                if (c is '​' or '﻿' or '­') continue;
                if (c == '\n' && singleLine) c = ' ';
                chars.Add((c, run.Style, run.Url));
            }
        }
        // 2) Espaços colapsados; espaços nas pontas ficam com o estilo comum aos dois vizinhos.
        var squeezed = new List<(char C, PasteStyle Style, string? Url)>();
        foreach (var item in chars)
        {
            if (item.C is ' ' or '\n' && (item.Style & PasteStyle.Code) == 0)
            {
                if (squeezed.Count == 0) continue;
                var last = squeezed[^1];
                if (last.C == '\n') continue;
                if (last.C == ' ') { if (item.C == '\n') squeezed[^1] = item; continue; }
            }
            squeezed.Add(item);
        }
        while (squeezed.Count > 0 && squeezed[^1].C is ' ' or '\n') squeezed.RemoveAt(squeezed.Count - 1);
        for (var i = 0; i < squeezed.Count; i++)
        {
            if (squeezed[i].C is not (' ' or '\n')) continue;
            var before = Nearest(squeezed, i, -1);
            var after = Nearest(squeezed, i, +1);
            var style = before.Style & after.Style;
            var url = before.Url == after.Url ? before.Url : null;
            squeezed[i] = (squeezed[i].C, style, url);
        }

        // 3) Segmentos de estilo igual; ligações à volta dos seus segmentos.
        var output = new StringBuilder();
        var index = 0;
        while (index < squeezed.Count)
        {
            var url = squeezed[index].Url;
            var end = index;
            while (end < squeezed.Count && squeezed[end].Url == url) end++;
            var slice = squeezed.GetRange(index, end - index);
            var styled = Styled(slice, table, atLineStart: lineStart && output.Length == 0);
            if (url is not null && styled.Trim().Length > 0) output.Append('[').Append(styled.Replace("]", "\\]")).Append("](").Append(url).Append(')');
            else output.Append(styled);
            index = end;
        }
        var text = output.ToString();
        if (!singleLine) text = string.Join("\n", text.Split('\n').Select((line, i) => i == 0 ? line : EscapeLineStart(line)));
        return text.Trim();
    }

    private static (char C, PasteStyle Style, string? Url) Nearest(List<(char C, PasteStyle Style, string? Url)> items, int from, int step)
    {
        for (var i = from + step; i >= 0 && i < items.Count; i += step)
            if (items[i].C is not (' ' or '\n')) return items[i];
        return (' ', PasteStyle.None, null);
    }

    private static string Styled(List<(char C, PasteStyle Style, string? Url)> slice, bool table, bool atLineStart)
    {
        var output = new StringBuilder();
        var open = new List<PasteStyle>();
        var index = 0;
        while (index < slice.Count)
        {
            var style = slice[index].Style;
            var end = index;
            while (end < slice.Count && slice[end].Style == style) end++;
            var text = new string(slice.GetRange(index, end - index).Select(item => item.C).ToArray());

            if ((style & PasteStyle.Code) != 0)
            {
                Close(output, open, 0);
                var fence = new string('`', LongestRun(text, '`') + 1);
                var pad = text.StartsWith('`') || text.EndsWith('`') ? " " : "";
                var lead = text.Length - text.TrimStart().Length;
                var trail = text.Length - text.TrimEnd().Length;
                var core = text.Trim();
                output.Append(' ', lead);
                if (core.Length > 0) output.Append(fence).Append(pad).Append(core).Append(pad).Append(fence);
                output.Append(' ', trail);
            }
            else
            {
                var wanted = Order(style);
                // Fecha o que deixou de estar aplicado (e o que está por cima dele), depois abre o que falta.
                var keep = 0;
                while (keep < open.Count && keep < wanted.Count && open[keep] == wanted[keep]) keep++;
                Close(output, open, keep);
                foreach (var add in wanted.Skip(keep)) { output.Append(Marker(add)); open.Add(add); }
                output.Append(Escape(text, table, atLineStart && output.Length == 0));
            }
            index = end;
        }
        Close(output, open, 0);
        return output.ToString();
    }

    private static List<PasteStyle> Order(PasteStyle style)
    {
        var result = new List<PasteStyle>(3);
        if ((style & PasteStyle.Strike) != 0) result.Add(PasteStyle.Strike);
        if ((style & PasteStyle.Bold) != 0) result.Add(PasteStyle.Bold);
        if ((style & PasteStyle.Italic) != 0) result.Add(PasteStyle.Italic);
        return result;
    }

    private static string Marker(PasteStyle style) => style switch { PasteStyle.Bold => "**", PasteStyle.Strike => "~~", _ => "*" };

    private static void Close(StringBuilder output, List<PasteStyle> open, int keep)
    {
        if (open.Count <= keep) return;
        // Os espaços já escritos ficam do lado de fora do marcador que fecha.
        var trailing = 0;
        while (trailing < output.Length && output[output.Length - 1 - trailing] is ' ' or '\n') trailing++;
        var spaces = output.ToString(output.Length - trailing, trailing);
        output.Length -= trailing;
        for (var i = open.Count - 1; i >= keep; i--) output.Append(Marker(open[i]));
        open.RemoveRange(keep, open.Count - keep);
        output.Append(spaces);
    }

    /// <summary>Escapa o que o editor leria como marcador. O resto do texto fica como foi colado.</summary>
    internal static string Escape(string text, bool table, bool atLineStart)
    {
        var output = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '~' or '<' || (table && c == '|')) output.Append('\\');
            output.Append(c);
        }
        var escaped = output.ToString();
        return atLineStart ? EscapeLineStart(escaped) : escaped;
    }

    /// <summary>Um «#», «&gt;», «- », «+ » ou «1. » no início de uma linha viraria outra forma.</summary>
    private static string EscapeLineStart(string line)
    {
        var lead = line.Length - line.TrimStart(' ').Length;
        var rest = line.AsSpan(lead);
        if (rest.Length == 0) return line;
        if (rest[0] is '#' or '>' || (rest.Length > 1 && rest[0] is '-' or '+' && rest[1] == ' ') || (rest[0] is '-' or '=' && IsAll(rest.TrimEnd().ToString(), rest[0])))
            return line[..lead] + "\\" + line[lead..];
        var digits = 0;
        while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
        if (digits > 0 && digits + 1 < rest.Length && rest[digits] is '.' or ')' && rest[digits + 1] == ' ')
            return line[..(lead + digits)] + "\\" + line[(lead + digits)..];
        return line;
    }

    private static bool IsAll(string text, char c) => text.All(ch => ch == c);

    private static int LongestRun(string text, char c)
    {
        int best = 0, current = 0;
        foreach (var ch in text) { current = ch == c ? current + 1 : 0; best = Math.Max(best, current); }
        return best;
    }
}
