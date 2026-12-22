// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using PocketVault.Core.Notes;

using FontFamily = System.Windows.Media.FontFamily;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// Enche um <see cref="TextBlock"/> com o texto de um bloco já formatado, escondendo os marcadores em linha quando o cursor
/// não está no bloco (só usado nos blocos que os têm). Recebe <b>uma</b> linha lógica e usa os pedaços já classificados
/// por <see cref="MarkdownDocument.ParseInlines"/>, o mesmo classificador da pré-visualização.
/// </summary>
public static class InlineMarkdown
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");

    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(string), typeof(InlineMarkdown), new PropertyMetadata(null, OnSourceChanged));

    public static void SetSource(DependencyObject element, string? value) => element.SetValue(SourceProperty, value);
    public static string? GetSource(DependencyObject element) => (string?)element.GetValue(SourceProperty);

    /// <summary>
    /// O mesmo texto com os marcadores visíveis, a cinzento, para pintar por baixo da caixa de texto do
    /// bloco ativo. Tem de ter exatamente os mesmos caracteres e a mesma métrica que a caixa — por isso
    /// só muda a cor, nunca o peso, o estilo ou o tipo de letra.
    /// </summary>
    public static readonly DependencyProperty ActiveSourceProperty = DependencyProperty.RegisterAttached(
        "ActiveSource", typeof(string), typeof(InlineMarkdown), new PropertyMetadata(null, OnActiveSourceChanged));

    public static void SetActiveSource(DependencyObject element, string? value) => element.SetValue(ActiveSourceProperty, value);
    public static string? GetActiveSource(DependencyObject element) => (string?)element.GetValue(ActiveSourceProperty);

    /// <summary>Quem abre as ligações. Substituível nos testes para nada abrir de verdade.</summary>
    public static IExternalUriLauncher Launcher { get; set; } = new WindowsExternalUriLauncher();

    private static void OnSourceChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock target) return;
        target.Inlines.Clear();

        foreach (var inline in MarkdownDocument.ParseInlines(args.NewValue as string ?? ""))
            target.Inlines.Add(inline.Kind switch
            {
                MarkdownInlineKind.Bold => new Bold(new Run(inline.Text)),
                MarkdownInlineKind.Italic => new Italic(new Run(inline.Text)),
                MarkdownInlineKind.Code => new Run(inline.Text) { FontFamily = Mono },
                MarkdownInlineKind.Strike => new Run(inline.Text) { TextDecorations = TextDecorations.Strikethrough },
                MarkdownInlineKind.Link => Link(inline),
                _ => (Inline)new Run(inline.Text)
            });
    }

    private static void OnActiveSourceChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock target) return;
        target.Inlines.Clear();

        foreach (var inline in MarkdownDocument.ParseInlines(args.NewValue as string ?? ""))
        {
            if (inline.Open.Length > 0) target.Inlines.Add(Marker(inline.Open));
            target.Inlines.Add(new Run(inline.Text));
            if (inline.Close.Length > 0) target.Inlines.Add(Marker(inline.Close));
        }
    }

    private static Run Marker(string text)
    {
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, "Pv.Text2");
        return run;
    }

    /// <summary>
    /// Uma ligação desenhada. Abre com Ctrl+clique (como no Word) ou com Enter no teclado; um clique
    /// simples entra no bloco para o editar. Só abre http, https e mailto — verificado outra vez ao abrir.
    /// </summary>
    private static Inline Link(MarkdownInline inline)
    {
        var link = new Hyperlink(new Run(inline.Text)) { Tag = inline.Url };
        link.SetResourceReference(TextElement.ForegroundProperty, "Pv.Accent");
        link.ToolTip = Loc.Get("InlineMarkdown_OpenHint", inline.Url);
        link.Click += OnLinkClick;
        return link;
    }

    private static void OnLinkClick(object sender, RoutedEventArgs args)
    {
        if (sender is not Hyperlink { Tag: string url } link) return;
        if (!(Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || !link.IsMouseOver)) return;
        if (!MarkdownEditing.IsSafeLinkTarget(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        try { Launcher.Open(uri); }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) { }
    }
}

/// <summary>
/// Enche um <see cref="TextBlock"/> com código já colorido, com o mesmo <see cref="CodeHighlighter"/> e cores do
/// <c>MarkdownFlowDocument</c>. O bloco mostra-se desenhado quando o cursor está noutro sítio e vira caixa ao entrar.
/// </summary>
public static class HighlightedCode
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(string), typeof(HighlightedCode), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty LanguageProperty = DependencyProperty.RegisterAttached(
        "Language", typeof(string), typeof(HighlightedCode), new PropertyMetadata(null, OnChanged));

    public static void SetSource(DependencyObject element, string? value) => element.SetValue(SourceProperty, value);
    public static string? GetSource(DependencyObject element) => (string?)element.GetValue(SourceProperty);
    public static void SetLanguage(DependencyObject element, string? value) => element.SetValue(LanguageProperty, value);
    public static string? GetLanguage(DependencyObject element) => (string?)element.GetValue(LanguageProperty);

    private static void OnChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock target) return;
        target.Inlines.Clear();

        foreach (var token in CodeHighlighter.Tokenize(GetSource(target) ?? "", GetLanguage(target)))
            target.Inlines.Add(new Run(token.Text) { Foreground = Colour(token.Kind) });
    }

    private static System.Windows.Media.Brush Colour(CodeTokenKind kind) => CodePalette.Token(kind);
}
