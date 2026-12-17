// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { MAX_LIVE_LINES, createLiveView, isLiveEditingSupported } from "../../src/PocketVault.Web/Client/ui/markdown-live-view.js";
import { FakeDocument, textNodes } from "./helpers/fake-dom.js";

// O editor ao vivo sobre um DOM simulado. O que só um browser real mostra (caret, IME verdadeiro, layout) NÃO é coberto aqui.

function setup(markdown = "", options = {}) {
    const doc = new FakeDocument();
    const root = doc.createElement("div");
    let clock = 0;
    const events = { changes: [], rejects: 0, announcements: [], failures: [] };
    const view = createLiveView({
        root, now: () => clock, onChange: value => events.changes.push(value), onReject: () => { events.rejects++; },
        onAnnounce: message => events.announcements.push(message), onFailure: error => events.failures.push(error), ...options
    });
    assert.equal(view.setValue(markdown), true);
    const input = (inputType, extra = {}) => root.dispatch("beforeinput", { inputType, isComposing: false, getTargetRanges: () => [], ...extra });
    const type = data => input("insertText", { data });
    return { doc, root, view, events, input, type, tick: ms => { clock += ms; }, lines: () => root.childNodes, text: () => root.childNodes.map(line => line.textContent) };
}
const select = (ctx, start, end = start) => ctx.view.setSelection(start, end);
const caretOf = ctx => { const state = ctx.view.getState(); return [state.selectionStart, state.selectionEnd]; };
const has = (node, name) => (node.className ?? "").split(" ").includes(name);
const elementsOf = line => line.all().filter(node => node.nodeType === 1);

test("o texto de cada linha do DOM é exatamente o Markdown da linha, com os marcadores presentes e marcados", () => {
    const markdown = "# Título\n\n- **negrito** e *itálico*\n1. um\n- [x] feito\n> citação ~~riscada~~ `código`\n---\n```js\nlet x = 1;\n```\n[lig](https://a.test)";
    const { view, text, lines } = setup(markdown);
    assert.deepEqual(text(), markdown.split("\n"));
    assert.equal(view.getMarkdown(), markdown);
    const markers = lines().flatMap(elementsOf).filter(node => has(node, "pv-md-m"));
    assert.ok(markers.length >= 14, `só ${markers.length} marcadores`);
    assert.ok(has(lines()[0], "pv-md-heading"));
    assert.ok(has(lines()[0], "pv-md-h1"));
    assert.ok(has(lines()[7], "pv-md-fence"));
    assert.ok(has(lines()[8], "pv-md-code"));
});

test("a indentação de listas e a profundidade da citação são classes, nunca estilos em linha (CSP)", async () => {
    const { lines } = setup("- a\n  - b\n      - c\n> > d");
    assert.ok(has(lines()[1], "pv-md-in1"));
    assert.ok(has(lines()[2], "pv-md-in2"));
    assert.ok(has(lines()[3], "pv-md-q2"));
    for (const line of lines()) for (const node of [line, ...line.all()]) if (node.nodeType === 1) assert.equal(node.hasAttribute("style"), false);
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/ui/markdown-live-view.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|document\.write|eval\(|new Function|\.style\b|setAttribute\(["']style/);
    assert.doesNotMatch(source, /createContextualFragment|DOMParser|execCommand/);
});

test("conteúdo hostil nunca cria elementos ativos nem ligações; só texto, spans e quebras", () => {
    const hostile = "<img src=x onerror=alert(1)>\n<script>alert(1)</script>\n[x](javascript:alert(1)) [y](data:text/html,a) ![z](https://a.test/p.png)\n<a href=\"javascript:1\">k</a>";
    const { lines, view } = setup(hostile);
    const nodes = lines().flatMap(line => [line, ...line.all()]).filter(node => node.nodeType === 1);
    assert.deepEqual([...new Set(nodes.map(node => node.tagName))].filter(tag => !["DIV", "SPAN", "BR"].includes(tag)), []);
    assert.equal(nodes.some(node => node.hasAttribute("href") || node.hasAttribute("src") || node.hasAttribute("onerror") || node.hasAttribute("data-href")), false);
    assert.equal(view.getMarkdown(), hostile);
});

test("ligações seguras guardam o href num atributo de dados e abrem só com Ctrl/Cmd+clique, sem opener", () => {
    const ctx = setup("[site](https://a.test/x) e [mail](mailto:a@b.test) e [má](javascript:1)");
    const spans = elementsOf(ctx.lines()[0]).filter(node => node.hasAttribute("data-href"));
    assert.deepEqual(spans.map(node => node.getAttribute("data-href")), ["https://a.test/x", "mailto:a@b.test"]);
    ctx.root.dispatch("click", { target: spans[0], ctrlKey: false });
    assert.equal(ctx.doc.opened.length, 0, "clique simples só põe o cursor");
    ctx.root.dispatch("click", { target: spans[0], ctrlKey: true });
    assert.deepEqual(ctx.doc.opened, [["https://a.test/x", "_blank", "noopener,noreferrer"]]);
});

test("a seleção do DOM mapeia para posições do texto e de volta, com Unicode e emoji", () => {
    const ctx = setup("🙂 **olá** mundo\n日本語");
    for (const offset of [0, 2, 3, 5, 9, 11, 16, 17, 20]) {
        select(ctx, offset);
        assert.deepEqual(caretOf(ctx), [offset, offset], `posição ${offset}`);
    }
    select(ctx, 3, 18);
    assert.deepEqual(caretOf(ctx), [3, 18]);
});

test("escrever um carácter altera só a linha tocada: as outras linhas mantêm o mesmo nó do DOM", () => {
    const ctx = setup("um\ndois\ntrês");
    const before = [...ctx.lines()];
    select(ctx, 5);
    const event = ctx.type("X");
    assert.equal(event.defaultPrevented, true, "o DOM é do editor, não do browser");
    assert.deepEqual(ctx.text(), ["um", "doXis", "três"]);
    assert.strictEqual(ctx.lines()[0], before[0]);
    assert.strictEqual(ctx.lines()[2], before[2]);
    assert.strictEqual(ctx.lines()[1], before[1], "texto simples: só o texto do nó muda (sem substituir nós, que custa layout)");
    assert.deepEqual(caretOf(ctx), [6, 6]);
    assert.equal(ctx.events.changes.at(-1), "um\ndoXis\ntrês");
    const created = ctx.doc.created;
    ctx.type("*"); ctx.type("a"); ctx.type("*");
    assert.ok(ctx.doc.created > created, "ao fechar o marcador a linha é reconstruída com a formatação");
    assert.ok(ctx.lines()[1].all().some(node => has(node, "pv-md-em")));
    assert.strictEqual(ctx.lines()[0], before[0]);
});

test("a atualização no próprio nó também serve títulos, listas e código, e recusa o que muda a estrutura", () => {
    const ctx = setup("# Título\n- item\n```\ncódigo\n```\nlinha");
    const nodes = [...ctx.lines()];
    select(ctx, 8); ctx.type("!");
    select(ctx, 16); ctx.type("!");
    select(ctx, 28); ctx.type("!");
    assert.deepEqual(ctx.text(), ["# Título!", "- item!", "```", "código!", "```", "linha"]);
    assert.deepEqual([0, 1, 3].map(index => ctx.lines()[index] === nodes[index]), [true, true, true]);
    select(ctx, 9);
    ctx.type(" "); ctx.type("*");
    assert.equal(ctx.view.getMarkdown(), "# Título! *\n- item!\n```\ncódigo!\n```\nlinha");
});

test("escrever numa nota de 10 000 linhas reconstrói uma linha só (medição de elementos criados)", () => {
    const markdown = Array.from({ length: 10000 }, (_, index) => (index % 4 === 0 ? `- item **${index}**` : `linha ${index}`)).join("\n");
    const ctx = setup(markdown);
    select(ctx, 20);
    const created = ctx.doc.created;
    const started = performance.now();
    ctx.type("x");
    const elapsed = performance.now() - started;
    assert.ok(ctx.doc.created - created <= 8, `criou ${ctx.doc.created - created} elementos`);
    assert.equal(ctx.lines().length, 10000);
    console.log(`# medição: uma tecla numa nota de 10 000 linhas (modelo + DOM simulado) em ${elapsed.toFixed(2)} ms`);
});

test("«# » transforma a linha em título assim que o espaço é escrito, sem reescrever o texto", () => {
    const ctx = setup("");
    ctx.type("#");
    assert.equal(has(ctx.lines()[0], "pv-md-heading"), false);
    ctx.type(" ");
    assert.equal(has(ctx.lines()[0], "pv-md-heading"), true);
    ctx.type("T");
    assert.equal(ctx.view.getMarkdown(), "# T");
});

test("«[] » vira tarefa e a caixa é clicável sem tirar o cursor", () => {
    const ctx = setup("");
    ctx.type("["); ctx.type("]"); ctx.type(" ");
    assert.equal(ctx.view.getMarkdown(), "- [ ] ");
    ctx.type("a");
    const box = ctx.lines()[0].all().find(node => has(node, "pv-md-box"));
    assert.ok(box);
    assert.equal(box.getAttribute("contenteditable"), "false");
    assert.equal(box.getAttribute("role"), "checkbox");
    assert.equal(box.getAttribute("aria-checked"), "false");
    assert.equal(box.dispatch("mousedown").defaultPrevented, true, "mousedown não desloca o cursor nem mostra os marcadores antes do clique");
    ctx.root.dispatch("click", { target: box });
    assert.equal(ctx.view.getMarkdown(), "- [x] a");
    assert.equal(ctx.events.announcements.at(-1), "Tarefa concluída");
    ctx.root.dispatch("click", { target: ctx.lines()[0].all().find(node => has(node, "pv-md-box")) });
    assert.equal(ctx.view.getMarkdown(), "- [ ] a");
    assert.equal(ctx.events.announcements.at(-1), "Tarefa por concluir");
});

test("Enter continua a lista e numera; num item vazio termina a lista", () => {
    const ctx = setup("1. um");
    select(ctx, 5);
    ctx.input("insertParagraph");
    assert.equal(ctx.view.getMarkdown(), "1. um\n2. ");
    assert.deepEqual(caretOf(ctx), [9, 9]);
    ctx.input("insertParagraph");
    assert.equal(ctx.view.getMarkdown(), "1. um\n");
    ctx.input("insertLineBreak");
    assert.equal(ctx.view.getMarkdown(), "1. um\n\n");
});

test("em contenteditable plaintext-only o Enter chega como insertLineBreak: continua a lista; Shift+Enter é só uma quebra", () => {
    // Regressão encontrada no Chromium real: sem este caso o Enter não continuava listas.
    const ctx = setup("- um");
    select(ctx, 4);
    ctx.root.dispatch("keydown", { key: "Enter", shiftKey: false });
    ctx.input("insertLineBreak");
    assert.equal(ctx.view.getMarkdown(), "- um\n- ");
    ctx.view.applyState({ value: "- um", selectionStart: 4, selectionEnd: 4 }, "other");
    ctx.root.dispatch("keydown", { key: "Enter", shiftKey: true });
    ctx.input("insertLineBreak");
    assert.equal(ctx.view.getMarkdown(), "- um\n");
});

test("Enter numa cerca de abertura cria o bloco e as linhas seguintes passam a código", () => {
    const ctx = setup("```js");
    select(ctx, 5);
    ctx.input("insertParagraph");
    assert.equal(ctx.view.getMarkdown(), "```js\n\n```");
    assert.ok(has(ctx.lines()[1], "pv-md-code"));
    assert.ok(has(ctx.lines()[2], "pv-md-fence-close"));
});

test("abrir uma cerca reclassifica as linhas seguintes e desfazer volta a classificá-las, sem tocar nas anteriores", () => {
    const ctx = setup("x\n- a\n- b");
    assert.ok(has(ctx.lines()[2], "pv-md-bullet"));
    const untouched = ctx.lines()[0];
    select(ctx, 2);
    for (let index = 0; index < 3; index++) ctx.type("`");
    assert.ok(has(ctx.lines()[1], "pv-md-fence"));
    assert.ok(has(ctx.lines()[2], "pv-md-code"), "o que vem depois de uma cerca aberta é código");
    assert.strictEqual(ctx.lines()[0], untouched, "linhas antes da alteração não são tocadas");
    ctx.view.undo();
    assert.ok(has(ctx.lines()[1], "pv-md-bullet"));
    assert.ok(has(ctx.lines()[2], "pv-md-bullet"));
});

test("Backspace usa o intervalo-alvo do browser e junta linhas quando apaga a quebra", () => {
    const ctx = setup("um\ndois");
    select(ctx, 3);
    ctx.input("deleteContentBackward", { getTargetRanges: () => [{ startContainer: textNodes(ctx.lines()[0])[0], startOffset: 2, endContainer: textNodes(ctx.lines()[1])[0], endOffset: 0 }] });
    assert.equal(ctx.view.getMarkdown(), "umdois");
    assert.equal(ctx.lines().length, 1);
});

test("Backspace sem intervalo-alvo apaga o carácter anterior inteiro (par substituto incluído)", () => {
    const ctx = setup("a🙂b");
    select(ctx, 3);
    ctx.input("deleteContentBackward");
    assert.equal(ctx.view.getMarkdown(), "ab");
    select(ctx, 1);
    ctx.input("deleteContentForward");
    assert.equal(ctx.view.getMarkdown(), "a");
});

test("Backspace logo depois do marcador de lista remove o marcador inteiro", () => {
    const ctx = setup("- texto");
    select(ctx, 2);
    ctx.input("deleteContentBackward");
    assert.equal(ctx.view.getMarkdown(), "texto");
});

test("escrever sobre uma seleção em várias linhas substitui-a e junta as linhas", () => {
    const ctx = setup("um\ndois\ntrês");
    select(ctx, 1, 9);
    ctx.type("X");
    assert.equal(ctx.view.getMarkdown(), "uXrês");
    assert.equal(ctx.lines().length, 1);
});

test("fins de linha CRLF, CR e LF misturados sobrevivem a edições noutras linhas", () => {
    const original = "a\r\nb\nc\rd";
    const ctx = setup(original);
    assert.equal(ctx.view.getMarkdown(), original);
    select(ctx, 3);
    ctx.type("X");
    assert.equal(ctx.view.getMarkdown(), "a\r\nbX\nc\rd");
    select(ctx, 6);
    ctx.input("insertParagraph");
    assert.equal(ctx.view.getMarkdown(), "a\r\nbX\nc\r\r\nd", "a linha nova usa o terminador dominante; as outras mantêm o seu");
});

test("desfazer e refazer: escrita contínua agrupa-se e os comandos são um passo cada", () => {
    const ctx = setup("");
    for (const char of "olá") { ctx.type(char); ctx.tick(100); }
    assert.equal(ctx.view.getMarkdown(), "olá");
    assert.equal(ctx.view.undo(), true);
    assert.equal(ctx.view.getMarkdown(), "");
    assert.equal(ctx.view.redo(), true);
    assert.equal(ctx.view.getMarkdown(), "olá");
    ctx.view.applyState({ value: "**olá**", selectionStart: 7, selectionEnd: 7 }, "other");
    assert.equal(ctx.view.undo(), true);
    assert.equal(ctx.view.getMarkdown(), "olá");
    assert.equal(ctx.view.canRedo(), true);
});

test("historyUndo/historyRedo do browser usam a pilha própria e o undo nativo é cancelado", () => {
    const ctx = setup("a");
    select(ctx, 1);
    ctx.type("b");
    const undo = ctx.input("historyUndo");
    assert.equal(undo.defaultPrevented, true);
    assert.equal(ctx.view.getMarkdown(), "a");
    ctx.input("historyRedo");
    assert.equal(ctx.view.getMarkdown(), "ab");
});

test("composição (IME): o DOM da linha não é tocado durante a composição e no fim vira um só passo", () => {
    const ctx = setup("ola");
    select(ctx, 3);
    ctx.root.dispatch("compositionstart");
    const line = ctx.lines()[0];
    const typed = ctx.input("insertCompositionText", { data: "ã", isComposing: true });
    assert.equal(typed.defaultPrevented, false, "a composição é do browser");
    textNodes(line)[0].data = "olaã";
    ctx.root.dispatch("input", { isComposing: true });
    assert.strictEqual(ctx.lines()[0], line, "sem re-renderizar durante a composição");
    assert.equal(ctx.events.changes.length, 0, "nada é notificado a meio da composição");
    ctx.root.dispatch("compositionend");
    assert.equal(ctx.view.getMarkdown(), "olaã");
    assert.equal(ctx.events.changes.length, 1);
    assert.equal(ctx.view.undo(), true);
    assert.equal(ctx.view.getMarkdown(), "ola");
});

test("um input que não interceptámos (corretor, extensão) ressincroniza o modelo a partir do DOM sem perder texto", () => {
    const ctx = setup("um\ndois");
    textNodes(ctx.lines()[1])[0].data = "dois!";
    ctx.root.dispatch("input", { isComposing: false });
    assert.equal(ctx.view.getMarkdown(), "um\ndois!");
    const stray = ctx.doc.createElement("div");
    stray.append("novo");
    ctx.root.append(stray);
    ctx.root.dispatch("input", { isComposing: false });
    assert.equal(ctx.view.getMarkdown(), "um\ndois!\nnovo");
    assert.equal(ctx.lines().length, 3);
});

test("colar: um URL sobre seleção cria a ligação (antes de qualquer HTML); só HTML hostil não insere nada", () => {
    const ctx = setup("ver a página");
    select(ctx, 4, 12);
    const clipboardData = { getData: type => (type === "text/plain" ? "https://exemplo.test" : "<b onclick=alert(1)>x</b>") };
    const event = ctx.root.dispatch("paste", { clipboardData });
    assert.equal(event.defaultPrevented, true);
    assert.equal(ctx.view.getMarkdown(), "ver [a página](https://exemplo.test)");
    ctx.view.setSelection(0, 0);
    ctx.root.dispatch("paste", { clipboardData: { getData: type => (type === "text/plain" ? "" : "<img src=x onerror=alert(1)><script>alert(1)</script>") } });
    assert.equal(ctx.view.getMarkdown(), "ver [a página](https://exemplo.test)", "só HTML sem conteúdo útil não insere nada");
});

test("colar com formatação converte o HTML em Markdown num só passo de desfazer; Ctrl+Shift+V cola texto simples", () => {
    const ctx = setup("");
    const clipboardData = { getData: type => (type === "text/html" ? "<h2>Plano</h2><ul><li><b>um</b></li><li>dois</li></ul>" : "Plano\num\ndois") };
    ctx.root.dispatch("paste", { clipboardData });
    assert.equal(ctx.view.getMarkdown(), "## Plano\n- **um**\n- dois");
    ctx.view.undo();
    assert.equal(ctx.view.getMarkdown(), "");
    ctx.root.dispatch("keydown", { key: "V", code: "KeyV", ctrlKey: true, shiftKey: true });
    ctx.root.dispatch("paste", { clipboardData });
    assert.equal(ctx.view.getMarkdown(), "Plano\num\ndois");
    ctx.view.setValue("```\n\n```");
    ctx.view.setSelection(4, 4);
    ctx.root.dispatch("paste", { clipboardData });
    assert.equal(ctx.view.getMarkdown(), "```\nPlano\num\ndois\n```", "dentro de código cola sempre texto simples");
});

test("copiar devolve o Markdown da seleção e cortar apaga-a; largar conteúdo é ignorado", () => {
    const ctx = setup("um **dois** três");
    select(ctx, 3, 11);
    const data = {};
    const copy = ctx.root.dispatch("copy", { clipboardData: { setData: (type, value) => { data[type] = value; } } });
    assert.equal(copy.defaultPrevented, true);
    assert.deepEqual(data, { "text/plain": "**dois**" });
    ctx.root.dispatch("cut", { clipboardData: { setData() {} } });
    assert.equal(ctx.view.getMarkdown(), "um  três");
    assert.equal(ctx.root.dispatch("drop").defaultPrevented, true);
    assert.equal(ctx.root.dispatch("dragover").defaultPrevented, true);
    assert.equal(ctx.input("insertFromDrop").defaultPrevented, true);
    assert.equal(ctx.input("formatBold").defaultPrevented, true);
});

test("os marcadores só ficam visíveis no elemento ativo: a linha para marcadores de bloco, o trecho para os de linha", () => {
    const ctx = setup("# Título\npalavra **forte** e *nota*");
    select(ctx, 0);
    assert.ok(has(ctx.lines()[0], "is-active"));
    assert.equal(has(ctx.lines()[1], "is-active"), false);
    select(ctx, 9 + 10);
    const spans = ctx.lines()[1].all().filter(node => has(node, "pv-md-i"));
    assert.ok(has(ctx.lines()[1], "is-active"));
    assert.deepEqual(spans.map(node => has(node, "is-active")), [true, false]);
    select(ctx, 9 + 25);
    assert.deepEqual(spans.map(node => has(node, "is-active")), [false, true]);
    assert.equal(has(ctx.lines()[0], "is-active"), false);
});

test("um bloco de código fica ativo por inteiro quando o cursor está em qualquer das suas linhas", () => {
    const ctx = setup("antes\n```js\nlet x;\n```\ndepois");
    select(ctx, 14);
    assert.deepEqual(ctx.lines().map(line => has(line, "is-active")), [false, true, true, true, false]);
});

test("uma seleção muito grande não ativa milhares de linhas", () => {
    const ctx = setup(Array.from({ length: 2000 }, (_, index) => `l${index}`).join("\n"));
    select(ctx, 0, 8000);
    assert.equal(ctx.lines().filter(line => has(line, "is-active")).length, 0);
});

test("o limite de 256 KiB rejeita a operação sem alterar nada e avisa", () => {
    const ctx = setup("a".repeat(262143));
    select(ctx, 1);
    ctx.type("b");
    assert.equal(ctx.view.getMarkdown().length, 262144);
    ctx.type("c");
    assert.equal(ctx.view.getMarkdown().length, 262144);
    assert.equal(ctx.events.rejects, 1);
});

test("notas acima do limite de linhas recusam o modo ao vivo (a camada de cima cai no texto cru)", () => {
    const doc = new FakeDocument();
    const view = createLiveView({ root: doc.createElement("div") });
    assert.equal(view.setValue("x\n".repeat(MAX_LIVE_LINES + 1)), false);
    assert.equal(view.getMarkdown(), "");
});

test("uma falha ao desenhar não perde texto: o modelo já tem a edição e avisa quem usa o editor", () => {
    const ctx = setup("um *a");
    select(ctx, 5);
    const original = ctx.doc.createElement.bind(ctx.doc);
    ctx.doc.createElement = () => { throw new Error("falha simulada"); };
    ctx.type("*");
    ctx.doc.createElement = original;
    assert.equal(ctx.events.failures.length, 1);
    assert.equal(ctx.view.getMarkdown(), "um *a*");
});

test("Unicode, controlo e emoji viajam intactos pelo editor", () => {
    const sample = "🙂 日本語 ‮\u0000   ñ́ 👨‍👩‍👧";
    const ctx = setup(sample);
    assert.equal(ctx.view.getMarkdown(), sample);
    select(ctx, 0);
    ctx.type("→");
    assert.equal(ctx.view.getMarkdown(), "→" + sample);
});

test("replaceFromRaw aceita o texto da textarea (LF) mantendo os fins de linha das linhas que não mudaram", () => {
    const ctx = setup("a\r\nb\r\nc");
    ctx.view.replaceFromRaw("a\nB\nc", { start: 3, end: 3 });
    assert.equal(ctx.view.getMarkdown(), "a\r\nB\r\nc");
    assert.equal(ctx.view.canUndo(), true);
});

test("setEditable(false) desliga a edição e os eventos do browser deixam de alterar o texto", () => {
    const ctx = setup("um");
    ctx.view.setEditable(false);
    assert.equal(ctx.root.getAttribute("contenteditable"), "false");
    assert.equal(ctx.root.getAttribute("aria-disabled"), "true");
    select(ctx, 2);
    ctx.type("x");
    assert.equal(ctx.view.getMarkdown(), "um");
    ctx.view.setEditable(true);
    assert.notEqual(ctx.root.getAttribute("contenteditable"), "false");
});

test("dispose remove o ouvinte do documento e esvazia o DOM", () => {
    const ctx = setup("segredo sintético");
    ctx.view.dispose();
    assert.equal(ctx.doc.listeners.get("selectionchange")?.length ?? 0, 0);
    assert.equal(ctx.root.childNodes.length, 0);
    assert.equal(ctx.view.getMarkdown(), "");
});

test("isLiveEditingSupported exige beforeinput com intervalos-alvo e seleção por base/extensão", () => {
    const doc = new FakeDocument();
    const root = doc.createElement("div");
    assert.equal(isLiveEditingSupported(doc.defaultView, root), true);
    assert.equal(isLiveEditingSupported({ ...doc.defaultView, InputEvent: undefined }, root), false);
    assert.equal(isLiveEditingSupported({ ...doc.defaultView, getSelection: undefined }, root), false);
    assert.equal(isLiveEditingSupported({ ...doc.defaultView, getSelection: () => ({}) }, root), false);
    assert.equal(isLiveEditingSupported(null, root), false);
});
