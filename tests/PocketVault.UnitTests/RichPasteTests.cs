// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes.Paste;

namespace PocketVault.UnitTests;

/// <summary>
/// Colar com formatação: HTML (Word, Google Docs, páginas web) e RTF para Markdown, com lista de permissão.
/// Todas as amostras são sintéticas e escritas à mão, à imagem do que cada origem produz.
/// </summary>
public sealed class RichPasteTests
{
    private static string Html(string html) => HtmlPasteReader.ToMarkdown(html) ?? "";

    [Theory]
    [InlineData("<b>forte</b>", "**forte**")]
    [InlineData("<strong>forte</strong>", "**forte**")]
    [InlineData("<i>leve</i>", "*leve*")]
    [InlineData("<em>leve</em>", "*leve*")]
    [InlineData("<s>velho</s>", "~~velho~~")]
    [InlineData("<del>velho</del>", "~~velho~~")]
    [InlineData("<code>x = 1</code>", "`x = 1`")]
    [InlineData("a <b> forte </b> b", "a **forte** b")]
    [InlineData("<b>a</b><b>b</b>", "**ab**")]
    [InlineData("<b>um <i>dois</i></b>", "**um *dois***")]
    public void InlineFormattingBecomesMarkers(string html, string expected) => Assert.Equal(expected, Html(html));

    [Fact]
    public void GoogleDocsWrapperWithNormalWeightIsNotBold()
    {
        const string docs = "<meta charset='utf-8'><b style=\"font-weight:normal;\" id=\"docs-internal-guid-00000000-0000\">"
            + "<p dir=\"ltr\"><span style=\"font-weight:700;\">Forte</span><span style=\"font-weight:400;\"> e </span>"
            + "<span style=\"font-style:italic;\">itálico</span> e <span style=\"text-decoration:line-through;\">riscado</span></p></b>";
        Assert.Equal("**Forte** e *itálico* e ~~riscado~~", Html(docs));
    }

    [Theory]
    [InlineData("<a href=\"https://exemplo.test/a\">sítio</a>", "[sítio](https://exemplo.test/a)")]
    [InlineData("<a href=\"mailto:pessoa@exemplo.test\">correio</a>", "[correio](mailto:pessoa@exemplo.test)")]
    [InlineData("<a href=\"javascript:alert(1)\">clica</a>", "clica")]
    [InlineData("<a href=\"JaVaScRiPt:alert(1)\">clica</a>", "clica")]
    [InlineData("<a href=\"java&#x09;script:alert(1)\">clica</a>", "clica")]
    [InlineData("<a href=\"data:text/html;base64,PHNjcmlwdD4=\">clica</a>", "clica")]
    [InlineData("<a href=\"vbscript:msgbox\">clica</a>", "clica")]
    [InlineData("<a href=\"file:///C:/x\">clica</a>", "clica")]
    [InlineData("<a href=\"/relativo\">clica</a>", "clica")]
    [InlineData("<a href=\"https://exemplo.test/a(b)\">x</a>", "[x](https://exemplo.test/a%28b%29)")]
    public void OnlySafeLinksSurvive(string html, string expected) => Assert.Equal(expected, Html(html));

    [Fact]
    public void HeadingsParagraphsAndRules()
    {
        var md = Html("<h1>Um</h1><p>texto</p><hr><h4>Quatro</h4><h6><b>Seis</b></h6>");
        Assert.Equal("# Um\n\ntexto\n\n---\n\n#### Quatro\n\n###### Seis", md);
    }

    [Fact]
    public void NestedListsKeepTheirLevels()
    {
        var md = Html("<ul><li>a<ul><li>a1</li><li>a2</li></ul></li><li>b</li></ul><ol><li>um</li><li>dois<ol><li>sub</li></ol></li></ol>");
        Assert.Equal("- a\n  - a1\n  - a2\n- b\n\n1. um\n2. dois\n   1. sub", md);
    }

    [Fact]
    public void GoogleDocsListItemsWithParagraphsInside()
    {
        var md = Html("<ul><li dir=\"ltr\"><p dir=\"ltr\"><span>primeiro</span></p></li><li><p><span>segundo</span></p></li></ul>");
        Assert.Equal("- primeiro\n- segundo", md);
    }

    [Fact]
    public void WordListParagraphsBecomeLists()
    {
        const string word = "<html xmlns:o=\"urn:schemas-microsoft-com:office:office\"><body><!--StartFragment-->"
            + "<p class=MsoListParagraphCxSpFirst style='text-indent:-18.0pt;mso-list:l0 level1 lfo1'><![if !supportLists]><span style='font-family:Symbol'><span style='mso-list:Ignore'>·<span style='font:7.0pt \"Times New Roman\"'>&nbsp;&nbsp; </span></span></span><![endif]>Maçã<o:p></o:p></p>"
            + "<p class=MsoListParagraphCxSpLast style='mso-list:l0 level2 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>o<span>&nbsp; </span></span><![endif]>Pera<o:p></o:p></p>"
            + "<p class=MsoListParagraph style='mso-list:l1 level1 lfo2'><span style='mso-list:Ignore'>1.<span>&nbsp;</span></span>Primeiro</p>"
            + "<p class=MsoNormal><b>Forte</b><o:p>&nbsp;</o:p></p><!--EndFragment--></body></html>";
        Assert.Equal("- Maçã\n  - Pera\n\n1. Primeiro\n\n**Forte**", Html(word));
    }

    [Fact]
    public void QuotesAndCodeBlocks()
    {
        var md = Html("<blockquote><p>citado</p></blockquote><pre><code class=\"language-csharp\">var x = 1;\nif (a &lt; b) { }</code></pre>");
        Assert.Equal("> citado\n\n```csharp\nvar x = 1;\nif (a < b) { }\n```", md);
    }

    [Fact]
    public void CodeContainingFencesGetsALongerFence()
    {
        var md = Html("<pre>```\ncode\n```</pre>");
        Assert.Equal("````\n```\ncode\n```\n````", md);
    }

    [Fact]
    public void SimpleTablesBecomeGfmTables()
    {
        var md = Html("<table><thead><tr><th>Nome</th><th>Valor</th></tr></thead><tbody><tr><td><b>a</b></td><td>1|2</td></tr><tr><td>b</td></tr></tbody></table>");
        Assert.Equal("| Nome | Valor |\n| --- | --- |\n| **a** | 1\\|2 |\n| b |  |", md);
    }

    [Fact]
    public void ImpliedClosingTagsOfSloppyHtml()
    {
        Assert.Equal("um\n\ndois", Html("<p>um<p>dois"));
        Assert.Equal("- a\n- b", Html("<ul><li>a<li>b</ul>"));
    }

    [Fact]
    public void LineBreaksInsideAParagraphAreKept()
    {
        Assert.Equal("linha 1\nlinha 2", Html("<p>linha 1<br>linha 2</p>"));
    }

    [Fact]
    public void SourceNewlinesAreSpacesLikeInABrowser()
    {
        Assert.Equal("uma frase partida", Html("<p>uma\nfrase\r\n   partida</p>"));
    }

    [Fact]
    public void EntitiesAreDecoded()
    {
        Assert.Equal("a & b < c — «d»", Html("<p>a &amp; b &lt; c &mdash; &laquo;d&raquo;</p>").Replace("\\<", "<"));
    }

    [Fact]
    public void MarkdownLookalikesAreEscaped()
    {
        Assert.Equal("\\# não é título", Html("<p># não é título</p>"));
        Assert.Equal("1\\. não é lista", Html("<p>1. não é lista</p>"));
        Assert.Equal("a\\*b\\*c", Html("<p>a*b*c</p>"));
        Assert.Equal("\\- não é item", Html("<p>- não é item</p>"));
    }

    [Fact]
    public void WindowsHtmlFormatHeaderIsIgnored()
    {
        const string clip = "Version:0.9\r\nStartHTML:0000000105\r\nEndHTML:0000000199\r\nStartFragment:0000000141\r\nEndFragment:0000000163\r\n"
            + "<html><body>\r\n<!--StartFragment--><b>só isto</b><!--EndFragment-->\r\n</body></html>";
        Assert.Equal("**só isto**", Html(clip));
    }

    [Theory]
    [InlineData("<script>alert('x')</script>ok")]
    [InlineData("<SCRIPT type=text/javascript>alert('x')</SCRIPT >ok")]
    [InlineData("<style>body{background:url(javascript:alert(1))}</style>ok")]
    [InlineData("<iframe src=\"https://mau.test\">alert</iframe>ok")]
    [InlineData("<object data=\"x.swf\"><param name=a value=b>alert</object>ok")]
    [InlineData("<embed src=\"x.swf\">ok")]
    [InlineData("<svg onload=alert(1)><script>alert(1)</script></svg>ok")]
    [InlineData("<math><mi>alert</mi></math>ok")]
    [InlineData("<img src=x onerror=alert(1)>ok")]
    [InlineData("<form action=https://mau.test><input value=alert><button>alert</button></form>ok")]
    [InlineData("<template><b>alert</b></template>ok")]
    [InlineData("<noscript>alert</noscript>ok")]
    public void DangerousElementsDisappearWithTheirContent(string html)
    {
        var md = Html(html);
        Assert.Equal("ok", md);
    }

    [Theory]
    [InlineData("<p onclick=\"alert(1)\" style=\"x\" class=\"y\">texto</p>", "texto")]
    [InlineData("<b onmouseover=alert(1)>texto</b>", "**texto**")]
    [InlineData("<a href=\"https://exemplo.test\" onclick=\"alert(1)\">texto</a>", "[texto](https://exemplo.test)")]
    public void AttributesNeverReachTheNote(string html, string expected)
    {
        var md = Html(html);
        Assert.Equal(expected, md);
        Assert.DoesNotContain("alert", md);
        Assert.DoesNotContain("onclick", md);
    }

    [Fact]
    public void RawHtmlTextStaysEscapedText()
    {
        var md = Html("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>");
        Assert.Equal("\\<script>alert(1)\\</script>", md);
    }

    [Fact]
    public void DeepNestingDoesNotExhaustTheStack()
    {
        var html = string.Concat(Enumerable.Repeat("<div><span>", 50_000)) + "fundo" + string.Concat(Enumerable.Repeat("</span></div>", 50_000));
        Assert.Equal("fundo", Html(html));
    }

    [Fact]
    public void OversizedInputIsNotConverted()
    {
        Assert.Null(HtmlPasteReader.ToMarkdown("<b>" + new string('a', HtmlPasteReader.MaximumInputLength) + "</b>"));
    }

    [Fact]
    public void EmptyOrWhitespaceOnlyGivesNull()
    {
        Assert.Null(HtmlPasteReader.ToMarkdown(""));
        Assert.Null(HtmlPasteReader.ToMarkdown("<p>&nbsp;</p><o:p></o:p>"));
        Assert.Null(HtmlPasteReader.ToMarkdown("<script>só isto</script>"));
    }

    [Fact]
    public void RandomGarbageNeverThrows()
    {
        var random = new Random(1234);
        const string alphabet = "<>/=\"' abpliuolscript&#;:\n\t-*`[]|";
        for (var i = 0; i < 2_000; i++)
        {
            var chars = new char[random.Next(0, 200)];
            for (var k = 0; k < chars.Length; k++) chars[k] = alphabet[random.Next(alphabet.Length)];
            var md = HtmlPasteReader.ToMarkdown(new string(chars));
            if (md is not null) Assert.DoesNotContain("javascript:", md, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string Rtf(string body) =>
        RtfPasteReader.ToMarkdown("{\\rtf1\\ansi\\ansicpg1252\\deff0{\\fonttbl{\\f0\\fswiss Calibri;}{\\f1 Symbol;}}{\\colortbl;\\red0\\green0\\blue0;}"
            + "{\\*\\generator Sintético 1.0;}{\\info{\\author Pessoa Fictícia}}\\pard " + body + "}") ?? "";

    [Fact]
    public void RtfInlineFormatting()
    {
        Assert.Equal("Um **forte** e *leve* e ~~velho~~", Rtf("Um {\\b forte} e \\i leve\\i0  e {\\strike velho}\\par"));
    }

    [Fact]
    public void RtfParagraphsAndUnicode()
    {
        Assert.Equal("Ol\u00e1 \u2014 caf\u00e9\n\nseguinte", Rtf("Ol\\'e1 \\emdash  caf\\u233?\\par seguinte\\par"));
    }

    [Fact]
    public void RtfHeadingsFromOutlineLevel()
    {
        Assert.Equal("## Secção\n\ntexto", Rtf("\\pard\\outlinelevel1 {\\b Secção}\\par\\pard texto\\par"));
    }

    [Fact]
    public void RtfWordLists()
    {
        var md = Rtf("{\\listtext\\f1 \\'b7\\tab}\\ls1\\ilvl0 Maçã\\par{\\listtext\\f1 o\\tab}\\ls1\\ilvl1 Pera\\par\\pard"
            + "{\\listtext 1.\\tab}\\ls2\\ilvl0 Um\\par{\\listtext 2.\\tab}\\ls2\\ilvl0 Dois\\par\\pard fim\\par");
        Assert.Equal("- Maçã\n  - Pera\n\n1. Um\n2. Dois\n\nfim", md);
    }

    [Fact]
    public void RtfHyperlinkFieldsOnlyWithSafeSchemes()
    {
        Assert.Equal("ver [sítio](https://exemplo.test/x) agora",
            Rtf("ver {\\field{\\*\\fldinst{HYPERLINK \"https://exemplo.test/x\"}}{\\fldrslt{sítio}}} agora\\par"));
        Assert.Equal("ver sítio agora",
            Rtf("ver {\\field{\\*\\fldinst{HYPERLINK \"javascript:alert(1)\"}}{\\fldrslt{sítio}}} agora\\par"));
    }

    [Fact]
    public void RtfSkipsPicturesObjectsAndUnknownDestinations()
    {
        var md = Rtf("antes{\\pict\\pngblip 89504e470d0a1a0a}{\\object\\objemb{\\*\\objclass Package}{\\*\\objdata 0105000002000000}}{\\*\\unknown segredo}depois\\par");
        Assert.Equal("antesdepois", md);
    }

    [Fact]
    public void RtfSimpleTables()
    {
        var md = Rtf("\\trowd\\cellx1000\\cellx2000\\pard\\intbl Nome\\cell Valor\\cell\\row\\trowd\\cellx1000\\cellx2000\\pard\\intbl a\\cell 1\\cell\\row\\pard fim\\par");
        Assert.Equal("| Nome | Valor |\n| --- | --- |\n| a | 1 |\n\nfim", md);
    }

    [Fact]
    public void NotRtfGivesNull()
    {
        Assert.Null(RtfPasteReader.ToMarkdown("texto simples"));
        Assert.Null(RtfPasteReader.ToMarkdown("{\\rtf1 {\\*\\x só isto}}"));
    }

    [Fact]
    public void RtfGarbageNeverThrows()
    {
        var random = new Random(99);
        const string alphabet = "{}\\abipardu'0123456789 -*fldinstHYPERLINK\"";
        for (var i = 0; i < 2_000; i++)
        {
            var chars = new char[random.Next(0, 200)];
            for (var k = 0; k < chars.Length; k++) chars[k] = alphabet[random.Next(alphabet.Length)];
            _ = RtfPasteReader.ToMarkdown("{\\rtf1 " + new string(chars));
        }
    }

    [Fact]
    public void RtfDeepGroupsDoNotBreak()
    {
        var rtf = "{\\rtf1 " + new string('{', 100_000) + "fundo" + new string('}', 100_000) + "}";
        Assert.Null(RtfPasteReader.ToMarkdown(rtf));
    }

    [Fact]
    public void HtmlIsPreferredOverRtfAndPlainTextIsTheFallback()
    {
        Assert.Equal("**h**", RichPaste.ToMarkdown("<b>h</b>", "{\\rtf1 {\\b r}\\par}"));
        Assert.Equal("**r**", RichPaste.ToMarkdown(null, "{\\rtf1 {\\b r}\\par}"));
        Assert.Equal("**r**", RichPaste.ToMarkdown("<script>x</script>", "{\\rtf1 {\\b r}\\par}"));
        Assert.Null(RichPaste.ToMarkdown(null, null));
    }
}
