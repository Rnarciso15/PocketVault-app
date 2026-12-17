// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using System.Text.RegularExpressions;

namespace PocketVault.Core.Notes;

/// <summary>Uma imagem já decifrada, para embutir na exportação HTML (só com confirmação).</summary>
public sealed record NoteHtmlImage(string MediaType, byte[] Data);

/// <summary>
/// Exporta uma nota para um ficheiro HTML estático, seguro e autocontido.
/// </summary>
/// <remarks>
/// <para><b>Seguro por construção:</b> nenhum <c>script</c>, nenhum atributo de evento; todo o texto passa
/// por <c>Encode</c> (escape de <c>&amp; &lt; &gt; " '</c>); as ligações só existem se forem http, https ou mailto
/// (<see cref="MarkdownEditing.IsSafeLinkTarget"/>) e levam <c>rel="noopener noreferrer"</c>; uma política
/// de conteúdos no próprio ficheiro (<c>default-src 'none'</c>) impede pedidos externos mesmo que algo escape.
/// O estilo vai embutido (<c>style-src 'unsafe-inline'</c>, sem scripts).</para>
///
/// <para><b>Imagens</b> (<c>![texto](pv-doc:id)</c>): só entram como <c>data:</c> se quem chama passar um
/// <c>resolver</c> — a aplicação só o faz depois de a pessoa confirmar que quer as imagens no ficheiro em
/// claro. Sem ele fica o texto alternativo. Os tipos aceites são PNG, JPEG, GIF e WebP.</para>
///
/// <para>O HTML é gerado a partir dos mesmos blocos que o editor mostra (<see cref="NoteDocument.Split"/>):
/// títulos 1–6, parágrafos, listas (aninhadas pela indentação), tarefas (☐/☑, sem formulários), citações,
/// código, linhas horizontais e tabelas GFM.</para>
/// </remarks>
public static partial class NoteHtmlExport
{
    private const string Csp = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";
    private static readonly HashSet<string> ImageTypes = new(StringComparer.Ordinal) { "image/png", "image/jpeg", "image/gif", "image/webp" };

    [GeneratedRegex(@"!\[([^\]\r\n]{0,500})\]\(pv-doc:([A-Za-z0-9\-]{1,64})\)", RegexOptions.CultureInvariant)]
    private static partial Regex ImagePattern();

    /// <summary>Os identificadores de imagens (<c>pv-doc:</c>) que a nota referencia, por ordem e sem repetições.</summary>
    public static IReadOnlyList<string> ImageReferences(string? markdown) =>
        string.IsNullOrEmpty(markdown) ? [] : ImagePattern().Matches(markdown).Select(m => m.Groups[2].Value).Distinct(StringComparer.Ordinal).ToList();

    public static string Render(string? title, string? markdown, Func<string, NoteHtmlImage?>? resolver = null)
    {
        var heading = string.IsNullOrWhiteSpace(title) ? "Nota" : title.Trim();
        var body = new StringBuilder();
        var blocks = NoteDocument.Split(markdown ?? "");
        var lists = new Stack<(int Indent, string Tag)>();
        var inQuote = false;

        void CloseLists(int toIndent = -1)
        {
            while (lists.Count > 0 && lists.Peek().Indent > toIndent) body.Append("</li></").Append(lists.Pop().Tag).Append(">\n");
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var isList = block.Kind is NoteBlockKind.Bullet or NoteBlockKind.Numbered or NoteBlockKind.Task;
            if (!isList && block.Kind != NoteBlockKind.Blank) CloseLists();
            if (block.Kind != NoteBlockKind.Quote && inQuote) { body.Append("</blockquote>\n"); inQuote = false; }

            switch (block.Kind)
            {
                case NoteBlockKind.Blank:
                    if (i + 1 < blocks.Count && blocks[i + 1].Kind is not (NoteBlockKind.Bullet or NoteBlockKind.Numbered or NoteBlockKind.Task)) CloseLists();
                    break;
                case NoteBlockKind.Heading:
                    var level = Math.Clamp(block.HeadingLevel, 1, 6);
                    body.Append("<h").Append(level).Append('>').Append(Inline(block.Text, resolver)).Append("</h").Append(level).Append(">\n");
                    break;
                case NoteBlockKind.Rule:
                    body.Append("<hr>\n");
                    break;
                case NoteBlockKind.Code:
                    var language = block.Language is { Length: > 0 } lang && lang.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '#' or '-' or '_')
                        ? " class=\"language-" + Encode(lang) + "\"" : "";
                    body.Append("<pre><code").Append(language).Append('>').Append(Encode(block.Text)).Append("</code></pre>\n");
                    break;
                case NoteBlockKind.Quote:
                    if (!inQuote) { body.Append("<blockquote>\n"); inQuote = true; }
                    body.Append("<p>").Append(Inline(block.Text, resolver)).Append("</p>\n");
                    break;
                case NoteBlockKind.Bullet or NoteBlockKind.Numbered or NoteBlockKind.Task:
                    var indent = NoteDocument.IndentOf(block);
                    var tag = block.Kind == NoteBlockKind.Numbered ? "ol" : "ul";
                    if (lists.Count > 0 && lists.Peek().Indent > indent) CloseLists(indent);
                    if (lists.Count == 0 || lists.Peek().Indent < indent)
                    {
                        body.Append('<').Append(tag).Append(block.Kind == NoteBlockKind.Task ? " class=\"tasks\"" : "").Append(">\n<li>");
                        lists.Push((indent, tag));
                    }
                    else body.Append("</li>\n<li>");
                    if (block.Kind == NoteBlockKind.Task)
                        body.Append(block.IsChecked ? "<span class=\"box\" aria-label=\"Concluída\">☑</span> " : "<span class=\"box\" aria-label=\"Por fazer\">☐</span> ");
                    body.Append(Inline(block.Text, resolver));
                    break;
                default:
                    if (MarkdownTable.TryParse(block.Text) is { } table) body.Append(Table(table, resolver));
                    else body.Append("<p>").Append(string.Join("<br>\n", block.Text.Split('\n').Select(line => Inline(line, resolver)))).Append("</p>\n");
                    break;
            }
        }
        CloseLists();
        if (inQuote) body.Append("</blockquote>\n");

        return "<!DOCTYPE html>\n<html lang=\"pt-PT\">\n<head>\n<meta charset=\"utf-8\">\n"
            + "<meta http-equiv=\"Content-Security-Policy\" content=\"" + Csp + "\">\n"
            + "<meta name=\"referrer\" content=\"no-referrer\">\n"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            + "<title>" + Encode(heading) + "</title>\n<style>\n" + Style + "</style>\n</head>\n<body>\n<main>\n"
            + "<h1 class=\"title\">" + Encode(heading) + "</h1>\n" + body + "</main>\n</body>\n</html>\n";
    }

    private static string Table(MarkdownTable table, Func<string, NoteHtmlImage?>? resolver)
    {
        var output = new StringBuilder("<table>\n");
        for (var r = 0; r < table.RowCount; r++)
        {
            if (r == 0) output.Append("<thead>\n");
            if (r == 1) output.Append("<tbody>\n");
            output.Append("<tr>");
            for (var c = 0; c < table.ColumnCount; c++)
            {
                var cell = r == 0 ? "th" : "td";
                var align = table.Alignments[c] switch
                {
                    MarkdownTableAlignment.Left => " style=\"text-align:left\"",
                    MarkdownTableAlignment.Center => " style=\"text-align:center\"",
                    MarkdownTableAlignment.Right => " style=\"text-align:right\"",
                    _ => ""
                };
                output.Append('<').Append(cell).Append(align).Append('>').Append(Inline(table.Grid[r][c], resolver)).Append("</").Append(cell).Append('>');
            }
            output.Append("</tr>\n");
            if (r == 0) output.Append("</thead>\n");
        }
        if (table.RowCount > 1) output.Append("</tbody>\n");
        return output.Append("</table>\n").ToString();
    }

    /// <summary>Texto em linha: imagens referenciadas primeiro, depois os marcadores que o editor conhece.</summary>
    internal static string Inline(string text, Func<string, NoteHtmlImage?>? resolver)
    {
        var output = new StringBuilder();
        var last = 0;
        foreach (Match match in ImagePattern().Matches(text))
        {
            output.Append(Spans(text[last..match.Index]));
            output.Append(Image(match.Groups[1].Value, match.Groups[2].Value, resolver));
            last = match.Index + match.Length;
        }
        output.Append(Spans(text[last..]));
        return output.ToString();
    }

    private static string Image(string alt, string id, Func<string, NoteHtmlImage?>? resolver)
    {
        var label = Encode(alt.Length == 0 ? "Imagem" : alt);
        var image = resolver?.Invoke(id);
        if (image is null || !ImageTypes.Contains(image.MediaType) || image.Data.Length == 0)
            return "<span class=\"image\">[" + label + "]</span>";
        return "<img alt=\"" + label + "\" src=\"data:" + image.MediaType + ";base64," + Convert.ToBase64String(image.Data) + "\">";
    }

    private static string Spans(string text)
    {
        var output = new StringBuilder();
        foreach (var inline in MarkdownDocument.ParseInlines(text))
        {
            var encoded = Encode(inline.Text);
            output.Append(inline.Kind switch
            {
                MarkdownInlineKind.Bold => "<strong>" + encoded + "</strong>",
                MarkdownInlineKind.Italic => "<em>" + encoded + "</em>",
                MarkdownInlineKind.Strike => "<del>" + encoded + "</del>",
                MarkdownInlineKind.Code => "<code>" + encoded + "</code>",
                MarkdownInlineKind.Link when MarkdownEditing.IsSafeLinkTarget(inline.Url) =>
                    "<a href=\"" + Encode(inline.Url) + "\" rel=\"noopener noreferrer\">" + encoded + "</a>",
                _ => encoded
            });
        }
        return output.ToString();
    }

    /// <summary>Escapa o que o HTML interpreta; o resto do texto (acentos incluídos) fica como está.</summary>
    internal static string Encode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var output = new StringBuilder(text.Length + 16);
        foreach (var c in text)
            output.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&#39;", _ => c.ToString() });
        return output.ToString();
    }

    private const string Style = """
        :root { color-scheme: light dark; }
        body { margin: 0; background: #ffffff; color: #1b1f24; font: 16px/1.6 "Segoe UI", system-ui, sans-serif; }
        main { max-width: 720px; margin: 0 auto; padding: 32px 20px 64px; }
        h1.title { font-size: 1.9em; margin-top: 0; }
        h1, h2, h3, h4, h5, h6 { line-height: 1.3; }
        code, pre { font-family: Consolas, "Cascadia Mono", monospace; }
        pre { background: #f2f4f7; padding: 12px 14px; border-radius: 8px; overflow-x: auto; }
        :not(pre) > code { background: #f2f4f7; padding: 1px 4px; border-radius: 4px; }
        blockquote { margin: 0 0 1em; padding: 0 0 0 14px; border-left: 3px solid #c3c9d2; color: #4a525e; font-style: italic; }
        table { border-collapse: collapse; margin: 0 0 1em; }
        th, td { border: 1px solid #c3c9d2; padding: 6px 10px; }
        ul.tasks { list-style: none; padding-left: 1.2em; }
        img { max-width: 100%; height: auto; }
        a { color: #1f5fbf; }
        @media (prefers-color-scheme: dark) {
          body { background: #15181d; color: #e6e9ee; }
          pre, :not(pre) > code { background: #23272e; }
          blockquote { color: #b5bcc7; border-color: #4a525e; }
          th, td { border-color: #4a525e; }
          a { color: #8bb4f5; }
        }

        """;
}
