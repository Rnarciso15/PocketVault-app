// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;

namespace PocketVault.Core.Notes;

/// <summary>O tipo de uma linha do Markdown no editor de painel único (uma linha = um tipo; as cercas ocupam várias).</summary>
public enum LiveLineKind { Blank, Paragraph, Heading, Rule, Task, Bullet, Ordered, Quote, Fence, FenceClose, Code }

/// <summary>
/// Uma linha classificada. <see cref="Raw"/> é o texto cru da linha, sem terminador; o resto são metadados só para desenhar
/// (<see cref="Prefix"/> é onde acaba o marcador: «## », «- [ ] », «&gt; »). Nada aqui reescreve o texto.
/// </summary>
public sealed record LiveLine(LiveLineKind Kind, string Raw, int Indent = 0, int Prefix = 0, int Level = 0, bool Checked = false,
    int Number = 0, int Depth = 0, string Language = "");

/// <summary>Estado de uma cerca de código aberta antes de uma linha.</summary>
public sealed record LiveFence(char Char, int Length);

public enum LiveInlineKind { Text, Strong, Em, Del, Code, Link }

/// <summary>
/// Um nó em linha: os intervalos são índices da linha crua e os marcadores (<see cref="OpenStart"/>..<see cref="OpenEnd"/> e
/// <see cref="CloseStart"/>..<see cref="CloseEnd"/>) são texto real da linha. Os nós cobrem sempre o intervalo todo, sem lacunas.
/// </summary>
public sealed class LiveInline
{
    public LiveInlineKind Kind { get; init; }
    public int Start { get; init; }
    public int End { get; init; }
    public int OpenStart { get; init; }
    public int OpenEnd { get; init; }
    public int CloseStart { get; init; }
    public int CloseEnd { get; init; }
    public string? Href { get; init; }
    public List<LiveInline> Children { get; init; } = [];
}

/// <summary>
/// O modelo do editor de notas «ao vivo» (porta do <c>markdown-model.js</c> da Web): Markdown → linhas classificadas → nós em linha.
/// O texto é a única fonte de verdade; a classificação e os marcadores são metadados. Tudo o que não for suportado ou for ambíguo
/// (HTML, setext, código indentado…) é um parágrafo de texto cru: nunca se perde nem se reescreve conteúdo.
/// </summary>
public static class LiveMarkdown
{
    public const int MaxInlineLine = 2000;
    private const int MaxInlineDepth = 6;
    private const int MaxHref = 2048;

    private static readonly Regex Heading = new(@"^( {0,3})(#{1,6})([ \t]+)", RegexOptions.CultureInvariant);
    private static readonly Regex Hr = new(@"^ {0,3}(?:-{3,}|_{3,}|\*{3,})[ \t]*$", RegexOptions.CultureInvariant);
    private static readonly Regex Task = new(@"^( *)([-*])[ \t]+\[([ xX])\][ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex Bullet = new(@"^( *)([-*])[ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex Ordered = new(@"^( *)(\d{1,9})\.[ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex Quote = new(@"^( {0,3}>[ ]?)((?:>[ ]?)*)", RegexOptions.CultureInvariant);
    private static readonly Regex FenceOpen = new(@"^( {0,3})(`{3,}|~{3,})([^`]*)$", RegexOptions.CultureInvariant);
    private static readonly Regex FenceClosing = new(@"^ {0,3}(`{3,}|~{3,})[ \t]*$", RegexOptions.CultureInvariant);

    /// <summary>Parte o texto em linhas e guarda o terminador de cada uma (CRLF, CR e LF podem aparecer misturados).</summary>
    public static (List<string> Lines, List<string> Eols) SplitLines(string? markdown)
    {
        var text = markdown ?? "";
        var lines = new List<string>();
        var eols = new List<string>();
        var from = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\r' && text[i] != '\n') continue;
            var length = text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
            lines.Add(text[from..i]);
            eols.Add(text.Substring(i, length));
            i += length - 1;
            from = i + 1;
        }
        lines.Add(text[from..]);
        return (lines, eols);
    }

    public static string JoinLines(IReadOnlyList<string> lines, IReadOnlyList<string> eols)
    {
        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            builder.Append(lines[i]);
            if (i < lines.Count - 1) builder.Append(i < eols.Count ? eols[i] : "\n");
        }
        return builder.ToString();
    }

    /// <summary>Classifica uma linha; <paramref name="fence"/> é a cerca aberta antes dela. Devolve também a cerca para a seguinte.</summary>
    public static (LiveLine Line, LiveFence? Fence) Classify(string raw, LiveFence? fence)
    {
        if (fence is not null)
        {
            var close = FenceClosing.Match(raw);
            if (close.Success && close.Groups[1].Value[0] == fence.Char && close.Groups[1].Length >= fence.Length)
                return (new LiveLine(LiveLineKind.FenceClose, raw, 0, raw.Length), null);
            return (new LiveLine(LiveLineKind.Code, raw), fence);
        }
        var open = FenceOpen.Match(raw);
        if (open.Success)
        {
            var info = open.Groups[3].Value.Trim();
            var language = info.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
            return (new LiveLine(LiveLineKind.Fence, raw, open.Groups[1].Length, raw.Length, Language: language),
                new LiveFence(open.Groups[2].Value[0], open.Groups[2].Length));
        }
        return (ClassifyFlat(raw), null);
    }

    private static LiveLine ClassifyFlat(string raw)
    {
        if (raw.All(c => c is ' ' or '\t')) return new LiveLine(LiveLineKind.Blank, raw);
        var match = Heading.Match(raw);
        if (match.Success) return new LiveLine(LiveLineKind.Heading, raw, match.Groups[1].Length, match.Length, match.Groups[2].Length);
        if (Hr.IsMatch(raw)) return new LiveLine(LiveLineKind.Rule, raw, 0, raw.Length);
        match = Task.Match(raw);
        if (match.Success) return new LiveLine(LiveLineKind.Task, raw, match.Groups[1].Length, match.Length, Checked: match.Groups[3].Value != " ");
        match = Bullet.Match(raw);
        if (match.Success) return new LiveLine(LiveLineKind.Bullet, raw, match.Groups[1].Length, match.Length);
        match = Ordered.Match(raw);
        if (match.Success) return new LiveLine(LiveLineKind.Ordered, raw, match.Groups[1].Length, match.Length, Number: int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        match = Quote.Match(raw);
        if (match.Success) return new LiveLine(LiveLineKind.Quote, raw, 0, match.Length, Depth: 1 + match.Groups[2].Value.Replace(" ", "", StringComparison.Ordinal).Length);
        return new LiveLine(LiveLineKind.Paragraph, raw);
    }

    /// <summary>Classifica todas as linhas, propagando o estado das cercas.</summary>
    public static List<LiveLine> ClassifyAll(IReadOnlyList<string> lines)
    {
        var result = new List<LiveLine>(lines.Count);
        LiveFence? fence = null;
        foreach (var raw in lines)
        {
            var (line, next) = Classify(raw, fence);
            result.Add(line);
            fence = next;
        }
        return result;
    }

    /// <summary>
    /// Só http, https e mailto, sem credenciais, espaços nem controlos, até 2048 carateres; tudo o resto (javascript:, data:, file:, relativo…)
    /// é recusado. Devolve o endereço absoluto normalizado ou <c>null</c>.
    /// </summary>
    public static string? SafeHref(string? value)
    {
        if (value is null || value.Length == 0 || value.Length > MaxHref || value != value.Trim()) return null;
        if (value.Any(c => char.IsWhiteSpace(c) || c < 0x20)) return null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is "http" or "https") return uri.UserInfo.Length == 0 && uri.Host.Length > 0 ? uri.AbsoluteUri : null;
        return uri.Scheme == "mailto" ? uri.AbsoluteUri : null;
    }

    // --- Nós em linha --------------------------------------------------------------------------------------------------------

    private static char At(string text, int index) => index >= 0 && index < text.Length ? text[index] : '\0';
    private static bool IsSpace(char c) => c == '\0' || char.IsWhiteSpace(c);
    private static bool IsWordChar(char c) => c != '\0' && char.IsLetterOrDigit(c);

    private static int RunLength(string text, int at, int limit, char c)
    {
        var end = at;
        while (end < limit && text[end] == c) end++;
        return end - at;
    }

    private static int FindCodeClose(string text, int from, int limit, int ticks)
    {
        var at = from;
        while (at < limit)
        {
            if (text[at] != '`') { at++; continue; }
            var run = RunLength(text, at, limit, '`');
            if (run == ticks) return at;
            at += run;
        }
        return -1;
    }

    private static int FindEmphasisClose(string text, int from, int limit, char c, int size)
    {
        var at = from;
        while (at < limit)
        {
            var current = text[at];
            if (current == '\\') { at += 2; continue; }
            if (current == '`')
            {
                var run = RunLength(text, at, limit, '`');
                var close = FindCodeClose(text, at + run, limit, run);
                at = close < 0 ? at + run : close + run;
                continue;
            }
            if (current != c) { at++; continue; }
            var length = RunLength(text, at, limit, c);
            if (length == size && !IsSpace(At(text, at - 1)) && at > from && (c != '_' || !IsWordChar(At(text, at + length)))) return at;
            at += length;
        }
        return -1;
    }

    private static int MatchPair(string text, int open, int limit, char opening, char closing)
    {
        var depth = 0;
        for (var at = open; at < limit; at++)
        {
            var c = text[at];
            if (c == '\\') { at++; continue; }
            if (c == opening) depth++;
            else if (c == closing && --depth == 0) return at;
        }
        return -1;
    }

    private static void ParseRange(string text, int from, int to, int depth, bool allowLinks, List<LiveInline> output)
    {
        var at = from;
        var textStart = from;
        void Flush(int end) { if (end > textStart) output.Add(new LiveInline { Kind = LiveInlineKind.Text, Start = textStart, End = end }); }
        void Emit(LiveInline node) { Flush(node.Start); output.Add(node); at = textStart = node.End; }

        while (at < to)
        {
            var c = text[at];
            if (c == '\\') { at += 2; continue; }
            if (c == '`')
            {
                var ticks = RunLength(text, at, to, '`');
                var close = FindCodeClose(text, at + ticks, to, ticks);
                if (close > at + ticks)
                {
                    Emit(new LiveInline { Kind = LiveInlineKind.Code, Start = at, End = close + ticks, OpenStart = at, OpenEnd = at + ticks, CloseStart = close, CloseEnd = close + ticks });
                    continue;
                }
                at += ticks;
                continue;
            }
            if (c == '[' && allowLinks && depth < MaxInlineDepth && At(text, at - 1) != '!')
            {
                var bracket = MatchPair(text, at, to, '[', ']');
                if (bracket > at + 1 && At(text, bracket + 1) == '(')
                {
                    var parenthesis = MatchPair(text, bracket + 1, to, '(', ')');
                    var href = parenthesis > bracket + 2 ? SafeHref(text[(bracket + 2)..parenthesis]) : null;
                    if (href is not null)
                    {
                        var children = new List<LiveInline>();
                        ParseRange(text, at + 1, bracket, depth + 1, false, children);
                        Emit(new LiveInline { Kind = LiveInlineKind.Link, Start = at, End = parenthesis + 1, OpenStart = at, OpenEnd = at + 1, CloseStart = bracket, CloseEnd = parenthesis + 1, Href = href, Children = children });
                        continue;
                    }
                }
                at++;
                continue;
            }
            if ((c == '*' || c == '_' || c == '~') && depth < MaxInlineDepth)
            {
                var run = RunLength(text, at, to, c);
                var node = EmphasisAt(text, at, to, c, run, depth, allowLinks);
                if (node is not null) { Emit(node); continue; }
                at += run;
                continue;
            }
            at++;
        }
        Flush(to);
    }

    private static LiveInline? EmphasisAt(string text, int at, int to, char c, int run, int depth, bool allowLinks)
    {
        if (IsSpace(At(text, at + run))) return null;
        if (c == '_' && IsWordChar(At(text, at - 1))) return null;
        if (c == '~')
        {
            if (run != 2) return null;
            var closeDel = FindEmphasisClose(text, at + 2, to, '~', 2);
            if (closeDel < 0) return null;
            var delChildren = new List<LiveInline>();
            ParseRange(text, at + 2, closeDel, depth + 1, allowLinks, delChildren);
            return new LiveInline { Kind = LiveInlineKind.Del, Start = at, End = closeDel + 2, OpenStart = at, OpenEnd = at + 2, CloseStart = closeDel, CloseEnd = closeDel + 2, Children = delChildren };
        }
        for (var size = Math.Min(run, 3); size >= 1; size--)
        {
            var close = FindEmphasisClose(text, at + size, to, c, size);
            if (close < 0) continue;
            LiveInline Make(LiveInlineKind kind, int s, int e, int width, List<LiveInline> children) =>
                new() { Kind = kind, Start = s, End = e, OpenStart = s, OpenEnd = s + width, CloseStart = e - width, CloseEnd = e, Children = children };
            if (size == 3)
            {
                var strongChildren = new List<LiveInline>();
                ParseRange(text, at + 3, close, depth + 2, allowLinks, strongChildren);
                var strong = Make(LiveInlineKind.Strong, at + 1, close + 2, 2, strongChildren);
                return Make(LiveInlineKind.Em, at, close + 3, 1, [strong]);
            }
            var children = new List<LiveInline>();
            ParseRange(text, at + size, close, depth + 1, allowLinks, children);
            return Make(size == 2 ? LiveInlineKind.Strong : LiveInlineKind.Em, at, close + size, size, children);
        }
        return null;
    }

    /// <summary>Nós em linha de <c>raw[from..to)</c>. Linhas acima de <see cref="MaxInlineLine"/> ficam como um único nó de texto.</summary>
    public static List<LiveInline> ParseInlines(string raw, int from = 0, int? to = null)
    {
        var end = to ?? raw.Length;
        var output = new List<LiveInline>();
        if (end <= from) return output;
        if (raw.Length > MaxInlineLine) return [new LiveInline { Kind = LiveInlineKind.Text, Start = from, End = end }];
        ParseRange(raw, from, end, 0, true, output);
        return output;
    }
}
