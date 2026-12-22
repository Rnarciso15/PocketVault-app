// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using PocketVault.Core.Notes;

// WinForms is referenced for the tray icon, so System.Drawing is in scope and defines these
// names too. The aliases pick WPF once, the same way MainWindow does for its key events.
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// Renders parsed Markdown into a WPF <see cref="FlowDocument"/>.
/// </summary>
/// <remarks>
/// The document is built here and never stored: what persists is the Markdown the user typed,
/// and this is a view of it. That direction matters — the moment a FlowDocument became the
/// saved artefact, the note would need this application, and this version of WPF, to be
/// readable at all.
/// </remarks>
public static class MarkdownFlowDocument
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");

    public static FlowDocument Render(string? markdown, ResourceDictionary? palette = null)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 14,
            PagePadding = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = CodePalette.Text(palette)
        };

        foreach (var block in MarkdownDocument.Parse(markdown))
            document.Blocks.Add(ToBlock(block, palette));

        if (document.Blocks.Count == 0)
            document.Blocks.Add(new Paragraph(new Run(Loc.Get("MarkdownFlowDocument_EstaNotaEstaVazia")) { Foreground = CodePalette.Muted(palette) }));

        return document;
    }

    private static Block ToBlock(MarkdownBlock block, ResourceDictionary? palette) => block.Kind switch
    {
        MarkdownBlockKind.Heading => Heading(block, palette),
        MarkdownBlockKind.CodeBlock => CodeBlock(block, palette),
        MarkdownBlockKind.BulletItem => ListItem(block, "•", palette),
        MarkdownBlockKind.NumberedItem => ListItem(block, "—", palette),
        _ => new Paragraph { Margin = new Thickness(0, 0, 0, 10), Inlines = { } }.With(block, palette)
    };

    private static Block Heading(MarkdownBlock block, ResourceDictionary? palette)
    {
        var paragraph = new Paragraph
        {
            FontSize = block.HeadingLevel switch { 1 => 22, 2 => 18, _ => 15.5 },
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, block.HeadingLevel == 1 ? 0 : 14, 0, 6)
        };
        return paragraph.With(block, palette);
    }

    private static Block ListItem(MarkdownBlock block, string marker, ResourceDictionary? palette)
    {
        var paragraph = new Paragraph { Margin = new Thickness(14, 0, 0, 4), TextIndent = -14 };
        paragraph.Inlines.Add(new Run($"{marker}  ") { Foreground = CodePalette.Accent(palette) });
        return paragraph.With(block, palette);
    }

    /// <summary>
    /// A code block is a bordered paragraph whose runs come from the highlighter. The language
    /// label is shown so a reader knows what they are looking at even when the colours are
    /// wrong, which they occasionally will be — the highlighter is a lexer, not a parser.
    /// </summary>
    private static Block CodeBlock(MarkdownBlock block, ResourceDictionary? palette)
    {
        var language = CodeHighlighter.Resolve(block.Language);
        var paragraph = new Paragraph
        {
            FontFamily = Mono,
            FontSize = 12.5,
            Background = CodePalette.CodeBackground(palette),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 4, 0, 12),
            BorderBrush = CodePalette.CodeBorder(palette),
            BorderThickness = new Thickness(1)
        };

        if (language.Id != "text")
            paragraph.Inlines.Add(new Run(language.DisplayName + "\n")
            {
                FontSize = 10.5,
                Foreground = CodePalette.Muted(palette)
            });

        foreach (var token in CodeHighlighter.Tokenize(block.Code, language))
            paragraph.Inlines.Add(new Run(token.Text) { Foreground = TokenBrush(token.Kind, palette) });

        return paragraph;
    }

    private static Paragraph With(this Paragraph paragraph, MarkdownBlock block, ResourceDictionary? palette)
    {
        foreach (var inline in block.Inlines) paragraph.Inlines.Add(ToInline(inline, palette));
        return paragraph;
    }

    private static Inline ToInline(MarkdownInline inline, ResourceDictionary? palette) => inline.Kind switch
    {
        MarkdownInlineKind.Bold => new Run(inline.Text) { FontWeight = FontWeights.SemiBold },
        MarkdownInlineKind.Italic => new Run(inline.Text) { FontStyle = FontStyles.Italic },
        MarkdownInlineKind.Code => new Run(inline.Text)
        {
            FontFamily = Mono,
            FontSize = 12.5,
            Background = CodePalette.CodeBackground(palette),
            Foreground = CodePalette.Accent(palette)
        },
        _ => new Run(inline.Text)
    };

    private static Brush TokenBrush(CodeTokenKind kind, ResourceDictionary? palette) => CodePalette.Token(kind, palette);
}
