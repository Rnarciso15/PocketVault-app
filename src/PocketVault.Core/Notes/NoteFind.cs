// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

/// <summary>As opções de «Procurar»: maiúsculas/minúsculas e palavra inteira.</summary>
public readonly record struct NoteFindOptions(bool MatchCase = false, bool WholeWord = false);

/// <summary>Uma ocorrência: o bloco onde está e a posição dentro do texto editável desse bloco.</summary>
public readonly record struct NoteFindMatch(int Block, int Start, int Length);

/// <summary>
/// Procurar e substituir no texto editável dos blocos.
/// </summary>
/// <remarks>
/// <para>Procura no texto editável de cada bloco, não no Markdown inteiro: os marcadores de bloco
/// (<c>#</c>, <c>-</c>, <c>1.</c>, <c>[ ]</c>, <c>&gt;</c>, cercas) nunca são encontrados nem substituídos;
/// os marcadores em linha (<c>**</c>, <c>~~</c>, <c>[]()</c>) fazem parte do texto editável.</para>
///
/// <para>Comparação ordinal; palavra inteira = sem letra, dígito nem «_» antes e depois.</para>
/// </remarks>
public static class NoteFind
{
    public const int MaximumMatches = 10_000;

    public static List<(int Start, int Length)> FindAll(string? text, string? query, NoteFindOptions options)
    {
        var result = new List<(int, int)>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return result;
        var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var index = 0;
        while (index <= text.Length - query.Length && result.Count < MaximumMatches)
        {
            var found = text.IndexOf(query, index, comparison);
            if (found < 0) break;
            if (!options.WholeWord || IsWordBoundary(text, found, query.Length))
            {
                result.Add((found, query.Length));
                index = found + query.Length;
            }
            else index = found + 1;
        }
        return result;
    }

    public static List<NoteFindMatch> FindAll(IReadOnlyList<string> blockTexts, string? query, NoteFindOptions options)
    {
        ArgumentNullException.ThrowIfNull(blockTexts);
        var result = new List<NoteFindMatch>();
        for (var b = 0; b < blockTexts.Count && result.Count < MaximumMatches; b++)
            foreach (var (start, length) in FindAll(blockTexts[b], query, options))
                result.Add(new NoteFindMatch(b, start, length));
        return result;
    }

    /// <summary>Substitui todas as ocorrências num texto. Devolve o texto novo e quantas trocou.</summary>
    public static (string Text, int Count) ReplaceAll(string text, string query, string replacement, NoteFindOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        replacement ??= "";
        var matches = FindAll(text, query, options);
        if (matches.Count == 0) return (text, 0);
        var output = new System.Text.StringBuilder(text.Length);
        var last = 0;
        foreach (var (start, length) in matches)
        {
            output.Append(text, last, start - last).Append(replacement);
            last = start + length;
        }
        output.Append(text, last, text.Length - last);
        return (output.ToString(), matches.Count);
    }

    /// <summary>A ocorrência a seguir (ou antes) de uma posição, dando a volta. -1 sem ocorrências.</summary>
    public static int NextIndex(IReadOnlyList<NoteFindMatch> matches, int block, int caret, bool backwards)
    {
        ArgumentNullException.ThrowIfNull(matches);
        if (matches.Count == 0) return -1;
        if (!backwards)
        {
            for (var i = 0; i < matches.Count; i++)
                if (matches[i].Block > block || (matches[i].Block == block && matches[i].Start >= caret)) return i;
            return 0;
        }
        for (var i = matches.Count - 1; i >= 0; i--)
            if (matches[i].Block < block || (matches[i].Block == block && matches[i].Start < caret)) return i;
        return matches.Count - 1;
    }

    private static bool IsWordBoundary(string text, int start, int length)
    {
        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
        return (start == 0 || !IsWord(text[start - 1])) && (start + length >= text.Length || !IsWord(text[start + length]));
    }
}
