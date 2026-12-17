// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { MAX_PASTE_HTML, htmlToMarkdown, choosePaste } from "../../src/PocketVault.Web/Client/ui/markdown-paste-html.js";

// Colar com formatação: HTML da área de transferência -> Markdown, por lista de permissão. Amostras sintéticas.

test("formatação em linha: negrito, itálico, riscado, código e ligações seguras", () => {
    assert.equal(htmlToMarkdown("<p>Um <b>forte</b>, <em>leve</em>, <s>velho</s> e <code>x()</code>.</p>"), "Um **forte**, *leve*, ~~velho~~ e `x()`.");
    assert.equal(htmlToMarkdown('<p><a href="https://exemplo.test/a?b=1">site</a> e <a href="mailto:ana@exemplo.test">mail</a></p>'), "[site](https://exemplo.test/a?b=1) e [mail](mailto:ana@exemplo.test)");
    assert.equal(htmlToMarkdown("<p><strong> espaço </strong>fora</p>"), "**espaço** fora", "os espaços saem dos marcadores");
    assert.equal(htmlToMarkdown("<p><b><b>duplo</b></b></p>"), "**duplo**", "sem marcadores aninhados repetidos");
    assert.equal(htmlToMarkdown("<p><code>a`b</code></p>"), "``a`b``", "crases dentro do código");
});

test("títulos, parágrafos, quebras, citações e linhas horizontais", () => {
    assert.equal(htmlToMarkdown("<h1>Topo</h1><p>a<br>b</p><h4>Quatro</h4><blockquote><p>dito</p><p>mais</p></blockquote><hr><p>fim</p>"),
        "# Topo\na\nb\n#### Quatro\n> dito\n> mais\n\n---\n\nfim");
    assert.equal(htmlToMarkdown("<h7>x</h7><h2>  com   espaços\n e quebras </h2>"), "x\n## com espaços e quebras");
});

test("listas aninhadas, numeradas e de tarefas", () => {
    const html = "<ul><li>um<ul><li>um.um</li><li>um.dois<ol><li>a</li><li>b</li></ol></li></ul></li><li>dois</li></ul>";
    assert.equal(htmlToMarkdown(html), "- um\n  - um.um\n  - um.dois\n    1. a\n    2. b\n- dois");
    assert.equal(htmlToMarkdown('<ol start="3"><li>três</li><li>quatro</li></ol>'), "3. três\n4. quatro");
    assert.equal(htmlToMarkdown('<ul><li><input type="checkbox" checked> feito</li><li><input type="checkbox"> por fazer</li></ul>'), "- [x] feito\n- [ ] por fazer");
    assert.equal(htmlToMarkdown('<ul><li role="checkbox" aria-checked="true"><p>docs feito</p></li><li role="checkbox" aria-checked="false"><p>docs não</p></li></ul>'), "- [x] docs feito\n- [ ] docs não");
});

test("tabela simples com cabeçalho; barras nas células são escapadas", () => {
    const html = "<table><thead><tr><th>Nome</th><th>Valor</th></tr></thead><tbody><tr><td>a|b</td><td><b>1</b></td></tr><tr><td>c</td><td></td></tr></tbody></table>";
    assert.equal(htmlToMarkdown(`<p>antes</p>${html}<p>depois</p>`), "antes\n\n| Nome | Valor |\n| --- | --- |\n| a\\|b | **1** |\n| c |  |\n\ndepois");
    assert.equal(htmlToMarkdown("<table><tr><td>x</td><td>y</td></tr><tr><td>1</td></tr></table>"), "| x | y |\n| --- | --- |\n| 1 |  |", "linhas curtas são completadas");
});

test("blocos de código preservam espaços e escolhem uma cerca maior do que as crases do conteúdo", () => {
    assert.equal(htmlToMarkdown("<pre><code>if (a)\n    b();\n```</code></pre>"), "````\nif (a)\n    b();\n```\n````");
});

test("amostra sintética do Word: parágrafos MsoNormal, listas mso-list e lixo condicional", () => {
    const word = `<html xmlns:o="urn:schemas-microsoft-com:office:office"><head><meta charset="utf-8"><style><!-- p.MsoNormal {margin:0} --></style></head>
<body lang=PT><!--StartFragment--><p class=MsoNormal><b><span style='font-size:12pt'>Relatório</span></b><o:p></o:p></p>
<p class=MsoListParagraphCxSpFirst style='text-indent:-18.0pt;mso-list:l0 level1 lfo1'><![if !supportLists]><span style='font-family:Symbol;mso-list:Ignore'>·<span style='font:7.0pt "Times New Roman"'>&nbsp;&nbsp;&nbsp; </span></span><![endif]>Primeiro<o:p></o:p></p>
<p class=MsoListParagraphCxSpLast style='mso-list:l0 level2 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>o<span>&nbsp;&nbsp; </span></span><![endif]>Sub<o:p></o:p></p>
<p class=MsoListParagraph style='mso-list:l1 level1 lfo2'><![if !supportLists]><span style='mso-list:Ignore'>1.<span>&nbsp; </span></span><![endif]>Numerado<o:p></o:p></p>
<p class=MsoNormal><span style='font-style:italic'>itálico</span> e <span style='text-decoration:line-through'>riscado</span>&nbsp;fim</p>
<!--[if gte mso 9]><xml><o:OfficeDocumentSettings></o:OfficeDocumentSettings></xml><![endif]--><!--EndFragment--></body></html>`;
    assert.equal(htmlToMarkdown(word), "**Relatório**\n- Primeiro\n  - Sub\n1. Numerado\n*itálico* e ~~riscado~~ fim");
});

test("amostra sintética do Google Docs: invólucro <b font-weight:normal> e spans com estilo", () => {
    const docs = `<meta charset="utf-8"><b style="font-weight:normal;" id="docs-internal-guid-00000000-7fff"><p dir="ltr"><span style="font-weight:700;">Forte</span><span style="font-weight:400;"> normal </span><span style="font-style:italic;font-weight:400;">it</span></p><h2 dir="ltr"><span>Secção</span></h2><ul><li dir="ltr" aria-level="1"><p dir="ltr"><span>item</span></p></li></ul></b><br class="Apple-interchange-newline">`;
    assert.equal(htmlToMarkdown(docs), "**Forte** normal *it*\n## Secção\n- item");
});

test("amostra sintética de página web: imagens descartadas, entidades decodificadas", () => {
    const page = `<div class="artigo"><h3>Notícia &amp; mais</h3><p>Preço: 5&nbsp;&euro; &mdash; &quot;ok&quot; &#233; &#x1F642;</p><img src="https://rastreio.test/p.gif" alt="pixel"><figure><img src="x.png"><figcaption>Legenda</figcaption></figure></div>`;
    assert.equal(htmlToMarkdown(page), "### Notícia & mais\nPreço: 5 € — \"ok\" é 🙂\nLegenda");
});

test("HOSTIL: scripts, estilos, iframes, objetos, SVG, MathML e templates são descartados com o conteúdo", () => {
    const hostile = `<p>a</p><script>alert(1)</script><style>p{x:url(javascript:alert(1))}</style><iframe src="https://mal.test">x</iframe>
<object data="x.swf"><param name=a value=b>ob</object><embed src="x"><svg><a href="javascript:alert(1)"><text>s</text></a><script>alert(2)</script></svg>
<math><mi>m</mi></math><template><p>t</p></template><noscript>ns</noscript><textarea>ta</textarea><select><option>op</option></select><p>b</p>`;
    const out = htmlToMarkdown(hostile);
    assert.equal(out, "a\nb");
    assert.equal(htmlToMarkdown('<div><script>var s = "</div><b>escapou</b>";</script></div><p>ok</p>'), "ok", "o conteúdo de um script nunca é lido como etiquetas");
    assert.equal(htmlToMarkdown('<style>a{}</p><h1>fora</h1></style><p>ok</p>'), "ok");
});

test("HOSTIL: atributos de evento ignorados e só http, https e mailto dão ligações", () => {
    const urls = ["javascript:alert(1)", "JaVaScRiPt:alert(1)", " javascript:alert(1)", "jav&#x61;script:alert(1)", "java\tscript:alert(1)", "data:text/html,<script>alert(1)</script>",
        "vbscript:msgbox(1)", "file:///c:/x", "//mal.test/x", "/relativo", "https://user:pw@mal.test/", "&#106;avascript:alert(1)", "https://ok.test/a b"];
    for (const url of urls) {
        const out = htmlToMarkdown(`<p><a href="${url}" onclick="alert(1)" onmouseover=alert(1)>clique</a></p>`);
        assert.equal(out, "clique", `não devia ser ligação: ${url}`);
    }
    assert.equal(htmlToMarkdown('<p onclick="alert(1)" style="background:url(javascript:alert(1))">texto</p>'), "texto");
    assert.equal(htmlToMarkdown('<a href="https://ok.test/">[x](javascript:alert(1))</a>'), "[[x](javascript:alert(1))](https://ok.test/)", "texto literal não ganha ligação ativa (o modelo recusa-a)");
});

test("HOSTIL: texto com aspeto de HTML fica texto; nunca há marcação na saída que venha de etiquetas", () => {
    assert.equal(htmlToMarkdown("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>"), "<script>alert(1)</script>", "entidade é texto, não etiqueta");
    assert.equal(htmlToMarkdown("<p>a<!-- <script>alert(1)</script> -->b</p>"), "ab");
    assert.equal(htmlToMarkdown("<p>a<![CDATA[<b>x</b>]]>b</p>"), "ab");
    assert.equal(htmlToMarkdown("<p>sem fecho <b>forte <i>e"), "sem fecho **forte *e***");
    assert.equal(htmlToMarkdown("<p>x</b></i></table></li>y"), "xy");
    assert.equal(htmlToMarkdown("<<p>>a<</p>"), "<\n>a<");
});

test("HOSTIL: profundidade e tamanho limitados; entrada enorme cai para texto simples", () => {
    const deep = "<div>".repeat(5000) + "fundo" + "</div>".repeat(5000);
    assert.equal(htmlToMarkdown(deep), "fundo");
    const nested = "<ul><li>".repeat(300) + "x" + "</li></ul>".repeat(300);
    assert.ok(htmlToMarkdown(nested).split("\n").every(line => line.length < 200), "a indentação das listas é limitada");
    assert.equal(htmlToMarkdown("<p>" + "a".repeat(MAX_PASTE_HTML) + "</p>"), null);
    assert.equal(htmlToMarkdown(""), null);
    assert.equal(htmlToMarkdown("<p>   </p><br>"), null);
});

test("choosePaste: texto simples por omissão, HTML quando traz formatação reconhecida, nunca em código", () => {
    assert.deepEqual(choosePaste({ html: "<p><b>x</b></p>", plain: "x" }), { text: "**x**", rich: true });
    assert.deepEqual(choosePaste({ html: '<div style="white-space: pre;"><span style="color:#f00">let a = 1;</span></div>', plain: "let a = 1;" }), { text: "let a = 1;", rich: false }, "HTML sem formatação útil (editor de código) usa o texto simples");
    assert.deepEqual(choosePaste({ html: "<p><b>x</b></p>", plain: "x", plainOnly: true }), { text: "x", rich: false });
    assert.deepEqual(choosePaste({ html: "<p><b>x</b></p>", plain: "x", inCode: true }), { text: "x", rich: false });
    assert.deepEqual(choosePaste({ html: "", plain: "só" }), { text: "só", rich: false });
    assert.deepEqual(choosePaste({ html: "<script>x</script>", plain: "" }), { text: "", rich: false });
});

test("o módulo não usa DOM, innerHTML, DOMParser nem rede", async () => {
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/ui/markdown-paste-html.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|DOMParser|createContextualFragment|document\.|fetch\(|XMLHttpRequest|eval\(|new Function/);
});
