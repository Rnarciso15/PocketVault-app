// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text;

namespace PocketVault.Core.Notes.Paste;

/// <summary>
/// Lê o HTML da área de transferência (Word, Google Docs, páginas web) para o documento intermédio.
/// </summary>
/// <remarks>
/// <para><b>Lista de permissão:</b> só o que o editor sabe guardar (parágrafos, títulos, listas, citações,
/// código, linhas horizontais, tabelas simples e, em linha, negrito, itálico, riscado, código e ligações
/// http/https/mailto). O resto vira texto ou desaparece (<c>script</c>, <c>style</c>, <c>iframe</c>,
/// <c>object</c>, <c>svg</c>, formulários perdem o conteúdo); atributos nunca passam para a nota, só se
/// leem para negrito/itálico/riscado e listas do Word.</para>
///
/// <para>Nada é executado nem descarregado: <c>img</c> é descartada sem pedir o endereço e as ligações
/// passam por <see cref="MarkdownEditing.CleanLinkTarget"/> (recusa <c>javascript:</c>, <c>data:</c>,
/// <c>vbscript:</c>, <c>file:</c> e relativos).</para>
///
/// <para>Limites: acima de <see cref="MaximumInputLength"/> caracteres fica o texto simples; a árvore não
/// passa de <see cref="MaximumDepth"/> níveis (o que for mais fundo é texto), para uma página hostil não
/// esgotar a pilha.</para>
/// </remarks>
public static class HtmlPasteReader
{
    public const int MaximumInputLength = 2_000_000;
    public const int MaximumDepth = 128;
    private const int MaximumTableRows = 1_000;

    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal)
    {
        "script", "style", "head", "title", "template", "iframe", "frame", "frameset", "object", "embed", "applet",
        "svg", "math", "noscript", "noembed", "noframes", "xml", "meta", "link", "base", "button", "select", "option",
        "optgroup", "textarea", "input", "canvas", "audio", "video", "picture", "map", "area", "img", "source", "track",
        "param", "datalist", "output", "progress", "meter", "dialog", "portal", "slot"
    };

    private static readonly HashSet<string> RawText = new(StringComparer.Ordinal)
    {
        "script", "style", "textarea", "title", "xmp", "iframe", "noembed", "noframes", "noscript", "plaintext", "template", "xml"
    };

    private static readonly HashSet<string> Void = new(StringComparer.Ordinal)
    {
        "br", "hr", "img", "input", "meta", "link", "col", "wbr", "area", "base", "source", "track", "param", "embed", "keygen"
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.Ordinal)
    {
        "p", "div", "section", "article", "header", "footer", "main", "aside", "nav", "figure", "figcaption", "address",
        "center", "dd", "dt", "dl", "details", "summary", "form", "fieldset", "legend", "body", "html", "caption"
    };

    /// <summary>O Markdown do HTML (fragmento ou formato «HTML Format» do Windows), ou <c>null</c> se não sobrar nada.</summary>
    public static string? ToMarkdown(string? html)
    {
        var blocks = Read(html);
        if (blocks is null) return null;
        var markdown = PastedMarkdownWriter.Write(blocks);
        return markdown.Trim().Length == 0 ? null : markdown;
    }

    public static IReadOnlyList<PasteBlock>? Read(string? html)
    {
        if (string.IsNullOrEmpty(html) || html.Length > MaximumInputLength) return null;
        var fragment = ExtractFragment(html);
        var root = Parse(fragment);
        var walker = new Walker();
        walker.Walk(root);
        walker.Flush();
        return walker.Output;
    }

    /// <summary>
    /// O «HTML Format» do Windows traz um cabeçalho (<c>Version:</c>, <c>StartHTML:</c>…) com posições em
    /// bytes. Usam-se os comentários <c>StartFragment</c>/<c>EndFragment</c>, que não dependem da codificação.
    /// </summary>
    internal static string ExtractFragment(string html)
    {
        const string start = "<!--StartFragment-->";
        const string end = "<!--EndFragment-->";
        var from = html.IndexOf(start, StringComparison.OrdinalIgnoreCase);
        var to = html.LastIndexOf(end, StringComparison.OrdinalIgnoreCase);
        if (from >= 0 && to > from) return html[(from + start.Length)..to];
        if (html.StartsWith("Version:", StringComparison.Ordinal))
        {
            var tag = html.IndexOf('<');
            return tag >= 0 ? html[tag..] : "";
        }
        return html;
    }

    internal sealed class Node
    {
        public string? Tag;
        public string? Text;
        public Dictionary<string, string>? Attributes;
        public readonly List<Node> Children = [];
        public Node? Parent;

        public string? Attribute(string name) => Attributes is not null && Attributes.TryGetValue(name, out var value) ? value : null;
    }

    internal static Node Parse(string html)
    {
        var root = new Node { Tag = "#root" };
        var stack = new List<Node> { root };
        var index = 0;
        var text = new StringBuilder();

        void FlushText()
        {
            if (text.Length == 0) return;
            var current = stack[^1];
            current.Children.Add(new Node { Text = WebUtility.HtmlDecode(text.ToString()), Parent = current });
            text.Clear();
        }

        while (index < html.Length)
        {
            var c = html[index];
            if (c != '<' || index + 1 >= html.Length) { text.Append(c); index++; continue; }

            var next = html[index + 1];
            if (next == '!' || next == '?')
            {
                FlushText();
                if (string.CompareOrdinal(html, index, "<!--", 0, 4) == 0)
                {
                    var close = html.IndexOf("-->", index + 4, StringComparison.Ordinal);
                    index = close < 0 ? html.Length : close + 3;
                }
                else
                {
                    var close = html.IndexOf('>', index + 2);
                    index = close < 0 ? html.Length : close + 1;
                }
                continue;
            }

            var isEnd = next == '/';
            var nameStart = index + (isEnd ? 2 : 1);
            if (nameStart >= html.Length || !char.IsAsciiLetter(html[nameStart])) { text.Append(c); index++; continue; }

            FlushText();
            var nameEnd = nameStart;
            while (nameEnd < html.Length && (char.IsAsciiLetterOrDigit(html[nameEnd]) || html[nameEnd] is ':' or '-' or '_')) nameEnd++;
            var name = html[nameStart..nameEnd].ToLowerInvariant();
            var (attributes, tagEnd, selfClosing) = ReadAttributes(html, nameEnd);
            index = tagEnd;

            if (isEnd) { Close(stack, name); continue; }

            if (RawText.Contains(name))
            {
                // O conteúdo destes elementos nunca é HTML a ler: salta-se até ao fecho, sem o guardar.
                var close = html.IndexOf("</" + name, index, StringComparison.OrdinalIgnoreCase);
                index = close < 0 ? html.Length : Math.Max(index, html.IndexOf('>', close) is var gt and >= 0 ? gt + 1 : html.Length);
                continue;
            }

            ImpliedClose(stack, name);
            var parent = stack[^1];
            var node = new Node { Tag = name, Attributes = attributes, Parent = parent };
            if (stack.Count > MaximumDepth)
            {
                // Demasiado fundo: o que vier dentro fica como texto do nível atual.
                if (name == "br") parent.Children.Add(new Node { Tag = "br", Parent = parent });
                continue;
            }
            parent.Children.Add(node);
            if (!selfClosing && !Void.Contains(name)) stack.Add(node);
        }
        FlushText();
        return root;
    }

    private static (Dictionary<string, string>? Attributes, int End, bool SelfClosing) ReadAttributes(string html, int index)
    {
        Dictionary<string, string>? attributes = null;
        var selfClosing = false;
        while (index < html.Length)
        {
            var c = html[index];
            if (c == '>') return (attributes, index + 1, selfClosing);
            if (c == '/') { selfClosing = true; index++; continue; }
            if (char.IsWhiteSpace(c)) { index++; continue; }
            selfClosing = false;
            var nameStart = index;
            while (index < html.Length && !char.IsWhiteSpace(html[index]) && html[index] is not ('=' or '>' or '/')) index++;
            var name = html[nameStart..index].ToLowerInvariant();
            while (index < html.Length && char.IsWhiteSpace(html[index])) index++;
            var value = "";
            if (index < html.Length && html[index] == '=')
            {
                index++;
                while (index < html.Length && char.IsWhiteSpace(html[index])) index++;
                if (index < html.Length && html[index] is '"' or '\'')
                {
                    var quote = html[index];
                    var close = html.IndexOf(quote, index + 1);
                    if (close < 0) close = html.Length;
                    value = html[(index + 1)..close];
                    index = Math.Min(close + 1, html.Length);
                }
                else
                {
                    var valueStart = index;
                    while (index < html.Length && !char.IsWhiteSpace(html[index]) && html[index] != '>') index++;
                    value = html[valueStart..index];
                }
            }
            if (name.Length > 0 && name.Length <= 64)
            {
                attributes ??= new Dictionary<string, string>(StringComparer.Ordinal);
                attributes.TryAdd(name, WebUtility.HtmlDecode(value));
            }
        }
        return (attributes, html.Length, selfClosing);
    }

    private static void Close(List<Node> stack, string name)
    {
        for (var i = stack.Count - 1; i > 0; i--)
        {
            if (stack[i].Tag != name) continue;
            stack.RemoveRange(i, stack.Count - i);
            return;
        }
    }

    /// <summary>As regras de fecho implícito que importam: «p» antes de um bloco, «li», «tr», «td» e «th».</summary>
    private static void ImpliedClose(List<Node> stack, string name)
    {
        if (name is "p" or "div" or "ul" or "ol" or "table" or "pre" or "blockquote" or "hr" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            if (stack.Count > 1 && stack[^1].Tag == "p") stack.RemoveAt(stack.Count - 1);
        switch (name)
        {
            case "li": CloseUntil(stack, "li", "ul", "ol"); break;
            case "tr": CloseUntil(stack, "tr", "table"); break;
            case "td" or "th": CloseUntil(stack, "td", "tr", "table"); CloseUntil(stack, "th", "tr", "table"); break;
        }
    }

    private static void CloseUntil(List<Node> stack, string tag, params string[] scope)
    {
        for (var i = stack.Count - 1; i > 0; i--)
        {
            if (stack[i].Tag == tag) { stack.RemoveRange(i, stack.Count - i); return; }
            if (scope.Contains(stack[i].Tag)) return;
        }
    }

    private sealed class Walker
    {
        public readonly List<PasteBlock> Output = [];
        private List<PasteRun> _runs = [];
        private PasteBlockKind _kind = PasteBlockKind.Paragraph;
        private int _level;
        private bool _ordered;
        private int _quote;
        private readonly List<bool> _lists = [];

        public void Flush()
        {
            if (_runs.Any(run => run.Text.Any(c => !char.IsWhiteSpace(c) && c is not '​' and not '﻿')))
            {
                // Um título já é negrito: um «<b>» dentro dele não acrescenta marcadores.
                var runs = _kind == PasteBlockKind.Heading ? _runs.Select(run => run with { Style = run.Style & ~PasteStyle.Bold }).ToList() : _runs;
                Output.Add(new PasteBlock { Kind = _kind, Level = _level, Ordered = _ordered, QuoteDepth = _quote, Runs = runs });
                _kind = PasteBlockKind.Paragraph;
                _level = 0;
            }
            _runs = [];
        }

        private void Begin(PasteBlockKind kind, int level = 0, bool ordered = false)
        {
            Flush();
            _kind = kind;
            _level = level;
            _ordered = ordered;
        }

        public void Walk(Node node, PasteStyle style = PasteStyle.None, string? url = null)
        {
            foreach (var child in node.Children) Visit(child, style, url);
        }

        private void Visit(Node node, PasteStyle style, string? url)
        {
            if (node.Tag is null)
            {
                var text = (node.Text ?? "").Replace('\r', ' ').Replace('\n', ' ');
                if (text.Length > 0) _runs.Add(new PasteRun(text, style, url));
                return;
            }

            var tag = node.Tag;
            if (Dropped.Contains(tag) || IsWordListMarker(node)) return;
            style = Styled(node, style);

            switch (tag)
            {
                case "br": _runs.Add(new PasteRun("\n", style, url)); return;
                case "hr": Flush(); Output.Add(new PasteBlock { Kind = PasteBlockKind.Rule, QuoteDepth = _quote }); return;
                case "a":
                    var href = MarkdownEditing.CleanLinkTarget(node.Attribute("href"));
                    Walk(node, style, url ?? href);
                    return;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    Begin(PasteBlockKind.Heading, tag[1] - '0');
                    Walk(node, style & ~PasteStyle.Bold, url);
                    Flush();
                    return;
                case "ul" or "ol":
                    Flush();
                    _lists.Add(tag == "ol");
                    Walk(node, style, url);
                    Flush();
                    _lists.RemoveAt(_lists.Count - 1);
                    return;
                case "li":
                    Begin(PasteBlockKind.ListItem, Math.Max(0, _lists.Count - 1), _lists.Count > 0 && _lists[^1]);
                    Walk(node, style, url);
                    Flush();
                    return;
                case "blockquote":
                    Flush();
                    _quote++;
                    Walk(node, style, url);
                    Flush();
                    _quote--;
                    return;
                case "pre":
                    Flush();
                    Output.Add(new PasteBlock { Kind = PasteBlockKind.Code, Code = RawTextOf(node), Language = LanguageOf(node), QuoteDepth = _quote });
                    return;
                case "table":
                    Flush();
                    Output.Add(new PasteBlock { Kind = PasteBlockKind.Table, Rows = RowsOf(node), QuoteDepth = _quote });
                    return;
            }

            if (Blocks.Contains(tag))
            {
                if (WordListLevel(node) is { } level)
                {
                    Begin(PasteBlockKind.ListItem, level, WordListIsOrdered(node));
                    Walk(node, style, url);
                    Flush();
                    return;
                }
                Flush();
                Walk(node, style, url);
                Flush();
                return;
            }
            Walk(node, style, url);
        }

        private List<List<List<PasteRun>>> RowsOf(Node table)
        {
            var rows = new List<List<List<PasteRun>>>();
            foreach (var tr in Descendants(table, "tr", stopAt: "table"))
            {
                if (rows.Count >= MaximumTableRows) break;
                var cells = new List<List<PasteRun>>();
                foreach (var cell in tr.Children.Where(c => c.Tag is "td" or "th"))
                {
                    var inner = new Walker();
                    inner.Walk(cell);
                    // Uma célula é uma linha: blocos dentro dela juntam-se com espaços.
                    var runs = new List<PasteRun>();
                    foreach (var run in inner.AllRuns()) runs.Add(run);
                    cells.Add(runs);
                }
                if (cells.Count > 0) rows.Add(cells);
            }
            return rows;
        }

        private IEnumerable<PasteRun> AllRuns()
        {
            Flush();
            var first = true;
            foreach (var block in Output)
            {
                if (!first) yield return new PasteRun(" ");
                first = false;
                if (block.Kind == PasteBlockKind.Table && block.Rows is not null)
                {
                    foreach (var run in block.Rows.SelectMany(r => r).SelectMany(c => c.Append(new PasteRun(" ")))) yield return run;
                }
                else if (block.Kind == PasteBlockKind.Code) yield return new PasteRun(block.Code ?? "", PasteStyle.Code);
                else foreach (var run in block.Runs) yield return run;
            }
        }
    }

    private static IEnumerable<Node> Descendants(Node node, string tag, string stopAt)
    {
        foreach (var child in node.Children)
        {
            if (child.Tag == tag) { yield return child; continue; }
            if (child.Tag == stopAt || child.Tag is null) continue;
            foreach (var nested in Descendants(child, tag, stopAt)) yield return nested;
        }
    }

    private static string RawTextOf(Node node)
    {
        var output = new StringBuilder();
        void Collect(Node current)
        {
            foreach (var child in current.Children)
            {
                if (child.Tag is null) output.Append(child.Text);
                else if (child.Tag == "br") output.Append('\n');
                else if (!Dropped.Contains(child.Tag)) Collect(child);
                if (child.Tag is "div" or "p" && output.Length > 0 && output[^1] != '\n') output.Append('\n');
            }
        }
        Collect(node);
        return output.ToString().Replace(' ', ' ');
    }

    private static string? LanguageOf(Node pre)
    {
        foreach (var candidate in new[] { pre }.Concat(pre.Children.Where(c => c.Tag == "code")))
        {
            foreach (var name in (candidate.Attribute("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (name.StartsWith("language-", StringComparison.OrdinalIgnoreCase)) return name[9..];
                if (name.StartsWith("lang-", StringComparison.OrdinalIgnoreCase)) return name[5..];
            }
        }
        return null;
    }

    /// <summary>Negrito, itálico, riscado e código pelo nome do elemento e pelo atributo <c>style</c> (Google Docs).</summary>
    private static PasteStyle Styled(Node node, PasteStyle style)
    {
        style |= node.Tag switch
        {
            "b" or "strong" => PasteStyle.Bold,
            "i" or "em" or "cite" or "var" or "dfn" => PasteStyle.Italic,
            "s" or "strike" or "del" => PasteStyle.Strike,
            "code" or "kbd" or "samp" or "tt" => PasteStyle.Code,
            _ => PasteStyle.None
        };
        if (node.Attribute("style") is not { Length: > 0 } css) return style;
        foreach (var declaration in css.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon <= 0) continue;
            var property = declaration[..colon].Trim().ToLowerInvariant();
            var value = declaration[(colon + 1)..].Trim().ToLowerInvariant();
            switch (property)
            {
                case "font-weight":
                    if (value is "bold" or "bolder" || (int.TryParse(value, out var weight) && weight >= 600)) style |= PasteStyle.Bold;
                    else if (value is "normal" or "lighter" || (int.TryParse(value, out var light) && light < 600)) style &= ~PasteStyle.Bold;
                    break;
                case "font-style":
                    if (value is "italic" or "oblique") style |= PasteStyle.Italic;
                    else if (value == "normal") style &= ~PasteStyle.Italic;
                    break;
                case "text-decoration" or "text-decoration-line":
                    if (value.Contains("line-through", StringComparison.Ordinal)) style |= PasteStyle.Strike;
                    break;
            }
        }
        return style;
    }

    private static int? WordListLevel(Node node)
    {
        var css = node.Attribute("style") ?? "";
        var at = css.IndexOf("mso-list:", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var value = css[(at + 9)..];
        var semicolon = value.IndexOf(';');
        if (semicolon >= 0) value = value[..semicolon];
        if (value.Trim().Equals("ignore", StringComparison.OrdinalIgnoreCase) || value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
        var level = value.IndexOf("level", StringComparison.OrdinalIgnoreCase);
        if (level < 0) return 0;
        var digits = new string(value[(level + 5)..].TakeWhile(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var parsed) ? Math.Clamp(parsed - 1, 0, 8) : 0;
    }

    private static bool IsWordListMarker(Node node) =>
        node.Tag == "span" && (node.Attribute("style") ?? "").Replace(" ", "", StringComparison.Ordinal).Contains("mso-list:ignore", StringComparison.OrdinalIgnoreCase);

    private static bool WordListIsOrdered(Node node)
    {
        var marker = FindMarker(node);
        if (marker is null) return false;
        var text = RawTextOf(marker).Trim();
        return text.Length > 1 && text[^1] is '.' or ')' && text[..^1].All(char.IsLetterOrDigit);
    }

    private static Node? FindMarker(Node node)
    {
        foreach (var child in node.Children)
        {
            if (IsWordListMarker(child)) return child;
            if (child.Tag is not null && FindMarker(child) is { } nested) return nested;
        }
        return null;
    }
}
