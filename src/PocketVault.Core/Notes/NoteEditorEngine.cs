// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PocketVault.Core.Notes;

/// <summary>
/// As operações de edição do editor de painel único, todas puras: <c>(texto, seleção) → MarkdownEdit?</c>. A vista só traduz
/// teclas, rato e área de transferência para estas chamadas; o texto Markdown continua a ser a única fonte de verdade.
/// <c>null</c> significa «não é comigo»: a vista deixa a tecla seguir o seu caminho (por exemplo, Tab sai do texto).
/// </summary>
public static class NoteEditorEngine
{
    private static readonly Regex TaskTrigger = new(@"^( *)\[ ?\] $", RegexOptions.CultureInvariant);
    private static readonly Regex WordBack = new(@"(?:\s+|[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]+)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex WordForward = new(@"^\s*(?:[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]+|\s+)", RegexOptions.CultureInvariant);

    private static (int Start, int Length) Clamp(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        return (start, Math.Clamp(length, 0, text.Length - start));
    }

    private static MarkdownEdit Replace(string text, int start, int length, string with, int? caret = null) =>
        new(text[..start] + with + text[(start + length)..], caret ?? start + with.Length, 0);

    private static int LineStart(string text, int position) => position == 0 ? 0 : text.LastIndexOfAny(['\n', '\r'], position - 1) + 1;

    private static int LineEnd(string text, int position)
    {
        var at = text.AsSpan(position).IndexOfAny('\r', '\n');
        return at < 0 ? text.Length : position + at;
    }

    /// <summary>A linha com o cursor, classificada com o estado das cercas de código antes dela.</summary>
    public static LiveLine ClassifyLineAt(string text, int position)
    {
        position = Math.Clamp(position, 0, text.Length);
        var (lines, _) = LiveMarkdown.SplitLines(text[..LineEnd(text, position)]);
        LiveFence? fence = null;
        LiveLine last = new(LiveLineKind.Blank, "");
        foreach (var raw in lines) { (last, fence) = LiveMarkdown.Classify(raw, fence); }
        return last;
    }

    private static bool InsideCode(string text, int position) => ClassifyLineAt(text, position).Kind is LiveLineKind.Code or LiveLineKind.Fence or LiveLineKind.FenceClose;

    // --- Escrever -------------------------------------------------------------------------------------------------------------

    /// <summary>Substitui a seleção pelo texto escrito. «[] » no início de uma linha vira «- [ ] ». Texto com quebras de linha usa o terminador da nota.</summary>
    public static MarkdownEdit Type(string text, int selectionStart, int selectionLength, string typed)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        var eol = NoteDocument.DominantTerminator(text);
        typed = typed.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", eol, StringComparison.Ordinal);
        var edit = Replace(text, selectionStart, selectionLength, typed);
        if (typed == " " && selectionLength == 0)
        {
            var lineStart = LineStart(edit.Text, selectionStart);
            var match = TaskTrigger.Match(edit.Text[lineStart..(selectionStart + 1)]);
            if (match.Success && !InsideCode(edit.Text, selectionStart))
            {
                var replacement = match.Groups[1].Value + "- [ ] ";
                return new MarkdownEdit(edit.Text[..lineStart] + replacement + edit.Text[(selectionStart + 1)..], lineStart + replacement.Length, 0);
            }
        }
        return edit;
    }

    /// <summary>Enter: continua a tabela, a lista ou a citação; senão parte a linha com o terminador da nota.</summary>
    public static MarkdownEdit Enter(string text, int selectionStart, int selectionLength)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        if (selectionLength == 0 && TableAt(text, selectionStart) is { } table)
        {
            var next = table.Row == 0 ? 2 : table.Row + 1;
            if (next < table.Rows.Count) return SelectCell(text, table.Rows[next], Math.Min(table.Column, table.Columns - 1));
            var end = table.Rows[^1].Start + table.Rows[^1].Raw.Length;
            var eol = NoteDocument.DominantTerminator(text);
            if (end + eol.Length <= text.Length && text.AsSpan(end).StartsWith(eol) && LineEnd(text, end + eol.Length) == end + eol.Length) return new MarkdownEdit(text, end + eol.Length, 0);
            return new MarkdownEdit(text.Insert(end, eol), end + eol.Length, 0);
        }
        if (MarkdownEditing.Enter(text, selectionStart, selectionLength) is { } list) return list;
        var terminator = NoteDocument.DominantTerminator(text);
        return Replace(text, selectionStart, selectionLength, terminator);
    }

    /// <summary>
    /// Tab: célula seguinte/anterior numa tabela (Tab na última acrescenta uma linha) ou indentar itens de lista.
    /// <c>null</c> fora disso, para o Tab continuar a mover o foco (WCAG 2.1.2).
    /// </summary>
    public static MarkdownEdit? Tab(string text, int selectionStart, int selectionLength, bool outdent)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        if (TableAt(text, selectionStart) is { } table) return MoveCell(text, table, outdent);
        return MarkdownEditing.Indent(text, selectionStart, selectionLength, outdent);
    }

    /// <summary>Colar: sempre texto simples. Um endereço seguro sobre texto selecionado cria <c>[texto](endereço)</c>.</summary>
    public static MarkdownEdit Paste(string text, int selectionStart, int selectionLength, string pasted)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        if (MarkdownEditing.PasteUrl(text, selectionStart, selectionLength, pasted) is { } link) return link;
        return Type(text, selectionStart, selectionLength, pasted);
    }

    // --- Apagar ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Backspace. Com seleção apaga-a; no fim do marcador de um item, título ou citação tira o marcador (ou um nível de indentação);
    /// com <paramref name="word"/> apaga a palavra anterior. <c>null</c> no início da nota.
    /// </summary>
    public static MarkdownEdit? Backspace(string text, int selectionStart, int selectionLength, bool word = false)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        if (selectionLength > 0) return Replace(text, selectionStart, selectionLength, "");
        if (selectionStart == 0) return null;

        var lineStart = LineStart(text, selectionStart);
        if (!word && selectionStart > lineStart && MarkerBackspace(text, lineStart, selectionStart) is { } marker) return marker;
        if (selectionStart == lineStart)
        {
            var length = selectionStart >= 2 && text[selectionStart - 1] == '\n' && text[selectionStart - 2] == '\r' ? 2 : 1;
            return Replace(text, selectionStart - length, length, "");
        }
        var before = text[lineStart..selectionStart];
        int remove;
        if (word)
        {
            var match = WordBack.Match(before);
            remove = match.Success ? match.Length : 1;
        }
        else
        {
            var starts = StringInfo.ParseCombiningCharacters(before);
            remove = before.Length - starts[^1];
        }
        return Replace(text, selectionStart - remove, remove, "");
    }

    /// <summary>Delete: apaga a seleção, o carácter seguinte (ou a palavra, com <paramref name="word"/>) ou junta a linha seguinte. <c>null</c> no fim da nota.</summary>
    public static MarkdownEdit? Delete(string text, int selectionStart, int selectionLength, bool word = false)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        if (selectionLength > 0) return Replace(text, selectionStart, selectionLength, "");
        if (selectionStart >= text.Length) return null;
        var lineEnd = LineEnd(text, selectionStart);
        if (selectionStart == lineEnd)
        {
            var length = text[selectionStart] == '\r' && selectionStart + 1 < text.Length && text[selectionStart + 1] == '\n' ? 2 : 1;
            return Replace(text, selectionStart, length, "");
        }
        var after = text[selectionStart..lineEnd];
        int remove;
        if (word)
        {
            var match = WordForward.Match(after);
            remove = match.Success ? match.Length : 1;
        }
        else remove = StringInfo.GetNextTextElement(after).Length;
        return Replace(text, selectionStart, remove, "");
    }

    private static MarkdownEdit? MarkerBackspace(string text, int lineStart, int caret)
    {
        var raw = text[lineStart..LineEnd(text, lineStart)];
        var (line, _) = LiveMarkdown.Classify(raw, null);
        if (line.Kind is not (LiveLineKind.Bullet or LiveLineKind.Task or LiveLineKind.Ordered or LiveLineKind.Quote or LiveLineKind.Heading)) return null;
        if (caret - lineStart != line.Prefix) return null;
        if (InsideCode(text, lineStart)) return null;
        var isList = line.Kind is LiveLineKind.Bullet or LiveLineKind.Task or LiveLineKind.Ordered;
        if (isList && line.Indent > 0)
        {
            var unit = line.Kind == LiveLineKind.Ordered ? 3 : 2;
            var drop = Math.Min(line.Indent, unit);
            return new MarkdownEdit(text.Remove(lineStart, drop), caret - drop, 0);
        }
        return new MarkdownEdit(text.Remove(lineStart, caret - lineStart), lineStart, 0);
    }

    // --- Blocos ---------------------------------------------------------------------------------------------------------------

    /// <summary>Alt+Shift+↑/↓: move o bloco (com os subitens). <c>null</c> se não houver para onde.</summary>
    public static MarkdownEdit? MoveBlock(string text, int selectionStart, int selectionLength, bool up)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        var blocks = NoteDocument.Split(text);
        var index = BlockIndexAt(blocks, selectionStart, out var offsetInBlock);
        if (index < 0) return null;
        var move = NoteBlockMoves.Move(blocks, index, up, NoteDocument.DominantTerminator(text));
        if (move is null) return null;
        var joined = NoteDocument.Join(move.Blocks);
        var blockStart = move.Blocks.Take(move.Index).Sum(block => block.Source.Length);
        var caret = Math.Min(blockStart + offsetInBlock, joined.Length);
        return new MarkdownEdit(joined, caret, Math.Min(selectionLength, joined.Length - caret));
    }

    /// <summary>Ctrl+Shift+D: duplica a linha (num parágrafo de várias linhas ou em código) ou o bloco. <c>null</c> numa linha em branco.</summary>
    public static MarkdownEdit? Duplicate(string text, int selectionStart, int selectionLength)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        var blocks = NoteDocument.Split(text);
        var index = BlockIndexAt(blocks, selectionStart, out var offsetInBlock);
        if (index < 0) return null;
        var block = blocks[index];
        if (block.Kind == NoteBlockKind.Code || (block.Kind == NoteBlockKind.Paragraph && block.Text.Contains('\n')))
        {
            var lineStart = LineStart(text, selectionStart);
            var lineEnd = LineEnd(text, selectionStart);
            var eol = NoteDocument.DominantTerminator(text);
            var line = text[lineStart..lineEnd];
            return new MarkdownEdit(text.Insert(lineEnd, eol + line), selectionStart + line.Length + eol.Length, 0);
        }
        var duplicated = NoteBlockMoves.Duplicate(blocks, index, NoteDocument.DominantTerminator(text));
        if (duplicated is null) return null;
        var joined = NoteDocument.Join(duplicated.Blocks);
        var start = duplicated.Blocks.Take(duplicated.Index).Sum(item => item.Source.Length);
        var caret = Math.Min(start + offsetInBlock, joined.Length);
        return new MarkdownEdit(joined, caret, Math.Min(selectionLength, joined.Length - caret));
    }

    private static int BlockIndexAt(IReadOnlyList<NoteBlock> blocks, int position, out int offsetInBlock)
    {
        var at = 0;
        for (var i = 0; i < blocks.Count; i++)
        {
            var end = at + blocks[i].Source.Length;
            if (position < end || (i == blocks.Count - 1 && position <= end))
            {
                offsetInBlock = position - at;
                return blocks[i].Kind == NoteBlockKind.Blank ? -1 : i;
            }
            at = end;
        }
        offsetInBlock = 0;
        return -1;
    }

    /// <summary>Bloco de código com a linguagem escolhida (a cerca de abertura leva o nome). Se já estiver numa cerca, retira-a.</summary>
    public static MarkdownEdit InsertCodeBlock(string text, int selectionStart, int selectionLength, string? language)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        var edit = MarkdownEditing.ToggleCodeBlock(text, selectionStart, selectionLength);
        var name = string.IsNullOrWhiteSpace(language) || language is "text" ? "" : language.Trim();
        if (name.Length == 0 || edit.Text.Length <= text.Length) return edit;
        var fence = LineStart(text, selectionStart);
        return new MarkdownEdit(edit.Text.Insert(fence + 3, name), edit.SelectionStart + name.Length, edit.SelectionLength);
    }

    // --- Tabelas --------------------------------------------------------------------------------------------------------------

    /// <summary>Uma linha da tabela: onde começa, o texto cru e as células (<c>S..E</c> entre barras, <c>Cs..Ce</c> o conteúdo sem espaços).</summary>
    public sealed record TableRow(int Start, string Raw, IReadOnlyList<TableCell> Cells);

    public readonly record struct TableCell(int S, int E, int Cs, int Ce);

    /// <summary>A tabela GFM com o cursor: as linhas (0 = cabeçalho, 1 = alinhamento), a linha e a coluna do cursor.</summary>
    public sealed record TableInfo(IReadOnlyList<TableRow> Rows, int FirstLine, int Columns, int Row, int Column);

    public static List<TableCell>? SplitRow(string raw)
    {
        var pipes = new List<int>();
        for (var at = 0; at < raw.Length; at++)
        {
            if (raw[at] == '\\') { at++; continue; }
            if (raw[at] == '|') pipes.Add(at);
        }
        if (pipes.Count == 0) return null;
        var bounds = new List<int> { -1 };
        bounds.AddRange(pipes);
        bounds.Add(raw.Length);
        var cells = new List<TableCell>();
        for (var index = 0; index < bounds.Count - 1; index++)
        {
            var s = bounds[index] + 1;
            var e = bounds[index + 1];
            var blank = raw[s..e].Trim().Length == 0;
            if (blank && index == 0) continue;
            if (blank && index == bounds.Count - 2) continue;
            var cs = s;
            var ce = e;
            while (cs < ce && raw[cs] is ' ' or '\t') cs++;
            while (ce > cs && raw[ce - 1] is ' ' or '\t') ce--;
            if (cs == ce) cs = ce = Math.Min(s + 1, e);
            cells.Add(new TableCell(s, e, cs, ce));
        }
        return cells;
    }

    /// <summary>A tabela bem formada onde está <paramref name="caret"/> (conservador: qualquer dúvida e é texto cru), ou <c>null</c>.</summary>
    public static TableInfo? TableAt(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        if (text.IndexOf('|') < 0) return null;
        var (lines, eols) = LiveMarkdown.SplitLines(text);
        var starts = new int[lines.Count];
        var offset = 0;
        for (var i = 0; i < lines.Count; i++) { starts[i] = offset; offset += lines[i].Length + (i < eols.Count ? eols[i].Length : 0); }
        var line = 0;
        while (line < lines.Count - 1 && starts[line + 1] <= caret) line++;
        if (!lines[line].Contains('|')) return null;
        var low = line;
        while (low > 0 && lines[low - 1].Contains('|')) low--;
        var high = line;
        while (high < lines.Count - 1 && lines[high + 1].Contains('|')) high++;
        var kinds = LiveMarkdown.ClassifyAll(lines.Take(high + 1).ToList());
        for (var i = low; i <= high; i++) if (kinds[i].Kind != LiveLineKind.Paragraph) return null;
        var range = string.Join("\n", lines.Skip(low).Take(high - low + 1));
        var table = MarkdownTable.TryParse(range);
        if (table is null) return null;
        var rows = new List<TableRow>();
        for (var i = low; i <= high; i++) rows.Add(new TableRow(starts[i], lines[i], SplitRow(lines[i]) ?? []));
        var x = caret - starts[line];
        var current = rows[line - low];
        var column = current.Cells.ToList().FindIndex(cell => x <= cell.E);
        if (column < 0) column = current.Cells.Count - 1;
        return new TableInfo(rows, low, table.ColumnCount, line - low, Math.Clamp(column, 0, table.ColumnCount - 1));
    }

    private static MarkdownEdit SelectCell(string text, TableRow row, int column)
    {
        var cell = row.Cells[Math.Min(column, row.Cells.Count - 1)];
        return new MarkdownEdit(text, row.Start + cell.Cs, cell.Ce - cell.Cs);
    }

    private static MarkdownEdit? MoveCell(string text, TableInfo table, bool backward)
    {
        var order = new List<(int Row, int Column)>();
        for (var r = 0; r < table.Rows.Count; r++)
        {
            if (r == 1) continue;
            for (var c = 0; c < table.Columns; c++) order.Add((r, c));
        }
        var row = table.Row == 1 ? 2 : table.Row;
        var position = Math.Max(0, order.IndexOf((row, table.Column)));
        if (backward)
        {
            if (position == 0 && table.Row != 1) return null;
            var (r, c) = order[Math.Max(0, position - 1)];
            return SelectCell(text, table.Rows[r], c);
        }
        if (position == order.Count - 1)
        {
            var last = table.Rows[^1];
            var end = last.Start + last.Raw.Length;
            var eol = NoteDocument.DominantTerminator(text);
            var added = eol + "|" + string.Concat(Enumerable.Repeat("  |", table.Columns));
            return new MarkdownEdit(text.Insert(end, added), end + eol.Length + 2, 0);
        }
        var (nr, nc) = order[position + 1];
        return SelectCell(text, table.Rows[nr], nc);
    }

    /// <summary>
    /// Operações da tabela com o cursor: «insert», «row-above», «row-below», «col-left», «col-right», «delete-row», «delete-col»,
    /// «align-left», «align-center», «align-right», «align-none». <c>null</c> quando não se aplicam. As linhas que não se tocam ficam como estão;
    /// as operações de linhas e colunas reescrevem a tabela na forma canónica.
    /// </summary>
    public static MarkdownEdit? Table(string text, int selectionStart, int selectionLength, string action)
    {
        (selectionStart, selectionLength) = Clamp(text, selectionStart, selectionLength);
        if (action == "insert") return MarkdownEditing.InsertTable(text, selectionStart, selectionLength);
        if (TableAt(text, selectionStart) is not { } table) return null;
        var first = table.Rows[0];
        var last = table.Rows[^1];
        var rangeEnd = last.Start + last.Raw.Length;
        var eol = NoteDocument.DominantTerminator(text);
        var model = MarkdownTable.TryParse(string.Join("\n", table.Rows.Select(row => row.Raw)));
        if (model is null) return null;
        var gridRow = table.Row <= 1 ? 0 : table.Row - 1;
        var column = table.Column;
        var focusRow = gridRow;
        var focusColumn = column;
        var changed = action switch
        {
            "row-above" => model.InsertRow(focusRow = Math.Max(1, gridRow)),
            "row-below" => model.InsertRow(focusRow = gridRow + 1),
            "delete-row" => model.RemoveRow(gridRow) && (focusRow = Math.Min(gridRow, model.RowCount - 1)) >= 0,
            "col-left" => model.InsertColumn(column),
            "col-right" => model.InsertColumn(focusColumn = column + 1),
            "delete-col" => model.RemoveColumn(column) && (focusColumn = Math.Min(column, model.ColumnCount - 1)) >= 0,
            "align-left" => model.SetAlignment(column, MarkdownTableAlignment.Left),
            "align-center" => model.SetAlignment(column, MarkdownTableAlignment.Center),
            "align-right" => model.SetAlignment(column, MarkdownTableAlignment.Right),
            "align-none" => model.SetAlignment(column, MarkdownTableAlignment.None),
            _ => false
        };
        if (!changed) return null;
        var markdown = model.ToMarkdown(eol);
        var result = text[..first.Start] + markdown + text[rangeEnd..];
        // O cursor vai para a célula pedida, na tabela reescrita.
        var rewritten = markdown.Split(eol);
        var rowLine = focusRow == 0 ? 0 : focusRow + 1;
        var offset = first.Start + rewritten.Take(rowLine).Sum(item => item.Length + eol.Length);
        var cells = SplitRow(rewritten[rowLine]);
        var target = cells is { Count: > 0 } ? cells[Math.Min(focusColumn, cells.Count - 1)] : new TableCell(0, 0, 0, 0);
        return new MarkdownEdit(result, offset + target.Cs, target.Ce - target.Cs);
    }

    /// <summary>Está o cursor numa tabela bem formada? (O Enter e o Tab têm comportamento próprio nelas.)</summary>
    public static bool IsInTable(string text, int caret) => TableAt(text, caret) is not null;

    /// <summary>A linha de código com cerca (para ativar o botão «Bloco de código» e o seu estado premido).</summary>
    public static bool IsInCodeBlock(string text, int caret) => InsideCode(text, Math.Clamp(caret, 0, text.Length));
}
