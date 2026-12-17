// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PocketVault.Core.Notes;

/// <summary>Texto e seleção resultantes de uma operação de edição.</summary>
public sealed record MarkdownEdit(string Text, int SelectionStart, int SelectionLength);

public enum MarkdownInlineFormat { Bold, Italic, Strike, Code }

public enum MarkdownLineFormat { Bullet, Numbered, Task, Quote }

/// <summary>O que está aplicado sob o cursor, para os botões da barra mostrarem o estado premido.</summary>
public readonly record struct MarkdownFormatState(
    bool Bold, bool Italic, bool Strike, bool Code, bool Link, int HeadingLevel, MarkdownLineFormat? Line);

public readonly record struct MarkdownStats(int Words, int Characters);

/// <summary>
/// A lógica de edição de Markdown do editor de notas: texto e seleção entram, texto e seleção saem.
/// </summary>
/// <remarks>
/// <para>Sem dependência de WPF (testável sem janela). Não interpreta HTML: só acrescenta ou retira
/// marcadores. Se uma operação criaria Markdown que o leitor desenharia mal (itálico dentro de
/// negrito), devolve texto e seleção <b>inalterados</b>; as que o teclado deve deixar passar
/// (<see cref="Enter"/>, <see cref="Indent"/>, <see cref="PasteUrl"/>) devolvem <c>null</c>.</para>
///
/// <para>Limitações conhecidas em <c>docs/markdown-editor-usability-2026-11-11.md</c>.</para>
/// </remarks>
public static class MarkdownEditing
{
    private const int MaxIndent = 24;

    private static readonly Regex LinkPattern = new(@"\[([^\[\]\r\n]*)\]\(([^()\s]*)\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Embrulha ou desembrulha a seleção (ou a palavra sob o cursor) com os marcadores do formato.
    /// </summary>
    public static MarkdownEdit ToggleInline(string text, int selectionStart, int selectionLength, MarkdownInlineFormat format)
    {
        Validate(text, selectionStart, selectionLength);
        var unchanged = new MarkdownEdit(text, selectionStart, selectionLength);
        var marker = MarkerOf(format);

        var caretMode = selectionLength == 0;
        var segments = caretMode ? WordSegment(text, selectionStart) : SelectionSegments(text, selectionStart, selectionLength);

        if (segments.Count == 0)
        {
            // Nada a embrulhar (cursor entre espaços, ou seleção só de espaços): abre marcadores vazios.
            var insertAt = selectionStart;
            return new MarkdownEdit(text.Insert(insertAt, marker + marker), insertAt + marker.Length, 0);
        }

        var detections = segments.Select(segment => Detect(text, segment.Start, segment.End, format)).ToList();
        var allWrapped = detections.All(detection => detection.Wrapped);

        if (allWrapped) return Unwrap(text, selectionStart, caretMode, segments, detections, marker, format);

        foreach (var (segment, detection) in segments.Zip(detections))
            if (!detection.Wrapped && !CanWrap(text, segment.Start, segment.End, format)) return unchanged;

        return Wrap(text, selectionStart, caretMode, segments, detections, marker);
    }

    private static MarkdownEdit Wrap(string text, int selectionStart, bool caretMode, List<(int Start, int End)> segments,
        List<Detection> detections, string marker)
    {
        var builder = new StringBuilder(text);
        var firstStart = -1;
        var lastEnd = -1;
        // Do fim para o princípio, para os índices anteriores continuarem válidos.
        for (var i = segments.Count - 1; i >= 0; i--)
        {
            var (start, end) = segments[i];
            if (detections[i].Wrapped) continue;
            builder.Insert(end, marker).Insert(start, marker);
        }

        var shift = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            var (start, end) = segments[i];
            var wrapped = !detections[i].Wrapped;
            var newStart = start + shift;
            var newEnd = end + shift + (wrapped ? marker.Length : 0);
            if (wrapped) shift += marker.Length * 2;
            if (i == 0) firstStart = newStart;
            lastEnd = wrapped ? newEnd + marker.Length : newEnd;
        }

        var result = builder.ToString();
        if (caretMode) return new MarkdownEdit(result, selectionStart + marker.Length, 0);
        if (segments.Count == 1)
        {
            var (start, end) = segments[0];
            return new MarkdownEdit(result, start + marker.Length, end - start);
        }
        return new MarkdownEdit(result, firstStart, lastEnd - firstStart);
    }

    private static MarkdownEdit Unwrap(string text, int selectionStart, bool caretMode, List<(int Start, int End)> segments,
        List<Detection> detections, string marker, MarkdownInlineFormat format)
    {
        var amount = format == MarkdownInlineFormat.Italic ? 1 : marker.Length;
        var builder = new StringBuilder(text);
        for (var i = segments.Count - 1; i >= 0; i--)
        {
            var (start, end) = segments[i];
            if (detections[i].Inside)
            {
                builder.Remove(end - amount, amount);
                builder.Remove(start, amount);
            }
            else
            {
                builder.Remove(end, amount);
                builder.Remove(start - amount, amount);
            }
        }

        // Novas coordenadas do primeiro e do último segmento.
        var removedBefore = 0;
        (int Start, int End)? first = null, last = null;
        for (var i = 0; i < segments.Count; i++)
        {
            var (start, end) = segments[i];
            var inside = detections[i].Inside;
            var newStart = inside ? start - removedBefore : start - amount - removedBefore;
            var newEnd = newStart + (end - start) - (inside ? amount * 2 : 0);
            removedBefore += amount * 2;
            first ??= (newStart, newEnd);
            last = (newStart, newEnd);
        }

        var result = builder.ToString();
        if (caretMode)
        {
            var (wordStart, wordEnd) = first!.Value;
            return new MarkdownEdit(result, Math.Clamp(selectionStart - amount, wordStart, wordEnd), 0);
        }
        return new MarkdownEdit(result, first!.Value.Start, last!.Value.End - first.Value.Start);
    }

    private readonly record struct Detection(bool Wrapped, bool Inside);

    /// <summary>Se o segmento já está embrulhado neste formato — pelos marcadores dentro dele ou à volta.</summary>
    private static Detection Detect(string text, int start, int end, MarkdownInlineFormat format)
    {
        var c = MarkerOf(format)[0];
        if (end - start > 0)
        {
            var lead = RunForward(text, start, end, c);
            var trail = RunBackward(text, end, start, c);
            if (lead + trail < end - start && HasFormat(Math.Min(lead, trail), format)) return new Detection(true, true);
        }
        var before = RunBackward(text, start, 0, c);
        var after = RunForward(text, end, text.Length, c);
        return HasFormat(Math.Min(before, after), format) ? new Detection(true, false) : new Detection(false, false);
    }

    private static bool HasFormat(int run, MarkdownInlineFormat format) => format switch
    {
        MarkdownInlineFormat.Bold => run >= 2,
        MarkdownInlineFormat.Italic => run == 1 || run >= 3,
        MarkdownInlineFormat.Strike => run >= 2,
        _ => run >= 1
    };

    /// <summary>
    /// O leitor desta aplicação não aninha ênfases nem lê cercas maiores. Recusar é melhor do que criar
    /// marcadores que mudem o que fica desenhado.
    /// </summary>
    private static bool CanWrap(string text, int start, int end, MarkdownInlineFormat format)
    {
        var c = MarkerOf(format)[0];
        if (text.AsSpan(start, end - start).Contains(c)) return false;
        if (start > 0 && text[start - 1] == c) return false;
        if (end < text.Length && text[end] == c) return false;
        return true;
    }

    private static string MarkerOf(MarkdownInlineFormat format) => format switch
    {
        MarkdownInlineFormat.Bold => "**",
        MarkdownInlineFormat.Italic => "*",
        MarkdownInlineFormat.Strike => "~~",
        MarkdownInlineFormat.Code => "`",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private static int RunForward(string text, int from, int limit, char c)
    {
        var n = 0;
        while (from + n < limit && text[from + n] == c) n++;
        return n;
    }

    private static int RunBackward(string text, int from, int limit, char c)
    {
        var n = 0;
        while (from - n - 1 >= limit && text[from - n - 1] == c) n++;
        return n;
    }

    /// <summary>Uma linha da seleção, sem os espaços das pontas: «** a **» não seria negrito.</summary>
    private static List<(int Start, int End)> SelectionSegments(string text, int start, int length)
    {
        var segments = new List<(int, int)>();
        var lines = SplitLines(text);
        var (first, last) = LineRange(lines, start, length);
        for (var i = first; i <= last; i++)
        {
            var from = Math.Max(lines[i].Start, start);
            var to = Math.Min(lines[i].ContentEnd, start + length);
            while (from < to && IsBlank(text[from])) from++;
            while (to > from && IsBlank(text[to - 1])) to--;
            if (to > from) segments.Add((from, to));
        }
        return segments;
    }

    private static List<(int Start, int End)> WordSegment(string text, int caret)
    {
        var start = caret;
        var end = caret;
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        while (end < text.Length && IsWordChar(text[end])) end++;
        return end > start ? [(start, end)] : [];
    }

    private static bool IsBlank(char c) => c is ' ' or '\t' or ' ';

    /// <summary>
    /// Letras, dígitos e «_»; os pares substitutos (emoji) e os caracteres de combinação contam como
    /// palavra para um emoji nunca ser cortado ao meio.
    /// </summary>
    private static bool IsWordChar(char c)
    {
        if (char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c) || c == '‍') return true;
        var category = char.GetUnicodeCategory(c);
        return category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
    }

    /// <summary>Aplica (ou retira, se todas as linhas já o têm) o nível de título às linhas selecionadas.</summary>
    public static MarkdownEdit ToggleHeading(string text, int selectionStart, int selectionLength, int level)
    {
        Validate(text, selectionStart, selectionLength);
        if (level is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(level));
        return Rewrite(text, selectionStart, selectionLength, targets =>
        {
            var allSame = targets.All(t => t.Prefix.Kind == LineKind.Heading && t.Prefix.Level == level);
            return targets.Select(_ => allSame ? "" : new string('#', level) + " ").ToList();
        }, dropIndent: true);
    }

    /// <summary>Aplica (ou retira) lista, lista numerada, tarefa ou citação às linhas selecionadas.</summary>
    public static MarkdownEdit ToggleLine(string text, int selectionStart, int selectionLength, MarkdownLineFormat format)
    {
        Validate(text, selectionStart, selectionLength);
        var kind = KindOf(format);
        return Rewrite(text, selectionStart, selectionLength, targets =>
        {
            var allSame = targets.All(t => t.Prefix.Kind == kind);
            var prefixes = new List<string>(targets.Count);
            var counters = new SortedDictionary<int, int>();
            foreach (var target in targets)
            {
                var indent = target.Indent;
                if (allSame) { prefixes.Add(indent); continue; }
                prefixes.Add(indent + MarkerFor(format, counters, indent.Length));
            }
            return prefixes;
        }, dropIndent: false);
    }

    private static string MarkerFor(MarkdownLineFormat format, SortedDictionary<int, int> counters, int indentWidth)
    {
        switch (format)
        {
            case MarkdownLineFormat.Bullet: return "- ";
            case MarkdownLineFormat.Task: return "- [ ] ";
            case MarkdownLineFormat.Quote: return "> ";
            default:
                foreach (var deeper in counters.Keys.Where(k => k > indentWidth).ToList()) counters.Remove(deeper);
                counters[indentWidth] = counters.GetValueOrDefault(indentWidth) + 1;
                return counters[indentWidth] + ". ";
        }
    }

    private static LineKind KindOf(MarkdownLineFormat format) => format switch
    {
        MarkdownLineFormat.Bullet => LineKind.Bullet,
        MarkdownLineFormat.Numbered => LineKind.Numbered,
        MarkdownLineFormat.Task => LineKind.Task,
        _ => LineKind.Quote
    };

    private sealed record Target(int Index, TextLine Line, Prefix Prefix, string Indent);

    /// <summary>
    /// Troca o prefixo (indentação e marcador) das linhas-alvo, sem tocar no corpo. É o único sítio que
    /// mexe em linhas inteiras, e por isso o único que calcula para onde vão o cursor e a seleção.
    /// </summary>
    private static MarkdownEdit Rewrite(string text, int start, int length, Func<List<Target>, List<string>> newPrefixes, bool dropIndent)
    {
        var lines = SplitLines(text);
        var (first, last) = LineRange(lines, start, length);
        var targets = new List<Target>();
        for (var i = first; i <= last; i++)
        {
            var line = lines[i];
            var content = text.Substring(line.Start, line.ContentEnd - line.Start);
            if (content.Trim().Length == 0 && first != last) continue;
            var prefix = ParsePrefix(content);
            targets.Add(new Target(i, line, prefix, dropIndent ? "" : content[..prefix.Indent]));
        }
        if (targets.Count == 0) targets.Add(new Target(first, lines[first], ParsePrefix(""), ""));
        return ApplyPrefixes(text, lines, first, last, start, length, targets, newPrefixes(targets));
    }

    private static MarkdownEdit ApplyPrefixes(string text, List<TextLine> lines, int first, int last, int start, int length,
        List<Target> targets, List<string> prefixes)
    {
        var builder = new StringBuilder();
        var map = new Dictionary<int, (int OldBody, int NewBody, int NewLineStart)>();
        var cursor = 0;
        for (var t = 0; t < targets.Count; t++)
        {
            var target = targets[t];
            var line = target.Line;
            builder.Append(text, cursor, line.Start - cursor);
            var newLineStart = builder.Length;
            var oldBody = target.Prefix.BodyStart;
            builder.Append(prefixes[t]);
            builder.Append(text, line.Start + oldBody, line.ContentEnd - line.Start - oldBody);
            map[target.Index] = (oldBody, prefixes[t].Length, newLineStart);
            cursor = line.ContentEnd;
        }
        builder.Append(text, cursor, text.Length - cursor);
        var result = builder.ToString();

        // Para onde vai uma posição do texto antigo: deslocada pelo que as linhas anteriores ganharam
        // ou perderam, e encostada ao corpo da sua própria linha se estava no prefixo que foi trocado.
        int Map(int position)
        {
            var li = LineIndexAt(lines, position);
            var delta = 0;
            foreach (var target in targets)
            {
                if (target.Index >= li) break;
                var (oldBody, newBody, _) = map[target.Index];
                delta += newBody - oldBody;
            }
            if (!map.TryGetValue(li, out var own)) return position + delta;
            var offset = position - lines[li].Start;
            var mapped = offset >= own.OldBody ? own.NewBody + (offset - own.OldBody) : own.NewBody;
            return lines[li].Start + delta + mapped;
        }

        if (length == 0) return new MarkdownEdit(result, Math.Min(Map(start), result.Length), 0);

        if (first == last)
        {
            var from = Math.Min(Map(start), result.Length);
            var to = Math.Min(Math.Max(Map(Math.Min(start + length, lines[first].ContentEnd)), from), result.Length);
            return new MarkdownEdit(result, from, to - from);
        }

        var firstEntry = map[targets[0].Index];
        var lastTarget = targets[^1];
        var lastEntry = map[lastTarget.Index];
        var lastBodyLength = lastTarget.Line.ContentEnd - lastTarget.Line.Start - lastEntry.OldBody;
        var newLast = lastEntry.NewLineStart + lastEntry.NewBody + lastBodyLength;
        return new MarkdownEdit(result, firstEntry.NewLineStart, newLast - firstEntry.NewLineStart);
    }

    /// <summary>
    /// Enter numa lista, tarefa ou citação: continua o item (e numera); num item vazio termina a lista
    /// (ou sobe um nível, se estiver aninhado). <c>null</c> deixa o Enter à caixa de texto.
    /// </summary>
    public static MarkdownEdit? Enter(string text, int selectionStart, int selectionLength)
    {
        Validate(text, selectionStart, selectionLength);
        var working = text.Remove(selectionStart, selectionLength);
        var caret = selectionStart;
        var lines = SplitLines(working);
        var li = LineIndexAt(lines, caret);
        if (InsideFence(working, lines, li)) return null;

        var line = lines[li];
        var content = working.Substring(line.Start, line.ContentEnd - line.Start);
        var prefix = ParsePrefix(content);
        if (prefix.Kind is LineKind.None or LineKind.Heading) return null;
        var caretOffset = caret - line.Start;
        if (caretOffset < prefix.BodyStart) return null;

        var eol = LineEnding(working, lines, li);
        var body = content[prefix.BodyStart..];

        if (body.Trim().Length == 0)
        {
            if (prefix.Indent > 0 && prefix.Kind != LineKind.Quote)
            {
                var remove = Math.Min(prefix.Indent, UnitOf(prefix.Kind));
                var outdented = working.Remove(line.Start, remove);
                return new MarkdownEdit(outdented, caret - remove, 0);
            }
            var cleared = working.Remove(line.Start, line.ContentEnd - line.Start);
            return new MarkdownEdit(cleared, line.Start, 0);
        }

        var indentText = content[..prefix.Indent];
        var newPrefix = prefix.Kind switch
        {
            LineKind.Numbered => indentText + (prefix.Number + 1).ToString(CultureInfo.InvariantCulture) + prefix.Separator + " ",
            LineKind.Task => ReplaceChecked(content[..prefix.BodyStart]),
            _ => content[..prefix.BodyStart]
        };

        if (prefix.Kind == LineKind.Numbered)
            working = RenumberFollowing(working, lines, li, prefix, prefix.Number + 2);

        var inserted = working.Insert(caret, eol + newPrefix);
        return new MarkdownEdit(inserted, caret + eol.Length + newPrefix.Length, 0);
    }

    private static string ReplaceChecked(string prefix)
    {
        var chars = prefix.ToCharArray();
        var open = prefix.IndexOf('[');
        if (open >= 0 && open + 1 < chars.Length) chars[open + 1] = ' ';
        return new string(chars);
    }

    /// <summary>Renumera os itens numerados seguintes do mesmo nível, saltando os aninhados.</summary>
    private static string RenumberFollowing(string text, List<TextLine> lines, int from, Prefix current, int next)
    {
        var edits = new List<(int Start, int Length, string Number)>();
        for (var i = from + 1; i < lines.Count; i++)
        {
            var content = text.Substring(lines[i].Start, lines[i].ContentEnd - lines[i].Start);
            var prefix = ParsePrefix(content);
            if (content.Trim().Length == 0) break;
            if (prefix.Kind != LineKind.None && prefix.Indent > current.Indent) continue;
            if (prefix.Kind != LineKind.Numbered || prefix.Indent != current.Indent) break;
            var digits = prefix.BodyStart - prefix.Indent - 2;
            edits.Add((lines[i].Start + prefix.Indent, digits, next.ToString(CultureInfo.InvariantCulture)));
            next++;
        }
        var builder = new StringBuilder(text);
        for (var i = edits.Count - 1; i >= 0; i--)
        {
            builder.Remove(edits[i].Start, edits[i].Length);
            builder.Insert(edits[i].Start, edits[i].Number);
        }
        return builder.ToString();
    }

    /// <summary>
    /// Tab (ou Shift+Tab) sobre itens de lista. <c>null</c> quando não há nada a indentar, para o Tab
    /// continuar a mover o foco (WCAG 2.1.2: o editor não prende o teclado).
    /// </summary>
    public static MarkdownEdit? Indent(string text, int selectionStart, int selectionLength, bool outdent)
    {
        Validate(text, selectionStart, selectionLength);
        var lines = SplitLines(text);
        var (first, last) = LineRange(lines, selectionStart, selectionLength);

        var targets = new List<(int Index, Prefix Prefix, string Content)>();
        for (var i = first; i <= last; i++)
        {
            var content = text.Substring(lines[i].Start, lines[i].ContentEnd - lines[i].Start);
            var prefix = ParsePrefix(content);
            if (prefix.Kind is LineKind.Bullet or LineKind.Numbered or LineKind.Task) targets.Add((i, prefix, content));
        }
        if (targets.Count == 0) return null;

        if (!outdent)
        {
            var firstTarget = targets[0];
            if (firstTarget.Index == 0) return null;
            var previous = text.Substring(lines[firstTarget.Index - 1].Start, lines[firstTarget.Index - 1].ContentEnd - lines[firstTarget.Index - 1].Start);
            var previousPrefix = ParsePrefix(previous);
            if (previousPrefix.Kind is not (LineKind.Bullet or LineKind.Numbered or LineKind.Task) || previousPrefix.Indent < firstTarget.Prefix.Indent) return null;
            if (targets.Any(t => t.Prefix.Indent + UnitOf(t.Prefix.Kind) > MaxIndent)) return null;
        }

        var changed = false;
        var newPrefixes = new List<string>();
        foreach (var (_, prefix, content) in targets)
        {
            var indentText = content[..prefix.Indent];
            var marker = content[prefix.Indent..prefix.BodyStart];
            string newIndent;
            if (!outdent) newIndent = indentText + new string(' ', UnitOf(prefix.Kind));
            else if (indentText.Length == 0) newIndent = indentText;
            else if (indentText[^1] == '\t') newIndent = indentText[..^1];
            else
            {
                var spaces = indentText.Length - indentText.TrimEnd(' ').Length;
                newIndent = indentText[..^Math.Min(spaces, UnitOf(prefix.Kind))];
            }
            if (newIndent != indentText) changed = true;
            newPrefixes.Add(newIndent + marker);
        }
        if (!changed) return null;

        var rewriteTargets = targets.Select(t => new Target(t.Index, lines[t.Index], t.Prefix, t.Content[..t.Prefix.Indent])).ToList();
        return ApplyPrefixes(text, lines, first, last, selectionStart, selectionLength, rewriteTargets, newPrefixes);
    }

    private static int UnitOf(LineKind kind) => kind == LineKind.Numbered ? 3 : 2;

    /// <summary>
    /// Colar um endereço sobre uma seleção de texto simples cria <c>[texto](endereço)</c>. Só http, https
    /// e mailto: nunca um esquema que o sistema operativo executasse. <c>null</c> deixa o colar normal.
    /// </summary>
    public static MarkdownEdit? PasteUrl(string text, int selectionStart, int selectionLength, string pasted)
    {
        Validate(text, selectionStart, selectionLength);
        if (selectionLength == 0 || string.IsNullOrWhiteSpace(pasted)) return null;
        var selected = text.Substring(selectionStart, selectionLength);
        if (selected.AsSpan().IndexOfAny("\r\n[]") >= 0) return null;
        if (selected.Trim().Length == 0) return null;
        if (!TryCleanUrl(pasted.Trim(), out var url)) return null;

        var link = "[" + selected + "](" + url + ")";
        var result = text.Remove(selectionStart, selectionLength).Insert(selectionStart, link);
        return new MarkdownEdit(result, selectionStart + link.Length, 0);
    }

    /// <summary>Endereços que uma nota pode abrir: http, https e mailto, sem espaços nem controlo.</summary>
    public static bool IsSafeLinkTarget(string? url) => url is not null && TryCleanUrl(url, out _);

    /// <summary>O endereço pronto a escrever numa ligação (http, https ou mailto, parênteses escapados), ou <c>null</c>.</summary>
    public static string? CleanLinkTarget(string? url) => url is not null && TryCleanUrl(url.Trim(), out var clean) ? clean : null;

    private static bool TryCleanUrl(string candidate, out string url)
    {
        url = "";
        if (candidate.Length == 0 || candidate.Length > 2048) return false;
        foreach (var c in candidate) if (char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or '\\') return false;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)) return false;
        var scheme = uri.Scheme;
        if (scheme is not ("http" or "https" or "mailto")) return false;
        if (scheme is "http" or "https" && (uri.Host.Length == 0 || !candidate.StartsWith(scheme + "://", StringComparison.OrdinalIgnoreCase))) return false;
        url = candidate.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);
        return true;
    }

    /// <summary>Ctrl+K: cria uma ligação (a palavra ou seleção vira o texto) ou desfaz a que está sob o cursor.</summary>
    public static MarkdownEdit InsertLink(string text, int selectionStart, int selectionLength)
    {
        Validate(text, selectionStart, selectionLength);
        var lines = SplitLines(text);
        var li = LineIndexAt(lines, selectionStart);
        var line = lines[li];
        var content = text.Substring(line.Start, line.ContentEnd - line.Start);
        var selectionEnd = selectionStart + selectionLength;

        foreach (Match match in LinkPattern.Matches(content))
        {
            var from = line.Start + match.Index;
            var to = from + match.Length;
            if (selectionStart < from || selectionEnd > to) continue;
            var label = match.Groups[1].Value;
            var result = text.Remove(from, match.Length).Insert(from, label);
            if (selectionLength > 0) return new MarkdownEdit(result, from, label.Length);
            var labelStart = from + 1;
            var caret = selectionStart <= labelStart ? from
                : selectionStart >= labelStart + label.Length ? from + label.Length
                : from + (selectionStart - labelStart);
            return new MarkdownEdit(result, caret, 0);
        }

        const string placeholder = "https://";
        string target;
        int targetStart;
        if (selectionLength > 0)
        {
            target = text.Substring(selectionStart, selectionLength);
            targetStart = selectionStart;
            if (target.AsSpan().IndexOfAny("\r\n[]") >= 0) return new MarkdownEdit(text, selectionStart, selectionLength);
            if (TryCleanUrl(target.Trim(), out var url) && target.Trim() == target)
            {
                var asLink = "[](" + url + ")";
                return new MarkdownEdit(text.Remove(selectionStart, selectionLength).Insert(selectionStart, asLink), selectionStart + 1, 0);
            }
        }
        else
        {
            var word = WordSegment(text, selectionStart);
            if (word.Count == 0)
            {
                const string label = "texto";
                var empty = "[" + label + "](" + placeholder + ")";
                return new MarkdownEdit(text.Insert(selectionStart, empty), selectionStart + 1, label.Length);
            }
            targetStart = word[0].Start;
            target = text[word[0].Start..word[0].End];
        }

        var link = "[" + target + "](" + placeholder + ")";
        var removeLength = selectionLength > 0 ? selectionLength : target.Length;
        var edited = text.Remove(targetStart, removeLength).Insert(targetStart, link);
        return new MarkdownEdit(edited, targetStart + target.Length + 3, placeholder.Length);
    }

    /// <summary>Embrulha as linhas selecionadas numa cerca de código, ou retira a cerca que as envolve.</summary>
    public static MarkdownEdit ToggleCodeBlock(string text, int selectionStart, int selectionLength)
    {
        Validate(text, selectionStart, selectionLength);
        var lines = SplitLines(text);
        var (first, last) = LineRange(lines, selectionStart, selectionLength);
        var eol = LineEnding(text, lines, first);

        bool IsFence(int index) => index >= 0 && index < lines.Count
            && text.AsSpan(lines[index].Start, lines[index].ContentEnd - lines[index].Start).TrimStart().StartsWith("```", StringComparison.Ordinal);

        var includesFences = last > first && IsFence(first) && IsFence(last);
        var surroundedByFences = IsFence(first - 1) && IsFence(last + 1);
        if (includesFences || surroundedByFences)
        {
            var innerFirst = includesFences ? first + 1 : first;
            var innerLast = includesFences ? last - 1 : last;
            var openIndex = innerFirst - 1;
            var closeIndex = innerLast + 1;
            if (innerLast < innerFirst)
            {
                var emptied = text.Remove(lines[openIndex].Start, lines[closeIndex].End - lines[openIndex].Start);
                return new MarkdownEdit(emptied, lines[openIndex].Start, 0);
            }
            var innerLength = lines[innerLast].ContentEnd - lines[innerFirst].Start;
            var builder = new StringBuilder(text);
            builder.Remove(lines[innerLast].ContentEnd, lines[closeIndex].ContentEnd - lines[innerLast].ContentEnd);
            builder.Remove(lines[openIndex].Start, lines[innerFirst].Start - lines[openIndex].Start);
            return new MarkdownEdit(builder.ToString(), lines[openIndex].Start, innerLength);
        }

        var wrapped = text.Insert(lines[last].ContentEnd, eol + "```").Insert(lines[first].Start, "```" + eol);
        var start = lines[first].Start + 3 + eol.Length;
        var length = lines[last].ContentEnd - lines[first].Start;
        return new MarkdownEdit(wrapped, start, length);
    }

    private const string TableHeader = "| Coluna 1 | Coluna 2 | Coluna 3 |";

    /// <summary>Insere uma tabela 3×3 (cabeçalho e duas linhas) a seguir à linha atual, com linhas em branco à volta.</summary>
    public static MarkdownEdit InsertTable(string text, int selectionStart, int selectionLength)
    {
        Validate(text, selectionStart, selectionLength);
        var lines = SplitLines(text);
        var eol = LineEnding(text, lines, LineIndexAt(lines, selectionStart + selectionLength));
        var table = string.Join(eol, TableHeader, "| --- | --- | --- |", "|   |   |   |", "|   |   |   |");
        var (result, at) = InsertBlockLine(text, lines, selectionStart + selectionLength, table, eol);
        return new MarkdownEdit(result, at + 2, "Coluna 1".Length);
    }

    /// <summary>Insere uma linha horizontal (<c>---</c>) com linhas em branco à volta; o cursor fica a seguir.</summary>
    public static MarkdownEdit InsertRule(string text, int selectionStart, int selectionLength)
    {
        Validate(text, selectionStart, selectionLength);
        var lines = SplitLines(text);
        var eol = LineEnding(text, lines, LineIndexAt(lines, selectionStart + selectionLength));
        var (result, at) = InsertBlockLine(text, lines, selectionStart + selectionLength, "---", eol);
        return new MarkdownEdit(result, at + 3 + eol.Length * 2, 0);
    }

    /// <summary>Põe <paramref name="payload"/> a seguir à linha de <paramref name="position"/>, separado por linhas em branco.</summary>
    private static (string Text, int PayloadStart) InsertBlockLine(string text, List<TextLine> lines, int position, string payload, string eol)
    {
        var li = LineIndexAt(lines, position);
        var line = lines[li];
        var lineEmpty = line.ContentEnd == line.Start;
        var before = text[..(lineEmpty ? line.Start : line.ContentEnd)];
        var lead = lineEmpty ? (li > 0 && lines[li - 1].ContentEnd > lines[li - 1].Start ? eol : "") : eol + eol;
        var rest = text[line.End..];
        var result = before + lead + payload + eol + eol + rest;
        return (result, before.Length + lead.Length);
    }

    /// <summary>Alterna a caixa de uma linha de tarefa (0 = primeira linha). <c>null</c> se a linha não for uma tarefa.</summary>
    public static string? ToggleTaskLine(string text, int lineIndex)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = SplitLines(text);
        if (lineIndex < 0 || lineIndex >= lines.Count) return null;
        var line = lines[lineIndex];
        var content = text.Substring(line.Start, line.ContentEnd - line.Start);
        var prefix = ParsePrefix(content);
        if (prefix.Kind != LineKind.Task) return null;
        var box = line.Start + prefix.Indent + 3;
        return text.Remove(box, 1).Insert(box, prefix.Checked ? " " : "x");
    }

    public static MarkdownFormatState StateAt(string text, int selectionStart, int selectionLength)
    {
        Validate(text, selectionStart, selectionLength);
        var lines = SplitLines(text);
        var li = LineIndexAt(lines, selectionStart);
        var line = lines[li];
        var content = text.Substring(line.Start, line.ContentEnd - line.Start);
        var prefix = ParsePrefix(content);

        var segments = selectionLength == 0 ? WordSegment(text, selectionStart) : SelectionSegments(text, selectionStart, selectionLength);
        bool Has(MarkdownInlineFormat format) => segments.Count > 0 && segments.All(s => Detect(text, s.Start, s.End, format).Wrapped);

        var selectionEnd = selectionStart + selectionLength;
        var inLink = LinkPattern.Matches(content).Any(m => selectionStart >= line.Start + m.Index && selectionEnd <= line.Start + m.Index + m.Length);

        MarkdownLineFormat? kind = prefix.Kind switch
        {
            LineKind.Bullet => MarkdownLineFormat.Bullet,
            LineKind.Numbered => MarkdownLineFormat.Numbered,
            LineKind.Task => MarkdownLineFormat.Task,
            LineKind.Quote => MarkdownLineFormat.Quote,
            _ => null
        };
        return new MarkdownFormatState(Has(MarkdownInlineFormat.Bold), Has(MarkdownInlineFormat.Italic), Has(MarkdownInlineFormat.Strike),
            Has(MarkdownInlineFormat.Code), inLink, prefix.Kind == LineKind.Heading ? prefix.Level : 0, kind);
    }

    /// <summary>Palavras (pedaços com letra, dígito ou símbolo) e caracteres visíveis; as quebras de linha não contam.</summary>
    public static MarkdownStats Count(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new MarkdownStats(0, 0);
        var words = 0;
        var inToken = false;
        var counts = false;
        var token = new StringBuilder();
        void Close()
        {
            if (inToken && counts && !IsDecoration(token.ToString())) words++;
            inToken = false; counts = false; token.Clear();
        }
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) { Close(); continue; }
            inToken = true;
            token.Append(c);
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c)) counts = true;
        }
        Close();

        var withoutBreaks = text.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
        var characters = new StringInfo(withoutBreaks).LengthInTextElements;
        return new MarkdownStats(words, characters);
    }

    private static bool IsDecoration(string token) =>
        Regex.IsMatch(token, @"^(\d{1,9}[.)]|\[[ xX]\])$", RegexOptions.CultureInvariant);

    private enum LineKind { None, Heading, Bullet, Numbered, Task, Quote }

    private readonly record struct TextLine(int Start, int ContentEnd, int End);

    private readonly record struct Prefix(int Indent, LineKind Kind, int BodyStart, int Number, int Level, bool Checked, char Separator);

    private static List<TextLine> SplitLines(string text)
    {
        var lines = new List<TextLine>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                var end = i + (i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1);
                lines.Add(new TextLine(start, i, end));
                i = end - 1;
                start = end;
            }
            else if (text[i] == '\n')
            {
                lines.Add(new TextLine(start, i, i + 1));
                start = i + 1;
            }
        }
        lines.Add(new TextLine(start, text.Length, text.Length));
        return lines;
    }

    private static int LineIndexAt(List<TextLine> lines, int position)
    {
        var low = 0;
        var high = lines.Count - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (lines[mid].Start <= position) low = mid; else high = mid - 1;
        }
        return low;
    }

    private static (int First, int Last) LineRange(List<TextLine> lines, int start, int length)
    {
        var first = LineIndexAt(lines, start);
        var last = LineIndexAt(lines, start + length);
        if (length > 0 && last > first && lines[last].Start == start + length) last--;
        return (first, last);
    }

    private static string LineEnding(string text, List<TextLine> lines, int index)
    {
        var line = lines[index];
        if (line.End > line.ContentEnd) return text.Substring(line.ContentEnd, line.End - line.ContentEnd);
        foreach (var other in lines)
            if (other.End > other.ContentEnd) return text.Substring(other.ContentEnd, other.End - other.ContentEnd);
        return "\n";
    }

    private static bool InsideFence(string text, List<TextLine> lines, int index)
    {
        var open = false;
        for (var i = 0; i <= index && i < lines.Count; i++)
        {
            var isFence = text.AsSpan(lines[i].Start, lines[i].ContentEnd - lines[i].Start).TrimStart().StartsWith("```", StringComparison.Ordinal);
            if (i == index) return open || isFence;
            if (isFence) open = !open;
        }
        return open;
    }

    private static Prefix ParsePrefix(string line)
    {
        var indent = 0;
        while (indent < line.Length && line[indent] is ' ' or '\t') indent++;
        var rest = line.AsSpan(indent);
        if (rest.Length == 0) return new Prefix(indent, LineKind.None, indent, 0, 0, false, '.');

        if (rest[0] == '#')
        {
            var level = 0;
            while (level < rest.Length && rest[level] == '#') level++;
            if (level <= 6 && level < rest.Length && rest[level] == ' ')
                return new Prefix(indent, LineKind.Heading, indent + level + 1, 0, level, false, '.');
            return new Prefix(indent, LineKind.None, indent, 0, 0, false, '.');
        }

        if (rest[0] is '-' or '*' or '+' && rest.Length >= 2 && rest[1] == ' ')
        {
            if (rest.Length >= 5 && rest[2] == '[' && rest[3] is ' ' or 'x' or 'X' && rest[4] == ']' && (rest.Length == 5 || rest[5] == ' '))
            {
                var bodyStart = indent + (rest.Length == 5 ? 5 : 6);
                return new Prefix(indent, LineKind.Task, bodyStart, 0, 0, rest[3] is 'x' or 'X', '.');
            }
            return new Prefix(indent, LineKind.Bullet, indent + 2, 0, 0, false, '.');
        }

        var digits = 0;
        while (digits < rest.Length && digits < 9 && char.IsAsciiDigit(rest[digits])) digits++;
        if (digits > 0 && digits + 1 < rest.Length && rest[digits] is '.' or ')' && rest[digits + 1] == ' ')
        {
            _ = int.TryParse(rest[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out var number);
            return new Prefix(indent, LineKind.Numbered, indent + digits + 2, number, 0, false, rest[digits]);
        }

        if (rest[0] == '>')
            return new Prefix(indent, LineKind.Quote, indent + (rest.Length > 1 && rest[1] == ' ' ? 2 : 1), 0, 0, false, '.');

        return new Prefix(indent, LineKind.None, indent, 0, 0, false, '.');
    }

    private static void Validate(string text, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (start < 0 || start > text.Length) throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > text.Length - start) throw new ArgumentOutOfRangeException(nameof(length));
    }
}
