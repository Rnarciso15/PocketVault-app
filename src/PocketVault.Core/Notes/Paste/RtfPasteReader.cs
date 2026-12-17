// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text;

namespace PocketVault.Core.Notes.Paste;

/// <summary>
/// Lê o RTF da área de transferência (Word, WordPad, Outlook) para o documento intermédio.
/// </summary>
/// <remarks>
/// <para>Um leitor mínimo e defensivo, não um intérprete: percorre os grupos, aproveita negrito, itálico,
/// riscado, parágrafos, títulos (<c>\outlinelevel</c>), listas (<c>\listtext</c>/<c>\pntext</c>, <c>\ilvl</c>),
/// tabelas simples (<c>\cell</c>/<c>\row</c>) e ligações de campos <c>HYPERLINK</c> com endereço
/// http/https/mailto. Todos os destinos que não percebe (<c>\*</c>) e os conhecidos que não interessam
/// (tabelas de tipos de letra e cores, imagens <c>\pict</c>, objetos <c>\object</c>/<c>\objdata</c>,
/// metadados <c>\info</c>…) são saltados — nunca se instancia nem se guarda nada deles.</para>
///
/// <para>Limites: acima de <see cref="MaximumInputLength"/> caracteres não se converte; grupos mais
/// fundos do que <see cref="MaximumDepth"/> são ignorados.</para>
/// </remarks>
public static class RtfPasteReader
{
    public const int MaximumInputLength = 8_000_000;
    public const int MaximumDepth = 256;

    private static readonly HashSet<string> SkippedDestinations = new(StringComparer.Ordinal)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "objdata", "objclass", "themedata", "colorschememapping",
        "latentstyles", "datastore", "xmlnstbl", "listtable", "listoverridetable", "rsidtbl", "generator", "mmathPr",
        "header", "footer", "headerl", "headerr", "headerf", "footerl", "footerr", "footerf", "footnote", "annotation",
        "shppict", "nonshppict", "shp", "shpinst", "sp", "sn", "sv", "xe", "tc", "pgdsctbl", "revtbl", "filetbl",
        "wgrffmtfilter", "userprops", "docvar", "template", "fldtype", "bkmkstart", "bkmkend", "atnid", "atnauthor",
        "comment", "author", "operator", "title", "subject", "keywords", "doccomm", "company", "category", "hlinkbase",
        "background", "result", "pnseclvl", "pntxtb", "pntxta", "listpicture", "blipuid", "falt", "panose", "htmltag", "mhtmltag"
    };

    private sealed class Group
    {
        public PasteStyle Style;
        public bool Skip;
        public int Uc = 1;
        public string? Destination;
        public string? FieldUrl;

        public Group Copy() => new() { Style = Style, Skip = Skip, Uc = Uc, FieldUrl = FieldUrl, Destination = Destination is "fldinst" or "listtext" ? Destination : null };
    }

    /// <summary>O Markdown do RTF, ou <c>null</c> se não for RTF ou não sobrar texto.</summary>
    public static string? ToMarkdown(string? rtf)
    {
        var blocks = Read(rtf);
        if (blocks is null) return null;
        var markdown = PastedMarkdownWriter.Write(blocks);
        return markdown.Trim().Length == 0 ? null : markdown;
    }

    public static IReadOnlyList<PasteBlock>? Read(string? rtf)
    {
        if (string.IsNullOrEmpty(rtf) || rtf.Length > MaximumInputLength) return null;
        if (!rtf.TrimStart().StartsWith("{\\rtf", StringComparison.Ordinal)) return null;
        return new Reader(rtf).Run();
    }

    private sealed class Reader(string rtf)
    {
        private readonly List<PasteBlock> _output = [];
        private readonly Stack<Group> _stack = new();
        private Group _group = new();
        private readonly StringBuilder _field = new();
        private readonly StringBuilder _listText = new();
        private List<PasteRun> _runs = [];
        private int _skipFallback;
        private bool _starPending;

        // Propriedades do parágrafo, que \pard repõe.
        private int? _outline;
        private int _listLevel;
        private bool _isList;
        private bool? _pnOrdered;
        private bool _inTable;

        // Tabela em construção.
        private List<List<List<PasteRun>>>? _rows;
        private List<List<PasteRun>> _cells = [];

        public List<PasteBlock> Run()
        {
            var index = 0;
            while (index < rtf.Length)
            {
                var c = rtf[index];
                switch (c)
                {
                    case '{':
                        _stack.Push(_group);
                        _group = _group.Copy();
                        if (_stack.Count > MaximumDepth) _group.Skip = true;
                        index++;
                        break;
                    case '}':
                        CloseGroup();
                        index++;
                        break;
                    case '\\':
                        index = Control(index + 1);
                        break;
                    case '\r' or '\n':
                        index++;
                        break;
                    default:
                        Text(c.ToString());
                        index++;
                        break;
                }
            }
            EndParagraph();
            FlushTable();
            return _output;
        }

        private void CloseGroup()
        {
            if (_group.Destination == "fldinst" && _stack.Count > 0 && _stack.Peek().Destination != "fldinst")
                _stack.Peek().FieldUrl = UrlOf(_field.ToString());
            if (_stack.Count == 0) return;
            _group = _stack.Pop();
        }

        private static string? UrlOf(string instruction)
        {
            var trimmed = instruction.Trim();
            if (!trimmed.StartsWith("HYPERLINK", StringComparison.OrdinalIgnoreCase)) return null;
            var rest = trimmed[9..].Trim();
            if (rest.StartsWith('"'))
            {
                var close = rest.IndexOf('"', 1);
                rest = close > 0 ? rest[1..close] : rest[1..];
            }
            else rest = rest.Split(' ')[0];
            return MarkdownEditing.CleanLinkTarget(rest);
        }

        private int Control(int index)
        {
            if (index >= rtf.Length) return index;
            var c = rtf[index];
            if (!char.IsAsciiLetter(c))
            {
                switch (c)
                {
                    case '\\' or '{' or '}': Text(c.ToString()); break;
                    case '~': Text(" "); break;
                    case '_': Text("-"); break;
                    case '*': _starPending = true; break;
                    case '\'':
                        if (index + 2 < rtf.Length && byte.TryParse(rtf.AsSpan(index + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                        {
                            if (_skipFallback > 0) _skipFallback--;
                            else Text(Cp1252(value).ToString(), countsAsFallback: false);
                            return index + 3;
                        }
                        break;
                    case '\r' or '\n': ControlWord("par", null); break;
                }
                return index + 1;
            }

            var start = index;
            while (index < rtf.Length && char.IsAsciiLetter(rtf[index]) && index - start < 32) index++;
            var word = rtf[start..index];
            int? parameter = null;
            var paramStart = index;
            if (index < rtf.Length && (rtf[index] == '-' || char.IsAsciiDigit(rtf[index])))
            {
                index++;
                while (index < rtf.Length && char.IsAsciiDigit(rtf[index]) && index - paramStart < 10) index++;
                if (int.TryParse(rtf.AsSpan(paramStart, index - paramStart), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) parameter = parsed;
            }
            if (index < rtf.Length && rtf[index] == ' ') index++;
            ControlWord(word, parameter);
            return index;
        }

        private void ControlWord(string word, int? parameter)
        {
            var star = _starPending;
            _starPending = false;

            if (word == "fldinst") { _group.Destination = "fldinst"; _group.Skip = false; _field.Clear(); return; }
            if (word is "listtext" or "pntext") { _group.Destination = "listtext"; _isList = true; _listText.Clear(); return; }
            if (star || SkippedDestinations.Contains(word)) { _group.Skip = true; _group.Destination = word; return; }
            if (word == "fldrslt") { _group.Destination = "fldrslt"; return; }

            var on = parameter is null || parameter != 0;
            switch (word)
            {
                case "b": _group.Style = on ? _group.Style | PasteStyle.Bold : _group.Style & ~PasteStyle.Bold; break;
                case "i": _group.Style = on ? _group.Style | PasteStyle.Italic : _group.Style & ~PasteStyle.Italic; break;
                case "strike" or "striked": _group.Style = on ? _group.Style | PasteStyle.Strike : _group.Style & ~PasteStyle.Strike; break;
                case "plain": _group.Style = PasteStyle.None; break;
                case "pard": _outline = null; _listLevel = 0; _isList = false; _pnOrdered = null; _inTable = false; break;
                case "par" or "sect" or "page": EndParagraph(); break;
                case "line": Text("\n"); break;
                case "tab": Text(" "); break;
                case "emdash": Text("—"); break;
                case "endash": Text("–"); break;
                case "bullet": Text("•"); break;
                case "lquote": Text("‘"); break;
                case "rquote": Text("’"); break;
                case "ldblquote": Text("“"); break;
                case "rdblquote": Text("”"); break;
                case "outlinelevel": _outline = parameter is >= 0 and <= 5 ? parameter : null; break;
                case "ilvl": _listLevel = Math.Clamp(parameter ?? 0, 0, 8); break;
                case "ls": _isList = true; break;
                case "pnlvlblt": _pnOrdered = false; _isList = true; break;
                case "pnlvlbody": _pnOrdered = true; _isList = true; break;
                case "intbl": _inTable = true; break;
                case "cell": EndCell(); break;
                case "row": EndRow(); break;
                case "uc": _group.Uc = Math.Clamp(parameter ?? 1, 0, 8); break;
                case "u":
                    if (parameter is { } code)
                    {
                        var ch = (char)(code < 0 ? code + 65536 : code);
                        Text(ch.ToString(), countsAsFallback: false);
                        _skipFallback = _group.Uc;
                    }
                    break;
            }
        }

        private void Text(string text, bool countsAsFallback = true)
        {
            if (countsAsFallback && _skipFallback > 0)
            {
                _skipFallback--;
                return;
            }
            switch (_group.Destination)
            {
                case "fldinst": _field.Append(text); return;
                case "listtext": _listText.Append(text); return;
            }
            if (_group.Skip) return;
            _runs.Add(new PasteRun(text, _group.Style, _group.FieldUrl));
        }

        private bool HasText => _runs.Any(run => run.Text.Any(c => !char.IsWhiteSpace(c)));

        private void EndParagraph()
        {
            if (_inTable)
            {
                // Um parágrafo dentro de uma célula continua a célula.
                _runs.Add(new PasteRun(" "));
                return;
            }
            FlushTable();
            if (HasText)
            {
                var marker = _listText.ToString().Trim();
                var ordered = _pnOrdered ?? (marker.Length > 1 && marker[^1] is '.' or ')' && marker[..^1].All(char.IsLetterOrDigit));
                var block = _outline is { } level
                    ? new PasteBlock { Kind = PasteBlockKind.Heading, Level = level + 1, Runs = WithoutBold(_runs) }
                    : _isList
                        ? new PasteBlock { Kind = PasteBlockKind.ListItem, Level = _listLevel, Ordered = ordered, Runs = _runs }
                        : new PasteBlock { Kind = PasteBlockKind.Paragraph, Runs = _runs };
                _output.Add(block);
            }
            _runs = [];
            _listText.Clear();
        }

        private static List<PasteRun> WithoutBold(List<PasteRun> runs) => runs.Select(run => run with { Style = run.Style & ~PasteStyle.Bold }).ToList();

        private void EndCell()
        {
            _cells.Add(_runs);
            _runs = [];
        }

        private void EndRow()
        {
            if (_runs.Any(run => run.Text.Trim().Length > 0)) EndCell();
            _runs = [];
            if (_cells.Count > 0)
            {
                _rows ??= [];
                if (_rows.Count < 1_000) _rows.Add(_cells);
            }
            _cells = [];
            _inTable = false;
        }

        private void FlushTable()
        {
            if (_rows is null) return;
            _output.Add(new PasteBlock { Kind = PasteBlockKind.Table, Rows = _rows });
            _rows = null;
        }

        private static char Cp1252(byte value) => value switch
        {
            0x80 => '€', 0x82 => '‚', 0x83 => 'ƒ', 0x84 => '„', 0x85 => '…', 0x86 => '†',
            0x87 => '‡', 0x88 => 'ˆ', 0x89 => '‰', 0x8A => 'Š', 0x8B => '‹', 0x8C => 'Œ',
            0x8E => 'Ž', 0x91 => '‘', 0x92 => '’', 0x93 => '“', 0x94 => '”', 0x95 => '•',
            0x96 => '–', 0x97 => '—', 0x98 => '˜', 0x99 => '™', 0x9A => 'š', 0x9B => '›',
            0x9C => 'œ', 0x9E => 'ž', 0x9F => 'Ÿ',
            _ => (char)value
        };
    }
}
