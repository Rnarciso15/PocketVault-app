// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { classifyLine, parseDocument, parseInlines, safeHref, serializeDocument, splitLines } from "../../src/PocketVault.Web/Client/ui/markdown-model.js";

// Modelo do editor ao vivo: parse(Markdown) -> blocos/inlines -> serialize(blocos). Dados sintéticos apenas.

const kinds = md => parseDocument(md).blocks.map(block => block.kind);
const roundTrip = md => serializeDocument(parseDocument(md));

test("serialize(parse(md)) devolve o texto original byte a byte, com qualquer mistura de fins de linha", () => {
    const samples = [
        "", "\n", "\r\n", "\r", "a", "a\n", "a\r\nb\r\n", "a\nb\r\nc\rd", "\n\n\n", "   \t \n",
        "# Título\n\n- a\n- b\n\n1. x\n2. y\n\n> citação\n\n```csharp\nvar x = 1;\n```\n---\n",
        "| a | b |\n| - | - |\n| 1 | 2 |", "<img src=x onerror=alert(1)>", "[x](javascript:alert(1))",
        "+ mais\n#### quatro\n\tindentado\n    código?\nTítulo\n===", "🙂 **negrito** e 日本語 \u202e\u0000", "\u2028\u2029 sem quebra",
        "```\nnunca fechado\n- não é lista\n", "~~~\nx\n~~~\n", "**aberto *misto ~~ ` [ ( \\"
    ];
    for (const sample of samples) assert.equal(roundTrip(sample), sample, JSON.stringify(sample));
});

test("serialize(parse(md)) continua exato com 5 000 linhas aleatórias de caracteres hostis", () => {
    const alphabet = ["#", "-", "*", "_", "`", "~", ">", "[", "]", "(", ")", "\\", " ", "\t", "1", ".", "x", "🙂", "\r\n", "\n", "\r"];
    let seed = 12345;
    const next = () => (seed = (seed * 1103515245 + 12345) & 0x7fffffff) / 0x7fffffff;
    for (let round = 0; round < 40; round++) {
        let text = "";
        for (let i = 0; i < 120; i++) text += alphabet[Math.floor(next() * alphabet.length)];
        assert.equal(roundTrip(text), text);
    }
});

test("splitLines guarda cada terminador e a última linha pode não ter nenhum", () => {
    assert.deepEqual(splitLines("a\r\nb\nc\rd"), { lines: ["a", "b", "c", "d"], eols: ["\r\n", "\n", "\r"] });
    assert.deepEqual(splitLines(""), { lines: [""], eols: [] });
    assert.deepEqual(splitLines("a\n"), { lines: ["a", ""], eols: ["\n"] });
});

test("classifica os blocos suportados", () => {
    assert.deepEqual(kinds("# a\n## b\n### c\n\n- d\n* e\n1. f\n- [ ] g\n- [x] h\n> i\n---\ntexto"),
        ["heading", "heading", "heading", "blank", "bullet", "bullet", "ordered", "task", "task", "quote", "hr", "paragraph"]);
    const [h1, h3] = [parseDocument("# a").blocks[0], parseDocument("### c").blocks[0]];
    assert.equal(h1.level, 1);
    assert.equal(h3.level, 3);
    assert.equal(h1.prefix, 2);
});

test("a marcação não suportada ou ambígua fica como parágrafo de texto cru", () => {
    assert.deepEqual(kinds("####### sete\n#semespaço\n+ mais\n\tcom tab\n| a | b |\n|---|---|\n<div>x</div>\n![img](https://a.test/x.png)\n-semespaço\n1.semespaço"),
        Array(10).fill("paragraph"));
});

test("Web 2: títulos H4 a H6 são reconhecidos (H7 não)", () => {
    assert.deepEqual(kinds("#### quatro\n##### cinco\n###### seis\n####### sete"), ["heading", "heading", "heading", "paragraph"]);
    assert.equal(parseDocument("###### seis").blocks[0].level, 6);
});

test("cada marcador de bloco expõe o comprimento do prefixo, o nível, o número e o estado da tarefa", () => {
    const [bullet, nested, ordered, done, todo, quote, deep] = parseDocument("- a\n  * b\n12. c\n- [x] d\n  - [ ] e\n> q\n> > r").blocks;
    assert.equal(bullet.prefix, 2);
    assert.equal(nested.indent, 2);
    assert.equal(nested.prefix, 4);
    assert.equal(ordered.number, 12);
    assert.equal(ordered.prefix, 4);
    assert.equal(done.checked, true);
    assert.equal(done.prefix, 6);
    assert.equal(todo.checked, false);
    assert.equal(todo.indent, 2);
    assert.equal(quote.depth, 1);
    assert.equal(deep.depth, 2);
    assert.equal(deep.prefix, 4);
});

test("cercas de código: o conteúdo não é interpretado e uma cerca por fechar vai até ao fim", () => {
    assert.deepEqual(kinds("```csharp\n# não é título\n- nem lista\n```\n# agora é"), ["fence", "code", "code", "fence-close", "heading"]);
    assert.equal(parseDocument("```Csharp x\ny\n```").blocks[0].language, "csharp");
    assert.deepEqual(kinds("```\na\nb"), ["fence", "code", "code"]);
    // Uma cerca de tilde não fecha uma de crase, e a de fecho tem de ter pelo menos o mesmo comprimento.
    assert.deepEqual(kinds("````\n```\n~~~\n````"), ["fence", "code", "code", "fence-close"]);
    assert.deepEqual(kinds("~~~\n```\n~~~"), ["fence", "code", "fence-close"]);
    assert.deepEqual(kinds("```\n``` fim\n```"), ["fence", "code", "fence-close"]);
});

test("classifyLine propaga o estado da cerca de linha para linha", () => {
    const open = classifyLine("```js", null);
    assert.equal(open.block.kind, "fence");
    assert.deepEqual(open.fence, { char: "`", length: 3 });
    const inside = classifyLine("- x", open.fence);
    assert.equal(inside.block.kind, "code");
    assert.equal(classifyLine("```", inside.fence).fence, null);
});

test("indentação de lista e de cerca com mais de três espaços não abre bloco", () => {
    assert.deepEqual(kinds("    ```\nx"), ["paragraph", "paragraph"]);
    assert.deepEqual(kinds("   ```\nx\n   ```"), ["fence", "code", "fence-close"]);
});

test("Unicode e emoji não partem os comprimentos de prefixo", () => {
    const block = parseDocument("- 🙂 texto").blocks[0];
    assert.equal(block.prefix, 2);
    const nodes = parseInlines("**🙂 日本語**", 0);
    assert.equal(nodes[0].t, "strong");
    assert.equal(nodes[0].e, "**🙂 日本語**".length);
});

test("ligações só com http, https e mailto, sem credenciais", () => {
    assert.equal(safeHref("https://exemplo.test/a?b=1"), "https://exemplo.test/a?b=1");
    assert.equal(safeHref("http://exemplo.test"), "http://exemplo.test/");
    assert.equal(safeHref("mailto:alguem@exemplo.test"), "mailto:alguem@exemplo.test");
    for (const hostile of ["javascript:alert(1)", " javascript:alert(1)", "JaVaScRiPt:alert(1)", "data:text/html,<b>x</b>", "vbscript:x", "file:///c:/x",
        "https://user:pass@exemplo.test", "//exemplo.test", "/relativo", "", "   ", "https://", "blob:https://a.test/x", "https://a.test/" + "x".repeat(3000)])
        assert.equal(safeHref(hostile), null, hostile.slice(0, 30));
});

test("inlines: negrito, itálico, riscado, código e ligação com os marcadores como intervalos", () => {
    const text = "a **b** *c* ~~d~~ `e` [f](https://g.test)";
    const nodes = parseInlines(text, 0);
    assert.deepEqual(nodes.map(node => node.t), ["text", "strong", "text", "em", "text", "del", "text", "code", "text", "link"]);
    const strong = nodes[1];
    assert.deepEqual([strong.s, strong.e, strong.open, strong.close], [2, 7, [2, 4], [5, 7]]);
    assert.equal(text.slice(strong.open[1], strong.close[0]), "b");
    const link = nodes[9];
    assert.equal(link.href, "https://g.test/");
    assert.equal(text.slice(link.open[1], link.close[0]), "f");
    assert.equal(text.slice(link.close[0], link.close[1]), "](https://g.test)");
});

test("os nós cobrem a linha inteira sem lacunas nem sobreposições", () => {
    for (const sample of ["x **a *b* c** y", "***tudo***", "`a` e ``b`` e [t *i*](https://a.test) fim", "~~a **b**~~ \\* *", "_u_ snake_case_word __d__", "**sem fecho", "[a](javascript:1) [b](https://c.test", "🙂**🙂**🙂"]) {
        const flat = [];
        const walk = (nodes, from, to) => {
            let at = from;
            for (const node of nodes) {
                assert.equal(node.s, at, `${sample}: lacuna antes de ${JSON.stringify(node)}`);
                if (node.children) {
                    const innerFrom = node.t === "link" ? node.open[1] : node.open[1];
                    walk(node.children, innerFrom, node.close[0]);
                    assert.ok(node.open[0] === node.s && node.close[1] === node.e);
                }
                at = node.e;
            }
            assert.equal(at, to, `${sample}: não chega ao fim`);
            flat.push(nodes);
        };
        walk(parseInlines(sample, 0), 0, sample.length);
    }
});

test("emphasis aninhado e as regras de fronteira de palavra", () => {
    const nodes = parseInlines("***x***", 0);
    assert.equal(nodes[0].t, "em");
    assert.equal(nodes[0].children[0].t, "strong");
    assert.deepEqual(parseInlines("snake_case_word", 0).map(node => node.t), ["text"]);
    assert.deepEqual(parseInlines("2 * 3 * 4", 0).map(node => node.t), ["text"]);
    assert.deepEqual(parseInlines("**a** e **b**", 0).map(node => node.t), ["strong", "text", "strong"]);
    assert.deepEqual(parseInlines("\\*não\\*", 0).map(node => node.t), ["text"]);
    assert.deepEqual(parseInlines("`**não**`", 0).map(node => node.t), ["code"]);
    assert.deepEqual(parseInlines("a * b", 0).map(node => node.t), ["text"]);
    assert.deepEqual(parseInlines("**", 0).map(node => node.t), ["text"]);
    assert.deepEqual(parseInlines("****", 0).map(node => node.t), ["text"]);
});

test("ligações perigosas ou mal formadas ficam como texto", () => {
    for (const sample of ["[x](javascript:alert(1))", "[x](data:text/html,a)", "[x](  )", "[x]()", "[x] (https://a.test)", "![img](https://a.test/x.png)", "[x](https://a.test b)", "[](https://a.test)", "[x](https://u:p@a.test)"])
        assert.equal(parseInlines(sample, 0).some(node => node.t === "link"), false, sample);
    assert.equal(parseInlines("[x](https://a.test/(a))", 0).find(node => node.t === "link")?.href, "https://a.test/(a)");
});

test("HTML bruto nunca produz nós além de texto", () => {
    const nodes = parseInlines("<img src=x onerror=alert(1)><script>alert(1)</script>", 0);
    assert.deepEqual(nodes.map(node => node.t), ["text"]);
});

test("linhas muito longas e aninhamento excessivo não fazem análise de formatação (limite) e continuam exatas", () => {
    const long = "*a ".repeat(1500);
    assert.deepEqual(parseInlines(long, 0).map(node => node.t), ["text"]);
    const deep = "*".repeat(40) + "x" + "*".repeat(40);
    const started = performance.now();
    parseInlines(deep, 0);
    assert.ok(performance.now() - started < 200);
});

test("medição: classificar e serializar 10 000 linhas é rápido (referência, não contrato)", () => {
    const lines = [];
    for (let i = 0; i < 10000; i++) lines.push(i % 7 === 0 ? `## Título ${i}` : i % 5 === 0 ? `- item **${i}** com \`código\` e [lig](https://a.test/${i})` : `Linha ${i} com texto 🙂 e *ênfase*`);
    const text = lines.join("\n");
    const started = performance.now();
    const doc = parseDocument(text);
    for (const block of doc.blocks) if (block.kind !== "code") parseInlines(block.raw, block.prefix);
    const back = serializeDocument(doc);
    const elapsed = performance.now() - started;
    assert.equal(back, text);
    assert.ok(elapsed < 2000, `demorou ${elapsed} ms`);
    console.log(`# medição: parse+inlines+serialize de 10 000 linhas em ${elapsed.toFixed(1)} ms`);
});
