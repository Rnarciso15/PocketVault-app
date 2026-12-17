// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;

namespace PocketVault.Core.Notes;

public enum MarkdownTableAlignment { None, Left, Center, Right }

/// <summary>
/// Uma tabela GFM que o editor desenha como grelha editável célula a célula.
/// </summary>
/// <remarks>
/// <para>Só se reconhece uma tabela <b>bem formada</b>: todas as linhas com uma barra vertical, a segunda
/// linha feita só de separadores (<c>---</c>, <c>:--</c>, <c>:-:</c>, <c>--:</c>) e o mesmo número de
/// colunas no cabeçalho e nos separadores. Qualquer outra coisa fica texto cru — nunca se adivinha.</para>
///
/// <para>O texto guardado só muda quando alguém mexe na tabela: ler e voltar a mostrar não toca no bloco.
/// Ao mudar, a tabela escreve-se na forma canónica (<see cref="ToMarkdown"/>). Dentro de uma célula
/// a barra vertical mostra-se como «|» e guarda-se escapada («\|»).</para>
///
/// <para>As coordenadas são de grelha: a linha 0 é o cabeçalho e as linhas de dados começam em 1.</para>
/// </remarks>
public sealed class MarkdownTable
{
    public const int MaximumColumns = 64;
    public const int MaximumRows = 2_000;

    private MarkdownTable(List<List<string>> grid, List<MarkdownTableAlignment> alignments)
    {
        Grid = grid;
        Alignments = alignments;
    }

    /// <summary>As células, linha a linha (0 = cabeçalho). Todas as linhas têm <see cref="ColumnCount"/> células.</summary>
    public List<List<string>> Grid { get; }
    public List<MarkdownTableAlignment> Alignments { get; }
    public int ColumnCount => Alignments.Count;
    public int RowCount => Grid.Count;

    public static MarkdownTable Create(int columns, int bodyRows)
    {
        columns = Math.Clamp(columns, 1, MaximumColumns);
        var grid = new List<List<string>> { Enumerable.Range(1, columns).Select(i => $"Coluna {i}").ToList() };
        for (var r = 0; r < Math.Clamp(bodyRows, 0, MaximumRows); r++) grid.Add(Enumerable.Repeat("", columns).ToList());
        return new MarkdownTable(grid, Enumerable.Repeat(MarkdownTableAlignment.None, columns).ToList());
    }

    /// <summary>A tabela, se o texto for exatamente uma tabela GFM bem formada; senão <c>null</c>.</summary>
    public static MarkdownTable? TryParse(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 1_000_000) return null;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count < 2 || lines.Count > MaximumRows + 1) return null;
        if (lines.Any(line => line.Trim().Length == 0 || line.Length - line.TrimStart(' ').Length > 3 || SplitRow(line) is null)) return null;

        var header = SplitRow(lines[0])!;
        var delimiter = SplitRow(lines[1])!;
        if (header.Count != delimiter.Count || header.Count > MaximumColumns) return null;
        var alignments = new List<MarkdownTableAlignment>(delimiter.Count);
        foreach (var cell in delimiter)
        {
            var value = cell.Trim();
            var left = value.StartsWith(':');
            var right = value.EndsWith(':');
            var dashes = value.Trim(':');
            if (dashes.Length == 0 || dashes.Any(c => c != '-') || (value.Length > 1 && value[1..^1].Contains(':'))) return null;
            alignments.Add(left && right ? MarkdownTableAlignment.Center : left ? MarkdownTableAlignment.Left : right ? MarkdownTableAlignment.Right : MarkdownTableAlignment.None);
        }

        var grid = new List<List<string>> { header.Select(Unescape).ToList() };
        foreach (var line in lines.Skip(2))
        {
            var cells = SplitRow(line)!.Select(Unescape).ToList();
            // Como em GFM: células a mais descartam-se e as que faltam ficam vazias.
            while (cells.Count < header.Count) cells.Add("");
            if (cells.Count > header.Count) cells.RemoveRange(header.Count, cells.Count - header.Count);
            grid.Add(cells);
        }
        return new MarkdownTable(grid, alignments);
    }

    /// <summary>A forma canónica: «| a | b |», uma linha por fila, separadores com o alinhamento.</summary>
    public string ToMarkdown(string newline = "\n")
    {
        var output = new StringBuilder();
        for (var r = 0; r < Grid.Count; r++)
        {
            if (r > 0) output.Append(newline);
            output.Append("| ").Append(string.Join(" | ", Grid[r].Select(Escape))).Append(" |");
            if (r == 0)
            {
                output.Append(newline).Append('|');
                foreach (var alignment in Alignments)
                    output.Append(alignment switch
                    {
                        MarkdownTableAlignment.Left => " :-- |",
                        MarkdownTableAlignment.Center => " :-: |",
                        MarkdownTableAlignment.Right => " --: |",
                        _ => " --- |"
                    });
            }
        }
        return output.ToString();
    }

    public void SetCell(int row, int column, string text)
    {
        if (row < 0 || row >= RowCount || column < 0 || column >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(row));
        // Uma célula é uma linha: quebras viram espaços.
        Grid[row][column] = (text ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
    }

    /// <summary>Insere uma linha de dados vazia na posição de grelha <paramref name="at"/> (1…RowCount).</summary>
    public bool InsertRow(int at)
    {
        if (RowCount > MaximumRows) return false;
        Grid.Insert(Math.Clamp(at, 1, RowCount), Enumerable.Repeat("", ColumnCount).ToList());
        return true;
    }

    /// <summary>Tira uma linha de dados. O cabeçalho nunca sai (sem ele não há tabela).</summary>
    public bool RemoveRow(int row)
    {
        if (row < 1 || row >= RowCount) return false;
        Grid.RemoveAt(row);
        return true;
    }

    public bool InsertColumn(int at)
    {
        if (ColumnCount >= MaximumColumns) return false;
        at = Math.Clamp(at, 0, ColumnCount);
        for (var r = 0; r < RowCount; r++) Grid[r].Insert(at, r == 0 ? $"Coluna {ColumnCount + 1}" : "");
        Alignments.Insert(at, MarkdownTableAlignment.None);
        return true;
    }

    /// <summary>Tira uma coluna. A última nunca sai.</summary>
    public bool RemoveColumn(int column)
    {
        if (ColumnCount <= 1 || column < 0 || column >= ColumnCount) return false;
        foreach (var row in Grid) row.RemoveAt(column);
        Alignments.RemoveAt(column);
        return true;
    }

    public bool SetAlignment(int column, MarkdownTableAlignment alignment)
    {
        if (column < 0 || column >= ColumnCount || Alignments[column] == alignment) return false;
        Alignments[column] = alignment;
        return true;
    }

    /// <summary>As células de uma linha, partidas nas barras não escapadas; <c>null</c> se não houver barra.</summary>
    private static List<string>? SplitRow(string line)
    {
        var trimmed = line.Trim();
        var cells = new List<string>();
        var current = new StringBuilder();
        var sawPipe = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c == '\\' && i + 1 < trimmed.Length) { current.Append(c).Append(trimmed[++i]); continue; }
            if (c == '|') { sawPipe = true; cells.Add(current.ToString()); current.Clear(); continue; }
            current.Append(c);
        }
        cells.Add(current.ToString());
        if (!sawPipe) return null;
        if (trimmed.StartsWith('|')) cells.RemoveAt(0);
        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal) && cells.Count > 0) cells.RemoveAt(cells.Count - 1);
        if (cells.Count == 0) return null;
        return cells.Select(cell => cell.Trim()).ToList();
    }

    private static string Unescape(string cell) => cell.Replace("\\|", "|", StringComparison.Ordinal);

    private static string Escape(string cell) => cell.Replace("\\|", "|", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);
}
