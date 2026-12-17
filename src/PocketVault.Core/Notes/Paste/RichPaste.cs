// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes.Paste;

/// <summary>
/// Escolhe o que aproveitar de um colar com formatação: primeiro o HTML (é o que traz mais estrutura —
/// listas, tabelas, títulos), depois o RTF. <c>null</c> manda o editor colar o texto simples.
/// </summary>
public static class RichPaste
{
    public static string? ToMarkdown(string? html, string? rtf)
    {
        try
        {
            return HtmlPasteReader.ToMarkdown(html) ?? RtfPasteReader.ToMarkdown(rtf);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Um leitor que tropeça nunca impede o colar: fica o texto simples.
            return null;
        }
    }
}
