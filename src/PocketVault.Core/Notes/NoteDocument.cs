// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

public enum NoteBlockKind
{
    /// <summary>Uma linha em branco. Não se edita, não se vê, e não se perde.</summary>
    Blank,
    Paragraph,
    Heading,
    Bullet,
    Numbered,
    Task,
    Quote,
    Code,
    /// <summary>Linha horizontal (<c>---</c>, <c>***</c> ou <c>___</c>). O texto é o próprio marcador.</summary>
    Rule
}

/// <summary>
/// Um pedaço da nota, com o texto exato de onde veio.
/// </summary>
/// <remarks>
/// <see cref="Source"/> é a fatia literal do Markdown original (marcadores, indentação e terminadores);
/// <see cref="Text"/> é o mesmo pedaço sem o marcador, o que se edita e mostra. Um `- item` tem
/// `Source` «- item\n» e `Text` «item».
/// </remarks>
public sealed record NoteBlock(
    NoteBlockKind Kind,
    string Source,
    string Text,
    int HeadingLevel = 0,
    string? Language = null,
    bool IsChecked = false)
{
    /// <summary>Blocos que a interface mostra como editáveis. Os brancos são estrutura.</summary>
    public bool IsEditable => Kind != NoteBlockKind.Blank;
}

/// <summary>
/// Corta uma nota em blocos sem perder um byte, e volta a juntá-los.
/// </summary>
/// <remarks>
/// <see cref="MarkdownDocument"/> lê para desenhar e descarta marcador, indentação e linhas em branco
/// (uma tabela desconhecida viraria um parágrafo e gravar destruía-a). Aqui vale a invariante,
/// testada: juntar os <c>Source</c> de todos os blocos devolve o texto de entrada byte a byte. O que se
/// grava é o texto original com só os blocos editados substituídos.
/// </remarks>
public static class NoteDocument
{
    public const string TaskOpen = "- [ ] ";
    public const string TaskDone = "- [x] ";

    /// <summary>Corta o Markdown em blocos. Concatenar os <c>Source</c> devolve a entrada.</summary>
    public static IReadOnlyList<NoteBlock> Split(string? markdown)
    {
        var blocks = new List<NoteBlock>();
        if (string.IsNullOrEmpty(markdown)) return blocks;

        var lines = SplitKeepingTerminators(markdown);
        var index = 0;
        while (index < lines.Count)
        {
            var (text, terminator) = lines[index];
            var trimmed = text.TrimStart();

            if (trimmed.Length == 0)
            {
                blocks.Add(new NoteBlock(NoteBlockKind.Blank, text + terminator, ""));
                index++;
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                index = ReadFencedCode(lines, index, blocks);
                continue;
            }

            var heading = HeadingLevel(trimmed);
            if (heading > 0)
            {
                Add(blocks, NoteBlockKind.Heading, text, terminator, trimmed[(heading + 1)..].Trim(), headingLevel: heading);
                index++;
                continue;
            }

            // Logo a seguir a texto, «---» é ambíguo (título por sublinhado em CommonMark): fica como
            // parte do parágrafo, tal e qual, em vez de ser reinterpretado.
            if (IsRule(trimmed) && (blocks.Count == 0 || blocks[^1].Kind != NoteBlockKind.Paragraph))
            {
                Add(blocks, NoteBlockKind.Rule, text, terminator, trimmed.TrimEnd());
                index++;
                continue;
            }

            if (TaskMarker(trimmed) is { } task)
            {
                Add(blocks, NoteBlockKind.Task, text, terminator, trimmed[6..], isChecked: task);
                index++;
                continue;
            }

            if (trimmed.Length > 1 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ')
            {
                Add(blocks, NoteBlockKind.Bullet, text, terminator, trimmed[2..]);
                index++;
                continue;
            }

            if (NumberedContent(trimmed) is { } numbered)
            {
                Add(blocks, NoteBlockKind.Numbered, text, terminator, numbered);
                index++;
                continue;
            }

            if (trimmed[0] == '>')
            {
                Add(blocks, NoteBlockKind.Quote, text, terminator, trimmed.Length > 1 && trimmed[1] == ' ' ? trimmed[2..] : trimmed[1..]);
                index++;
                continue;
            }

            index = ReadParagraph(lines, index, blocks);
        }

        return blocks;
    }

    /// <summary>Junta os blocos. Sem nenhum editado, devolve o original byte a byte.</summary>
    public static string Join(IEnumerable<NoteBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        return string.Concat(blocks.Select(block => block.Source));
    }

    /// <summary>
    /// Refaz o <c>Source</c> de um bloco a partir do texto novo, mantendo a sua forma.
    /// </summary>
    /// <remarks>Só para blocos editados, para não canonizar a nota inteira.</remarks>
    public static NoteBlock WithText(NoteBlock block, string text, bool? isChecked = null, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        text ??= "";
        var terminator = TerminatorOf(block.Source);
        var check = isChecked ?? block.IsChecked;
        var lang = language ?? block.Language;
        var shape = ShapeOf(block.Source);

        // O prefixo escrito pelo utilizador (indentação, marcador, número) fica como estava; só o texto muda.
        var source = block.Kind switch
        {
            NoteBlockKind.Heading => (shape.HeadingLead ?? "") + new string('#', Math.Clamp(block.HeadingLevel, 1, 6)) + " " + text + terminator,
            NoteBlockKind.Bullet => shape.Lead + shape.BulletChar + " " + text + terminator,
            NoteBlockKind.Numbered => shape.Lead + shape.Number + shape.NumberSeparator + " " + text + terminator,
            NoteBlockKind.Task => shape.Lead + shape.BulletChar + (check ? " [x] " : " [ ] ") + text + terminator,
            NoteBlockKind.Quote => shape.Lead + ">" + shape.QuoteSpace + text + terminator,
            NoteBlockKind.Code => Fence(text, lang, terminator),
            _ => text + terminator
        };

        return block with { Source = source, Text = text, IsChecked = check, Language = lang };
    }

    /// <summary>
    /// Muda a forma de um bloco (parágrafo, título, lista, tarefa, citação) mantendo o texto. Blocos de
    /// código e linhas horizontais não se convertem: devolve-se o mesmo bloco.
    /// </summary>
    public static NoteBlock Convert(NoteBlock block, NoteBlockKind kind, int headingLevel = 2, bool? isChecked = null, int? number = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Kind is NoteBlockKind.Code or NoteBlockKind.Blank or NoteBlockKind.Rule) return block;
        if (kind is NoteBlockKind.Code or NoteBlockKind.Blank or NoteBlockKind.Rule) return block;
        var level = kind == NoteBlockKind.Heading ? Math.Clamp(headingLevel, 1, 6) : 0;
        var ticked = kind == NoteBlockKind.Task && (isChecked ?? (block.Kind == NoteBlockKind.Task && block.IsChecked));
        var seed = block with { Kind = kind, HeadingLevel = level, IsChecked = ticked };
        if (kind == NoteBlockKind.Numbered && number is > 0)
        {
            var terminator = TerminatorOf(block.Source);
            seed = seed with { Source = number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " + (terminator.Length == 0 ? "" : terminator) };
        }
        return WithText(seed, block.Text, isChecked: ticked);
    }

    /// <summary>
    /// Parte um parágrafo de várias linhas em até três parágrafos — as linhas antes, a linha pedida e as
    /// linhas depois — sem mudar um byte do texto: é como se muda a forma de <b>uma</b> linha.
    /// </summary>
    public static IReadOnlyList<NoteBlock> SplitLines(NoteBlock block, int lineIndex)
    {
        ArgumentNullException.ThrowIfNull(block);
        var lines = SplitKeepingTerminators(block.Source);
        if (block.Kind != NoteBlockKind.Paragraph || lines.Count <= 1 || lineIndex < 0 || lineIndex >= lines.Count) return [block];

        static NoteBlock Part(IEnumerable<(string Text, string Terminator)> slice)
        {
            var parts = slice.ToList();
            var source = string.Concat(parts.Select(l => l.Text + l.Terminator));
            return new NoteBlock(NoteBlockKind.Paragraph, source, string.Join("\n", parts.Select(l => l.Text)));
        }

        var result = new List<NoteBlock>(3);
        if (lineIndex > 0) result.Add(Part(lines.Take(lineIndex)));
        result.Add(Part(lines.Skip(lineIndex).Take(1)));
        if (lineIndex < lines.Count - 1) result.Add(Part(lines.Skip(lineIndex + 1)));
        return result;
    }

    /// <summary>
    /// Dá ao bloco o terminador de linha pedido. Um bloco sem terminador (o último da nota) cola-se ao
    /// seguinte se alguém lhe puser um bloco a seguir; um bloco novo tem de seguir o estilo da nota.
    /// </summary>
    public static NoteBlock WithTerminator(NoteBlock block, string terminator)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (terminator is not ("\n" or "\r\n" or "\r")) throw new ArgumentOutOfRangeException(nameof(terminator));
        var current = TerminatorOf(block.Source);
        if (current == terminator) return block;
        return block with { Source = block.Source[..(block.Source.Length - current.Length)] + terminator };
    }

    /// <summary>O terminador que a nota usa: o da primeira quebra de linha que tiver, ou LF.</summary>
    public static string DominantTerminator(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown)) return "\n";
        var index = markdown.AsSpan().IndexOfAny('\r', '\n');
        if (index < 0) return "\n";
        return markdown[index] == '\n' ? "\n" : index + 1 < markdown.Length && markdown[index + 1] == '\n' ? "\r\n" : "\r";
    }

    /// <summary>Muda a indentação de um item de lista, tarefa ou citação em colunas (positivo indenta, negativo desfaz).</summary>
    public static NoteBlock Reindent(NoteBlock block, int deltaColumns)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Kind is not (NoteBlockKind.Bullet or NoteBlockKind.Numbered or NoteBlockKind.Task)) return block;
        var body = block.Source.TrimStart(' ', '\t');
        var current = block.Source[..(block.Source.Length - body.Length)];
        string next;
        if (deltaColumns >= 0) next = current + new string(' ', deltaColumns);
        else if (current.EndsWith('\t') && -deltaColumns <= 4) next = current[..^1];
        else
        {
            var spaces = current.Length - current.TrimEnd(' ').Length;
            next = current[..^Math.Min(spaces, -deltaColumns)];
        }
        return next == current ? block : block with { Source = next + body };
    }

    /// <summary>
    /// O item seguinte de uma lista, tarefa ou citação: o mesmo prefixo, com o número a avançar e a
    /// caixa por marcar. Os outros blocos dão um parágrafo.
    /// </summary>
    public static NoteBlock Continue(NoteBlock block, string text)
    {
        ArgumentNullException.ThrowIfNull(block);
        text ??= "";
        if (block.Kind is not (NoteBlockKind.Bullet or NoteBlockKind.Numbered or NoteBlockKind.Task or NoteBlockKind.Quote))
            return New(NoteBlockKind.Paragraph, text);

        var terminator = TerminatorOf(block.Source);
        if (terminator.Length == 0) terminator = "\n";
        var shape = ShapeOf(block.Source);
        var next = block.Kind == NoteBlockKind.Numbered && int.TryParse(shape.Number, out var number) && number < 999_999_999
            ? (number + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : shape.Number;
        var seedSource = block.Kind == NoteBlockKind.Numbered
            ? shape.Lead + next + shape.NumberSeparator + " " + terminator
            : block.Source.TrimEnd('\r', '\n') + terminator;
        return WithText(block with { Source = seedSource, Text = "", IsChecked = false }, text);
    }

    /// <summary>
    /// O número que cada item numerado mostra: a lista continua a contar mesmo que os números escritos
    /// estejam desatualizados (como o resto dos leitores de Markdown), e recomeça depois de uma linha
    /// em branco ou de outro tipo de bloco. Não toca no texto — é só o que se desenha.
    /// </summary>
    public static int?[] Ordinals(IReadOnlyList<NoteBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var result = new int?[blocks.Count];
        var counters = new SortedDictionary<int, int>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var indent = LeadingWidth(block.Source);
            switch (block.Kind)
            {
                case NoteBlockKind.Numbered:
                    foreach (var deeper in counters.Keys.Where(k => k > indent).ToList()) counters.Remove(deeper);
                    var written = int.TryParse(ShapeOf(block.Source).Number, out var parsed) ? parsed : 1;
                    var shown = counters.TryGetValue(indent, out var next) ? next : written;
                    counters[indent] = shown + 1;
                    result[i] = shown;
                    break;
                case NoteBlockKind.Bullet or NoteBlockKind.Task or NoteBlockKind.Quote:
                    foreach (var key in counters.Keys.Where(k => k >= indent).ToList()) counters.Remove(key);
                    break;
                default:
                    counters.Clear();
                    break;
            }
        }
        return result;
    }

    /// <summary>A largura da indentação de um bloco, em colunas (um tabulador conta como quatro).</summary>
    public static int IndentOf(NoteBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return LeadingWidth(block.Source);
    }

    private static int LeadingWidth(string source)
    {
        var width = 0;
        foreach (var c in source)
        {
            if (c == ' ') width++;
            else if (c == '\t') width += 4;
            else break;
        }
        return width;
    }

    /// <summary>Como o texto de um bloco foi escrito antes do conteúdo: a forma, lida do próprio <c>Source</c>.</summary>
    private readonly record struct Shape(string Lead, string? HeadingLead, char BulletChar, string Number, char NumberSeparator, string QuoteSpace);

    private static Shape ShapeOf(string source)
    {
        var length = source.Length;
        var lead = 0;
        while (lead < length && source[lead] is ' ' or '\t') lead++;
        var leadText = source[..lead];
        var rest = source.AsSpan(lead);

        var bullet = '-';
        var number = "1";
        var separator = '.';
        var quoteSpace = " ";
        string? headingLead = leadText;

        if (rest.Length > 1 && rest[0] is '-' or '*' or '+' && rest[1] == ' ') bullet = rest[0];
        var digits = 0;
        while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
        if (digits is > 0 and <= 9 && digits + 1 < rest.Length && rest[digits] is '.' or ')' && rest[digits + 1] == ' ')
        {
            number = rest[..digits].ToString();
            separator = rest[digits];
        }
        if (rest.Length > 0 && rest[0] == '>') quoteSpace = rest.Length > 1 && rest[1] == ' ' ? " " : "";
        if (rest.Length == 0 || rest[0] != '#') headingLead = null;

        // Uma indentação só é herdada por quem a tinha: um título ou parágrafo novo não leva a de uma lista.
        var isList = rest.Length > 0 && (bullet != '-' || rest[0] is '-' or '*' or '+' or '>' || digits > 0);
        return new Shape(isList ? leadText : "", headingLead, bullet, number, separator, quoteSpace);
    }

    /// <summary>Um bloco novo, com a forma pedida e um terminador próprio.</summary>
    public static NoteBlock New(NoteBlockKind kind, string text = "", int headingLevel = 2, string? language = null) =>
        WithText(new NoteBlock(kind, "\n", "", headingLevel, language), text);

    public static NoteBlock BlankLine() => new(NoteBlockKind.Blank, "\n", "");

    private static void Add(List<NoteBlock> blocks, NoteBlockKind kind, string text, string terminator,
        string content, int headingLevel = 0, bool isChecked = false) =>
        blocks.Add(new NoteBlock(kind, text + terminator, content, headingLevel, null, isChecked));

    /// <summary>
    /// Um bloco de código vai até à cerca de fecho, e uma cerca aberta vai até ao fim.
    /// </summary>
    private static int ReadFencedCode(List<(string Text, string Terminator)> lines, int index, List<NoteBlock> blocks)
    {
        var opening = lines[index];
        var language = opening.Text.TrimStart()[3..].Trim();
        var source = new System.Text.StringBuilder(opening.Text).Append(opening.Terminator);
        var code = new List<string>();

        var cursor = index + 1;
        while (cursor < lines.Count && !lines[cursor].Text.TrimStart().StartsWith("```", StringComparison.Ordinal))
        {
            source.Append(lines[cursor].Text).Append(lines[cursor].Terminator);
            code.Add(lines[cursor].Text);
            cursor++;
        }
        if (cursor < lines.Count)
        {
            source.Append(lines[cursor].Text).Append(lines[cursor].Terminator);
            cursor++;
        }

        blocks.Add(new NoteBlock(NoteBlockKind.Code, source.ToString(), string.Join("\n", code), 0,
            string.IsNullOrWhiteSpace(language) ? null : language.ToLowerInvariant()));
        return cursor;
    }

    /// <summary>
    /// Linhas seguidas que não são nada de especial formam um parágrafo só.
    /// </summary>
    /// <remarks>É aqui que uma tabela sobrevive: as quebras ficam no <c>Source</c> (o leitor perdê-las-ia).</remarks>
    private static int ReadParagraph(List<(string Text, string Terminator)> lines, int index, List<NoteBlock> blocks)
    {
        var source = new System.Text.StringBuilder();
        var text = new List<string>();
        var cursor = index;

        while (cursor < lines.Count && IsPlainLine(lines[cursor].Text))
        {
            source.Append(lines[cursor].Text).Append(lines[cursor].Terminator);
            text.Add(lines[cursor].Text);
            cursor++;
        }

        blocks.Add(new NoteBlock(NoteBlockKind.Paragraph, source.ToString(), string.Join("\n", text)));
        return cursor;
    }

    private static bool IsPlainLine(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0) return false;
        if (trimmed.StartsWith("```", StringComparison.Ordinal)) return false;
        if (HeadingLevel(trimmed) > 0) return false;
        if (TaskMarker(trimmed) is not null) return false;
        if (trimmed.Length > 1 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ') return false;
        if (NumberedContent(trimmed) is not null) return false;
        if (trimmed[0] == '>') return false;
        return true;
    }

    /// <summary>Três ou mais <c>-</c>, <c>*</c> ou <c>_</c> iguais e sozinhos na linha.</summary>
    private static bool IsRule(string trimmed)
    {
        var text = trimmed.TrimEnd();
        return text.Length >= 3 && text[0] is '-' or '*' or '_' && text.All(c => c == text[0]);
    }

    private static bool? TaskMarker(string trimmed)
    {
        if (trimmed.Length < 6) return null;
        if (trimmed[0] is not ('-' or '*' or '+') || trimmed[1] != ' ' || trimmed[2] != '[') return null;
        if (trimmed[4] != ']' || trimmed[5] != ' ') return null;
        return trimmed[3] switch { ' ' => false, 'x' or 'X' => true, _ => (bool?)null };
    }

    private static int HeadingLevel(string trimmed)
    {
        var level = 0;
        while (level < trimmed.Length && trimmed[level] == '#') level++;
        return level is > 0 and <= 6 && level < trimmed.Length && trimmed[level] == ' ' ? level : 0;
    }

    private static string? NumberedContent(string trimmed)
    {
        var digits = 0;
        while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits])) digits++;
        if (digits == 0 || digits + 1 >= trimmed.Length) return null;
        return trimmed[digits] is '.' or ')' && trimmed[digits + 1] == ' ' ? trimmed[(digits + 2)..] : null;
    }

    private static string Fence(string code, string? language, string terminator)
    {
        var end = terminator.Length == 0 ? "\n" : terminator;
        return "```" + (language ?? "") + end + code.Replace("\r\n", "\n") + end + "```" + terminator;
    }

    /// <summary>O terminador que este bloco já usava, para não trocar CRLF por LF sem razão.</summary>
    private static string TerminatorOf(string source) =>
        source.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n"
        : source.EndsWith('\n') ? "\n"
        : source.EndsWith('\r') ? "\r"
        : "";

    private static List<(string Text, string Terminator)> SplitKeepingTerminators(string markdown)
    {
        var lines = new List<(string, string)>();
        var start = 0;
        for (var i = 0; i < markdown.Length; i++)
        {
            if (markdown[i] == '\r')
            {
                var terminator = i + 1 < markdown.Length && markdown[i + 1] == '\n' ? "\r\n" : "\r";
                lines.Add((markdown[start..i], terminator));
                i += terminator.Length - 1;
                start = i + 1;
            }
            else if (markdown[i] == '\n')
            {
                lines.Add((markdown[start..i], "\n"));
                start = i + 1;
            }
        }
        if (start < markdown.Length) lines.Add((markdown[start..], ""));
        return lines;
    }
}
