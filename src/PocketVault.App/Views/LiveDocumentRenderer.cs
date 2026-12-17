// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using PocketVault.App.Presentation;
using PocketVault.Core.Notes;

using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;

namespace PocketVault.App.Views;

/// <summary>
/// Um troço de uma linha desenhada: <c>Src..Src+SrcLen</c> do texto cru aparece como <c>Disp..Disp+DispLen</c> do que se vê.
/// <c>DispLen == 0</c> é um marcador escondido; <c>SrcLen == 0</c> é só desenho (a barra de uma tabela, o enchimento das células).
/// </summary>
internal readonly record struct LineSegment(int Src, int SrcLen, int Disp, int DispLen);

/// <summary>Uma linha da tabela já medida: o papel (cabeçalho, alinhamento, corpo) e a largura de cada coluna em carateres.</summary>
internal sealed record TableLine(string Role, int[] Widths, IReadOnlyList<NoteEditorEngine.TableCell> Cells);

/// <summary>A chave que decide se um parágrafo desenhado ainda serve: igual, não se mexe nele.</summary>
internal readonly record struct LineKey(LiveLine Info, bool Active, string Extra, double Scale);

/// <summary>Uma linha do Markdown e o seu parágrafo. O parágrafo só tem <see cref="Run"/>s, por isso os índices de carateres são os do texto que se vê.</summary>
internal sealed class LiveLineView
{
    public required Paragraph Paragraph { get; init; }
    public int Index { get; set; }
    public string Raw { get; set; } = "";
    public LiveLine Info { get; set; } = new(LiveLineKind.Blank, "");
    public bool Active { get; set; }
    public LineKey Key { get; set; }
    public List<LineSegment> Segments { get; } = [];
    public int DisplayLength { get; set; }

    /// <summary>Coluna do texto cru → coluna do que se vê (um marcador escondido cai no início do que vem a seguir).</summary>
    public int SourceToDisplay(int column)
    {
        foreach (var segment in Segments)
        {
            if (segment.SrcLen == 0) continue;
            if (column < segment.Src || column >= segment.Src + segment.SrcLen) continue;
            return segment.DispLen == segment.SrcLen ? segment.Disp + (column - segment.Src) : column == segment.Src ? segment.Disp : segment.Disp + segment.DispLen;
        }
        return DisplayLength;
    }

    /// <summary>Coluna do que se vê → coluna do texto cru. Só desenho (enchimento, glifos) cai no limite do troço de origem.</summary>
    public int DisplayToSource(int column)
    {
        foreach (var segment in Segments)
        {
            if (segment.DispLen == 0 || column < segment.Disp || column >= segment.Disp + segment.DispLen) continue;
            if (segment.SrcLen == 0) return segment.Src;
            return segment.DispLen == segment.SrcLen ? segment.Src + (column - segment.Disp) : column == segment.Disp ? segment.Src : segment.Src + segment.SrcLen;
        }
        return Raw.Length;
    }
}

/// <summary>
/// Desenha uma linha de Markdown como um <see cref="Paragraph"/> de <see cref="Run"/>s: os marcadores aparecem esmaecidos na linha
/// ativa e desaparecem nas outras (a formatação fica à vista), como o editor ao vivo da Web. Cores e tipos de letra vêm dos
/// tokens <c>Pv.*</c>; nada aqui insere HTML nem executa conteúdo da nota.
/// </summary>
internal sealed class LiveDocumentRenderer
{
    private readonly FrameworkElement _host;
    private readonly double _scale;
    private readonly double _size;

    public LiveDocumentRenderer(FrameworkElement host, double scale)
    {
        _host = host;
        _scale = scale;
        _size = 15 * scale;
    }

    public double Scale => _scale;

    private Brush Text => Resolve("Pv.Text1");
    private Brush Muted => Resolve("Pv.Text2");
    private Brush Faint => Resolve("Pv.Text3");
    private Brush Accent => Resolve("Pv.Accent");
    private Brush Surface => Resolve("Pv.Surface1");
    private Brush Border => Resolve("Pv.BorderStrong");
    private Brush Subtle => Resolve("Pv.BorderSubtle");
    private FontFamily Ui => (FontFamily?)_host.TryFindResource("Pv.Font.Ui") ?? new FontFamily("Segoe UI");
    private FontFamily Mono => (FontFamily?)_host.TryFindResource("Pv.Font.Mono") ?? new FontFamily("Consolas");

    private readonly Dictionary<string, Brush> _brushes = [];

    private Brush Resolve(string key)
    {
        if (_brushes.TryGetValue(key, out var cached)) return cached;
        var brush = _host.TryFindResource(key) as Brush ?? CodePalette.Resolve(null, key, 0x9E, 0xA2, 0xAB);
        _brushes[key] = brush;
        return brush;
    }

    // --- Tabelas -------------------------------------------------------------------------------------------------------------

    /// <summary>Por linha: o papel e as larguras das colunas se a linha pertencer a uma tabela GFM bem formada; senão <c>null</c>.</summary>
    public static TableLine?[] DetectTables(IReadOnlyList<string> lines, IReadOnlyList<LiveLine> infos)
    {
        var result = new TableLine?[lines.Count];
        var index = 0;
        while (index < lines.Count)
        {
            if (infos[index].Kind != LiveLineKind.Paragraph || !lines[index].Contains('|')) { index++; continue; }
            var end = index;
            while (end + 1 < lines.Count && infos[end + 1].Kind == LiveLineKind.Paragraph && lines[end + 1].Contains('|')) end++;
            if (end > index && MarkdownTable.TryParse(string.Join("\n", lines.Skip(index).Take(end - index + 1))) is { } table)
            {
                var rows = Enumerable.Range(index, end - index + 1).Select(i => NoteEditorEngine.SplitRow(lines[i])!).ToList();
                var widths = new int[table.ColumnCount];
                for (var r = 0; r < rows.Count; r++)
                {
                    if (r == 1) continue;
                    for (var c = 0; c < Math.Min(widths.Length, rows[r].Count); c++)
                        widths[c] = Math.Max(widths[c], VisibleLength(lines[index + r], rows[r][c].Cs, rows[r][c].Ce));
                }
                for (var r = 0; r < rows.Count; r++)
                    result[index + r] = new TableLine(r == 0 ? "head" : r == 1 ? "delim" : "body", widths, rows[r]);
            }
            index = end + 1;
        }
        return result;
    }

    private static int VisibleLength(string raw, int from, int to)
    {
        var total = 0;
        void Walk(IEnumerable<LiveInline> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Kind == LiveInlineKind.Text) total += node.End - node.Start;
                else if (node.Kind == LiveInlineKind.Code) total += node.CloseStart - node.OpenEnd;
                else Walk(node.Children);
            }
        }
        Walk(LiveMarkdown.ParseInlines(raw, from, to));
        return total;
    }

    // --- Desenho de uma linha -----------------------------------------------------------------------------------------------

    private sealed class Style
    {
        public bool Bold, Italic, Strike, Code, Link;
        public Brush? Foreground;
        public string? Href;
        public Style Clone() => (Style)MemberwiseClone();
    }

    private readonly record struct Piece(string Text, Style Style, bool Marker);

    /// <summary>Atualiza <paramref name="view"/> (parágrafo, troços de correspondência e comprimento) para a linha pedida.</summary>
    public void Build(LiveLineView view, string raw, LiveLine info, bool active, TableLine? table, string codeLanguage)
    {
        view.Raw = raw;
        view.Info = info;
        view.Active = active;
        view.Segments.Clear();
        var paragraph = view.Paragraph;
        paragraph.Inlines.Clear();
        paragraph.Background = null;
        paragraph.BorderBrush = null;
        paragraph.BorderThickness = new Thickness(0);
        paragraph.Padding = new Thickness(0);
        paragraph.Margin = new Thickness(0);
        paragraph.FontFamily = Ui;
        paragraph.FontSize = _size;
        paragraph.FontWeight = FontWeights.Normal;
        paragraph.FontStyle = FontStyles.Normal;
        paragraph.Foreground = Text;
        paragraph.LineHeight = Math.Round(_size * 1.6);
        paragraph.TextDecorations = null;
        paragraph.Tag = view;

        var runs = new List<Inline>();
        var disp = 0;
        var baseStyle = new Style();

        void Emit(string text, Style style, bool marker, int src, int srcLen)
        {
            view.Segments.Add(new LineSegment(src, srcLen, disp, text.Length));
            if (text.Length == 0) return;
            runs.Add(MakeRun(text, style, marker));
            disp += text.Length;
        }
        void Hide(int src, int srcLen) { if (srcLen > 0) view.Segments.Add(new LineSegment(src, srcLen, disp, 0)); }
        void Marker(int src, int srcLen)
        {
            if (srcLen <= 0) return;
            if (active) Emit(raw.Substring(src, srcLen), new Style { Foreground = Faint }, true, src, srcLen);
            else Hide(src, srcLen);
        }
        void Decor(string text, Style style) => Emit(text, style, false, view.Segments.Count == 0 ? 0 : view.Segments[^1].Src + view.Segments[^1].SrcLen, 0);
        void Inline(int from, int to, Style style)
        {
            if (to > from) EmitInlines(raw, LiveMarkdown.ParseInlines(raw, from, to), style, active, Emit, Marker);
        }

        switch (info.Kind)
        {
            case LiveLineKind.Blank:
                Emit(raw, baseStyle, false, 0, raw.Length);
                break;

            case LiveLineKind.Heading:
            {
                var sizes = info.Level switch { 1 => 20, 2 => 17, _ => 15 };
                paragraph.FontSize = sizes * _scale;
                paragraph.LineHeight = Math.Round(paragraph.FontSize * 1.4);
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.Margin = new Thickness(0, 10 * _scale, 0, 4 * _scale);
                Marker(0, info.Prefix);
                Inline(info.Prefix, raw.Length, baseStyle);
                break;
            }

            case LiveLineKind.Rule:
                paragraph.BorderBrush = Border;
                paragraph.BorderThickness = new Thickness(0, 0, 0, 1);
                paragraph.Margin = new Thickness(0, 6 * _scale, 0, 8 * _scale);
                if (active) Emit(raw, new Style { Foreground = Faint }, true, 0, raw.Length); else Hide(0, raw.Length);
                break;

            case LiveLineKind.Bullet or LiveLineKind.Task or LiveLineKind.Ordered:
            {
                paragraph.Margin = new Thickness(info.Indent * 4 * _scale, 0, 0, 0);
                if (active)
                {
                    Marker(0, info.Prefix);
                    Inline(info.Prefix, raw.Length, baseStyle);
                    break;
                }
                Hide(0, info.Indent);
                var style = new Style();
                if (info.Kind == LiveLineKind.Ordered)
                    Emit(raw.Substring(info.Indent, info.Prefix - info.Indent), new Style { Foreground = Faint }, true, info.Indent, info.Prefix - info.Indent);
                else if (info.Kind == LiveLineKind.Bullet)
                    Emit("•  ", new Style { Foreground = Faint }, true, info.Indent, info.Prefix - info.Indent);
                else
                {
                    Emit(info.Checked ? "☑  " : "☐  ", new Style { Foreground = info.Checked ? Accent : Faint }, true, info.Indent, info.Prefix - info.Indent);
                    if (info.Checked) { style.Strike = true; style.Foreground = Faint; }
                }
                Inline(info.Prefix, raw.Length, style);
                break;
            }

            case LiveLineKind.Quote:
            {
                paragraph.BorderBrush = Border;
                paragraph.BorderThickness = new Thickness(Math.Min(info.Depth, 4) * 2, 0, 0, 0);
                paragraph.Padding = new Thickness(12 * _scale, 0, 0, 0);
                paragraph.FontStyle = FontStyles.Italic;
                paragraph.Foreground = Muted;
                Marker(0, info.Prefix);
                Inline(info.Prefix, raw.Length, new Style { Italic = true, Foreground = Muted });
                break;
            }

            case LiveLineKind.Fence:
                paragraph.Background = Surface;
                paragraph.Padding = new Thickness(12 * _scale, 4 * _scale, 12 * _scale, 0);
                paragraph.Margin = new Thickness(0, 6 * _scale, 0, 0);
                paragraph.FontFamily = Mono;
                paragraph.FontSize = 13 * _scale;
                if (active) Emit(raw, new Style { Foreground = Faint }, true, 0, raw.Length);
                else
                {
                    Hide(0, raw.Length);
                    Decor(info.Language.Length == 0 ? "texto" : info.Language, new Style { Foreground = Faint });
                }
                break;

            case LiveLineKind.FenceClose:
                paragraph.Background = Surface;
                paragraph.Padding = new Thickness(12 * _scale, 0, 12 * _scale, 4 * _scale);
                paragraph.Margin = new Thickness(0, 0, 0, 8 * _scale);
                paragraph.FontFamily = Mono;
                paragraph.FontSize = 13 * _scale;
                if (active) Emit(raw, new Style { Foreground = Faint }, true, 0, raw.Length); else Hide(0, raw.Length);
                break;

            case LiveLineKind.Code:
                paragraph.Background = Surface;
                paragraph.Padding = new Thickness(12 * _scale, 0, 12 * _scale, 0);
                paragraph.FontFamily = Mono;
                paragraph.FontSize = 13 * _scale;
                paragraph.LineHeight = Math.Round(13 * _scale * 1.6);
                if (raw.Length == 0) Emit("", baseStyle, false, 0, 0);
                else
                {
                    var at = 0;
                    foreach (var token in CodeHighlighter.Tokenize(raw, codeLanguage))
                    {
                        Emit(token.Text, new Style { Foreground = CodePalette.Token(token.Kind) }, false, at, token.Text.Length);
                        at += token.Text.Length;
                    }
                    if (at != raw.Length) { view.Segments.Clear(); runs.Clear(); disp = 0; Emit(raw, baseStyle, false, 0, raw.Length); }
                }
                break;

            default:
                if (table is not null) BuildTableRow(view, raw, table, active, paragraph, Emit, Hide, Marker, Inline);
                else Inline(0, raw.Length, baseStyle);
                break;
        }

        paragraph.Inlines.AddRange(runs);
        view.DisplayLength = disp;
    }

    private void BuildTableRow(LiveLineView view, string raw, TableLine table, bool active, Paragraph paragraph,
        Action<string, Style, bool, int, int> emit, Action<int, int> hide, Action<int, int> marker, Action<int, int, Style> inline)
    {
        paragraph.FontFamily = Mono;
        paragraph.FontSize = 14 * _scale;
        paragraph.LineHeight = Math.Round(14 * _scale * 1.3);
        if (active)
        {
            marker(0, raw.Length);
            return;
        }
        var bar = new Style { Foreground = Faint };
        var head = table.Role == "head";
        if (head) paragraph.FontWeight = FontWeights.SemiBold;
        if (table.Role == "delim")
        {
            hide(0, raw.Length);
            var line = "├" + string.Join("┼", table.Widths.Select(width => new string('─', width + 2))) + "┤";
            emit(line, bar, false, raw.Length, 0);
            return;
        }
        var position = 0;
        emit("│ ", bar, false, 0, 0);
        for (var c = 0; c < table.Widths.Length; c++)
        {
            var cell = c < table.Cells.Count ? table.Cells[c] : new NoteEditorEngine.TableCell(raw.Length, raw.Length, raw.Length, raw.Length);
            hide(position, cell.Cs - position);
            inline(cell.Cs, cell.Ce, new Style());
            position = cell.Ce;
            var shown = VisibleLength(raw, cell.Cs, cell.Ce);
            var pad = Math.Max(0, table.Widths[c] - shown);
            emit(new string(' ', pad) + (c < table.Widths.Length - 1 ? " │ " : " │"), bar, false, position, 0);
        }
        hide(position, raw.Length - position);
    }

    // --- Nós em linha --------------------------------------------------------------------------------------------------------

    private void EmitInlines(string raw, IEnumerable<LiveInline> nodes, Style style, bool active,
        Action<string, Style, bool, int, int> emit, Action<int, int> marker)
    {
        foreach (var node in nodes)
        {
            if (node.Kind == LiveInlineKind.Text)
            {
                emit(raw[node.Start..node.End], style, false, node.Start, node.End - node.Start);
                continue;
            }
            var inner = style.Clone();
            switch (node.Kind)
            {
                case LiveInlineKind.Strong: inner.Bold = true; break;
                case LiveInlineKind.Em: inner.Italic = true; break;
                case LiveInlineKind.Del: inner.Strike = true; break;
                case LiveInlineKind.Code: inner.Code = true; break;
                case LiveInlineKind.Link: inner.Link = true; inner.Href = node.Href; inner.Foreground = Accent; break;
            }
            marker(node.OpenStart, node.OpenEnd - node.OpenStart);
            if (node.Kind == LiveInlineKind.Code)
                emit(raw[node.OpenEnd..node.CloseStart], inner, false, node.OpenEnd, node.CloseStart - node.OpenEnd);
            else EmitInlines(raw, node.Children, inner, active, emit, marker);
            marker(node.CloseStart, node.CloseEnd - node.CloseStart);
        }
    }

    private Run MakeRun(string text, Style style, bool isMarker)
    {
        var run = new Run(text);
        if (style.Foreground is not null) run.Foreground = style.Foreground;
        if (style.Bold) run.FontWeight = FontWeights.Bold;
        if (style.Italic) run.FontStyle = FontStyles.Italic;
        if (style.Code)
        {
            run.FontFamily = Mono;
            run.FontSize = _size * 0.93;
            run.Background = Surface;
        }
        var decorations = new TextDecorationCollection();
        if (style.Strike) decorations.Add(TextDecorations.Strikethrough[0]);
        if (style.Link && !isMarker) decorations.Add(TextDecorations.Underline[0]);
        if (decorations.Count > 0) run.TextDecorations = decorations;
        if (style.Href is not null) run.Tag = style.Href;
        return run;
    }
}
