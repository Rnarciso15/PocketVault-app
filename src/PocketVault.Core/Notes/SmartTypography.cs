// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

/// <summary>
/// Aspas e travessões tipográficos ao escrever. <b>Opcional e desligado por omissão</b>: muda os
/// caracteres que se guardam, por isso só corre se a pessoa o ligar.
/// </summary>
/// <remarks>
/// <para>Regras (português europeu):</para>
/// <list type="bullet">
/// <item>«"» abre «« » no início ou depois de espaço/abertura e fecha « »» depois de texto;</item>
/// <item>«'» depois de letra é apóstrofo «’»; noutros sítios abre «‘» ou fecha «’»;</item>
/// <item>«--» vira travessão médio «–» e «–-» vira travessão «—».</item>
/// </list>
/// <para>Nunca no início de uma linha (seria «---», a linha horizontal, ou «- », uma lista), dentro de
/// código em linha (número ímpar de crases antes do cursor) nem em blocos de código (quem chama verifica).</para>
/// </remarks>
public static class SmartTypography
{
    /// <summary>A edição a aplicar em vez de inserir <paramref name="typed"/>, ou <c>null</c> para inserir normalmente.</summary>
    public static MarkdownEdit? OnInput(string text, int selectionStart, int selectionLength, string typed)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (typed is not ("\"" or "'" or "-") || selectionLength != 0) return null;
        var caret = Math.Clamp(selectionStart, 0, text.Length);
        var lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var line = text[lineStart..caret];
        if (line.Count(c => c == '`') % 2 == 1) return null;
        var before = caret > 0 ? text[caret - 1] : '\n';

        switch (typed)
        {
            case "\"":
            {
                var opening = IsOpeningContext(before);
                return Insert(text, caret, opening ? "«" : "»");
            }
            case "'":
            {
                if (char.IsLetterOrDigit(before)) return Insert(text, caret, "’");
                return Insert(text, caret, IsOpeningContext(before) ? "‘" : "’");
            }
            default:
            {
                if (line.Trim().Length <= 1) return null; // início da linha: lista ou linha horizontal
                if (before == '-' && caret >= 2 && text[caret - 2] != '-')
                    return Replace(text, caret - 1, 1, "–");
                if (before == '–')
                    return Replace(text, caret - 1, 1, "—");
                return null;
            }
        }
    }

    private static bool IsOpeningContext(char before) => char.IsWhiteSpace(before) || before is '(' or '[' or '{' or '«' or '‘' or '—' or '–';

    private static MarkdownEdit Insert(string text, int caret, string value) =>
        new(text[..caret] + value + text[caret..], caret + value.Length, 0);

    private static MarkdownEdit Replace(string text, int start, int length, string value) =>
        new(text[..start] + value + text[(start + length)..], start + value.Length, 0);
}
