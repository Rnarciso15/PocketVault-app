// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;

namespace PocketVault.Core.Notes;

/// <summary>O resultado de mover ou duplicar: os blocos novos e onde ficou o bloco que se moveu.</summary>
public sealed record NoteBlockMove(IReadOnlyList<NoteBlock> Blocks, int Index);

/// <summary>
/// Mover blocos para cima e para baixo (Alt+Shift+↑/↓, arrastar e largar) e duplicar (Ctrl+Shift+D).
/// </summary>
/// <remarks>
/// <para><b>A unidade que se move.</b> Um item de lista move-se com os seus subitens e só entre os
/// irmãos do mesmo nível (não sai do pai). Qualquer outro bloco troca com a unidade vizinha que não seja
/// linha em branco — uma lista inteira ou uma citação inteira contam como uma unidade —, e as linhas em
/// branco que os separavam ficam onde estavam.</para>
///
/// <para><b>Nada muda de forma por acidente.</b> Se duas unidades ficarem coladas sem linha em branco, mete-se
/// uma (senão um parágrafo colado a «---» passava a título, ou a uma lista passava a continuação dela).
/// Um bloco que fique a meio sem terminador recebe o da nota. As listas numeradas onde houve movimento
/// são renumeradas a partir do menor número escrito; as outras não se tocam.</para>
/// </remarks>
public static class NoteBlockMoves
{
    public static bool IsListItem(NoteBlock block) => block.Kind is NoteBlockKind.Bullet or NoteBlockKind.Numbered or NoteBlockKind.Task;

    /// <summary>Move o bloco (e os subitens) uma posição. <c>null</c> quando não há para onde ir.</summary>
    public static NoteBlockMove? Move(IReadOnlyList<NoteBlock> blocks, int index, bool up, string newline = "\n")
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (index < 0 || index >= blocks.Count || blocks[index].Kind == NoteBlockKind.Blank) return null;
        var block = blocks[index];
        var end = UnitEnd(blocks, index);

        int aStart, aEnd, bStart, bEnd;
        if (IsListItem(block))
        {
            var indent = NoteDocument.IndentOf(block);
            if (up)
            {
                var k = index - 1;
                while (k >= 0 && IsListItem(blocks[k]) && NoteDocument.IndentOf(blocks[k]) > indent) k--;
                if (k < 0 || !IsListItem(blocks[k]) || NoteDocument.IndentOf(blocks[k]) != indent) return null;
                (aStart, aEnd, bStart, bEnd) = (k, index, index, end);
            }
            else
            {
                if (end >= blocks.Count || !IsListItem(blocks[end]) || NoteDocument.IndentOf(blocks[end]) != indent) return null;
                (aStart, aEnd, bStart, bEnd) = (index, end, end, UnitEnd(blocks, end));
            }
            var swapped = Swap(blocks, aStart, aEnd, bStart, bEnd, gap: false, newline);
            var moved = up ? aStart : aStart + (bEnd - bStart);
            return new NoteBlockMove(Renumber(swapped, moved), moved);
        }

        if (block.Kind == NoteBlockKind.Quote)
        {
            // Uma linha de citação move-se dentro da citação, como um item na lista.
            var neighbour = up ? index - 1 : index + 1;
            if (neighbour < 0 || neighbour >= blocks.Count || blocks[neighbour].Kind != NoteBlockKind.Quote) return MoveUnit(blocks, QuoteStart(blocks, index), QuoteEnd(blocks, index), up, newline);
            var swapped = up ? Swap(blocks, neighbour, index, index, index + 1, false, newline) : Swap(blocks, index, index + 1, neighbour, neighbour + 1, false, newline);
            return new NoteBlockMove(swapped, neighbour);
        }

        return MoveUnit(blocks, index, end, up, newline);
    }

    /// <summary>Duplica o bloco logo a seguir a ele (um item duplica só a sua linha). <c>null</c> numa linha em branco.</summary>
    public static NoteBlockMove? Duplicate(IReadOnlyList<NoteBlock> blocks, int index, string newline = "\n")
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (index < 0 || index >= blocks.Count || blocks[index].Kind == NoteBlockKind.Blank) return null;
        var list = blocks.ToList();
        var original = Terminated(list[index], newline);
        list[index] = original;
        var at = index + 1;
        // Dois parágrafos, dois blocos de código ou duas tabelas colados seriam lidos como um só.
        if (original.Kind is NoteBlockKind.Paragraph or NoteBlockKind.Code or NoteBlockKind.Rule)
            list.Insert(at++, NoteDocument.WithTerminator(NoteDocument.BlankLine(), newline));
        list.Insert(at, original);
        return new NoteBlockMove(original.Kind == NoteBlockKind.Numbered ? Renumber(list, at) : list, at);
    }

    /// <summary>Duplica a linha onde está <paramref name="caret"/> num texto de várias linhas (parágrafo ou código).</summary>
    public static string DuplicateLine(string text, int caret, out int newCaret)
    {
        ArgumentNullException.ThrowIfNull(text);
        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var end = text.IndexOf('\n', caret);
        if (end < 0) end = text.Length;
        var line = text[start..end];
        newCaret = caret + line.Length + 1;
        return text[..end] + "\n" + line + text[end..];
    }

    /// <summary>
    /// Renumera a lista numerada (ao mesmo nível) que contém o bloco, a partir do menor número escrito.
    /// Só os itens cujo número muda são reescritos.
    /// </summary>
    public static IReadOnlyList<NoteBlock> Renumber(IReadOnlyList<NoteBlock> blocks, int index)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (index < 0 || index >= blocks.Count || blocks[index].Kind != NoteBlockKind.Numbered) return blocks;
        var indent = NoteDocument.IndentOf(blocks[index]);

        var siblings = new List<int>();
        var start = index;
        while (start - 1 >= 0 && IsListItem(blocks[start - 1]) && NoteDocument.IndentOf(blocks[start - 1]) >= indent) start--;
        for (var i = start; i < blocks.Count && IsListItem(blocks[i]) && NoteDocument.IndentOf(blocks[i]) >= indent; i++)
            if (NoteDocument.IndentOf(blocks[i]) == indent && blocks[i].Kind == NoteBlockKind.Numbered) siblings.Add(i);
        if (siblings.Count == 0) return blocks;

        var first = siblings.Select(i => NumberOf(blocks[i].Source) ?? 1).Min();
        var list = blocks.ToList();
        var next = first;
        foreach (var i in siblings)
        {
            if (NumberOf(list[i].Source) != next) list[i] = WithNumber(list[i], next);
            next++;
        }
        return list;
    }

    private static NoteBlockMove? MoveUnit(IReadOnlyList<NoteBlock> blocks, int start, int end, bool up, string newline)
    {
        if (up)
        {
            var p = start - 1;
            while (p >= 0 && blocks[p].Kind == NoteBlockKind.Blank) p--;
            if (p < 0) return null;
            var neighbourStart = UnitStart(blocks, p);
            var swapped = Swap(blocks, neighbourStart, p + 1, start, end, gap: p + 1 == start, newline);
            return new NoteBlockMove(swapped, neighbourStart);
        }
        else
        {
            var n = end;
            while (n < blocks.Count && blocks[n].Kind == NoteBlockKind.Blank) n++;
            if (n >= blocks.Count) return null;
            var neighbourEnd = UnitEndAt(blocks, n);
            var swapped = Swap(blocks, start, end, n, neighbourEnd, gap: n == end, newline);
            var moved = start + (neighbourEnd - n) + (n - end) + (n == end ? 1 : 0);
            return new NoteBlockMove(swapped, moved);
        }
    }

    /// <summary>Troca dois intervalos [aStart,aEnd) e [bStart,bEnd), mantendo o que estava entre eles.</summary>
    private static IReadOnlyList<NoteBlock> Swap(IReadOnlyList<NoteBlock> blocks, int aStart, int aEnd, int bStart, int bEnd, bool gap, string newline)
    {
        var result = new List<NoteBlock>(blocks.Count + 1);
        result.AddRange(blocks.Take(aStart));
        result.AddRange(blocks.Skip(bStart).Take(bEnd - bStart));
        if (gap) result.Add(NoteDocument.WithTerminator(NoteDocument.BlankLine(), newline));
        result.AddRange(blocks.Skip(aEnd).Take(bStart - aEnd));
        result.AddRange(blocks.Skip(aStart).Take(aEnd - aStart));
        result.AddRange(blocks.Skip(bEnd));
        // Quem ficou a meio da nota precisa de terminador; o último fica como estava se já era o último.
        for (var i = 0; i < result.Count - 1; i++) result[i] = Terminated(result[i], newline);
        return result;
    }

    private static NoteBlock Terminated(NoteBlock block, string newline) =>
        block.Source.EndsWith('\n') || block.Source.EndsWith('\r') ? block : NoteDocument.WithTerminator(block, newline);

    /// <summary>Onde acaba o bloco com os seus subitens (exclusivo).</summary>
    private static int UnitEnd(IReadOnlyList<NoteBlock> blocks, int index)
    {
        if (!IsListItem(blocks[index])) return index + 1;
        var indent = NoteDocument.IndentOf(blocks[index]);
        var j = index + 1;
        while (j < blocks.Count && IsListItem(blocks[j]) && NoteDocument.IndentOf(blocks[j]) > indent) j++;
        return j;
    }

    /// <summary>A unidade vizinha que começa em <paramref name="index"/> quando se desce: listas e citações inteiras.</summary>
    private static int UnitEndAt(IReadOnlyList<NoteBlock> blocks, int index)
    {
        if (IsListItem(blocks[index])) { var j = index; while (j < blocks.Count && IsListItem(blocks[j])) j++; return j; }
        if (blocks[index].Kind == NoteBlockKind.Quote) return QuoteEnd(blocks, index);
        return index + 1;
    }

    private static int UnitStart(IReadOnlyList<NoteBlock> blocks, int index)
    {
        if (IsListItem(blocks[index])) { var j = index; while (j - 1 >= 0 && IsListItem(blocks[j - 1])) j--; return j; }
        if (blocks[index].Kind == NoteBlockKind.Quote) return QuoteStart(blocks, index);
        return index;
    }

    private static int QuoteStart(IReadOnlyList<NoteBlock> blocks, int index)
    {
        while (index - 1 >= 0 && blocks[index - 1].Kind == NoteBlockKind.Quote) index--;
        return index;
    }

    private static int QuoteEnd(IReadOnlyList<NoteBlock> blocks, int index)
    {
        while (index < blocks.Count && blocks[index].Kind == NoteBlockKind.Quote) index++;
        return index;
    }

    private static int? NumberOf(string source)
    {
        var lead = source.Length - source.TrimStart(' ', '\t').Length;
        var digits = 0;
        while (lead + digits < source.Length && char.IsAsciiDigit(source[lead + digits])) digits++;
        return digits is > 0 and <= 9 && int.TryParse(source.AsSpan(lead, digits), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static NoteBlock WithNumber(NoteBlock block, int number)
    {
        var source = block.Source;
        var lead = source.Length - source.TrimStart(' ', '\t').Length;
        var digits = 0;
        while (lead + digits < source.Length && char.IsAsciiDigit(source[lead + digits])) digits++;
        return block with { Source = source[..lead] + number.ToString(CultureInfo.InvariantCulture) + source[(lead + digits)..] };
    }
}
