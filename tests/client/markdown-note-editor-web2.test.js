// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createMarkdownNoteEditor, parseMarkdown, renderMarkdownPreview, shortcutFor } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// Editor de notas Web 2 (tabelas, procurar, mover, extras, exportar): ligação da barra e dos atalhos. DOM simulado.

const key = (keyName, extra = {}) => ({ key: keyName, code: "", ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, ...extra });
const flush = () => new Promise(resolve => setTimeout(resolve, 0));

function setup(markdown = "", options = {}) {
    const doc = new FakeDocument();
    const textarea = doc.createElement("textarea");
    const live = doc.createElement("div");
    const toolbar = doc.createElement("div");
    const tableSelect = doc.createElement("select");
    tableSelect.setAttribute("data-vault-table-menu", "");
    const headingSelect = doc.createElement("select");
    toolbar.append(tableSelect, headingSelect);
    const announceElement = doc.createElement("p");
    const make = (tag, type) => { const element = doc.createElement(tag); if (type) element.type = type; return element; };
    const find = {
        panel: make("div"), searchInput: make("input", "search"), replaceInput: make("input", "text"), replaceRow: make("div"),
        caseBox: make("input", "checkbox"), wordBox: make("input", "checkbox"), countElement: make("p"),
        previousButton: make("button"), nextButton: make("button"), replaceButton: make("button"), replaceAllButton: make("button"), closeButton: make("button")
    };
    find.panel.hidden = true;
    find.replaceRow.hidden = true;
    const editor = createMarkdownNoteEditor({ textarea, live, toolbar, tableSelect, headingSelect, announceElement, find, ...options });
    editor.reset(markdown);
    const press = (extra, target = live) => target.dispatch("keydown", { ...key(""), ...extra });
    return { doc, textarea, live, toolbar, tableSelect, headingSelect, announceElement, find, editor, press, state: () => editor.getState() };
}
const selected = ctx => { const state = ctx.state(); return state.value.slice(state.selectionStart, state.selectionEnd); };

test("Tab e Shift+Tab andam entre células e anunciam a posição; fora de tabelas e listas o Tab sai do editor", async () => {
    const ctx = setup("| A | B |\n| --- | --- |\n| 1 | 2 |");
    ctx.editor.setSelection(2);
    const event = ctx.press({ key: "Tab" });
    assert.equal(event.defaultPrevented, true);
    assert.equal(selected(ctx), "B");
    await flush();
    assert.equal(ctx.announceElement.textContent, "Linha 1, coluna 2");
    ctx.press({ key: "Tab", shiftKey: true });
    assert.equal(selected(ctx), "A");
    assert.equal(ctx.press({ key: "Tab", shiftKey: true }).defaultPrevented, false, "Shift+Tab na primeira célula deixa sair");
    ctx.editor.reset("texto");
    ctx.editor.setSelection(1);
    assert.equal(ctx.press({ key: "Tab" }).defaultPrevented, false);
});

test("o menu de tabela insere tabelas, linhas e colunas e alinha; cada ação é um passo de desfazer", () => {
    const ctx = setup("");
    ctx.tableSelect.value = "insert";
    ctx.tableSelect.dispatch("change");
    assert.equal(ctx.tableSelect.value, "", "o menu volta ao rótulo");
    assert.match(ctx.editor.getValue(), /^\| Coluna 1 \| Coluna 2 \| Coluna 3 \|\n\| --- \| --- \| --- \|/);
    assert.equal(ctx.editor.command("table", { action: "row-below" }), true);
    assert.equal(ctx.editor.getValue().split("\n").length, 6);
    ctx.editor.command("table", { action: "align-center" });
    assert.match(ctx.editor.getValue(), /\| :---: \| --- \| --- \|/);
    ctx.editor.undo();
    ctx.editor.undo();
    assert.equal(ctx.editor.getValue().split("\n").length, 5);
    ctx.editor.setSelection(ctx.editor.getValue().length);
    assert.equal(ctx.editor.command("table", { action: "row-below" }), false, "fora de uma tabela não faz nada");
});

test("leitura: tabelas válidas viram <table> com cabeçalho; H4 a H6 são títulos", () => {
    const markdown = "#### Quatro\n###### Seis\n\n| A | B |\n| :-: | --- |\n| **1** | [x](javascript:alert(1)) |";
    assert.deepEqual(parseMarkdown(markdown).map(block => block.type), ["heading", "heading", "table"]);
    const doc = new FakeDocument();
    const target = doc.createElement("div");
    renderMarkdownPreview(target, markdown, doc);
    const nodes = target.all();
    assert.ok(nodes.some(node => node.tagName === "H4") && nodes.some(node => node.tagName === "H6"));
    assert.equal(nodes.filter(node => node.tagName === "TH").length, 2);
    assert.equal(nodes.filter(node => node.tagName === "TD").length, 2);
    assert.equal(nodes.some(node => node.tagName === "A"), false, "ligação insegura numa célula fica texto");
    assert.ok(nodes.some(node => node.tagName === "STRONG"));
});

test("atalhos do contrato comum com o Desktop", () => {
    assert.deepEqual(shortcutFor(key("f", { ctrlKey: true })), { command: "find" });
    assert.deepEqual(shortcutFor(key("h", { ctrlKey: true })), { command: "replace" });
    assert.deepEqual(shortcutFor(key("F3")), { command: "find-next" });
    assert.deepEqual(shortcutFor(key("F3", { shiftKey: true })), { command: "find-previous" });
    assert.deepEqual(shortcutFor(key("ArrowUp", { altKey: true, shiftKey: true })), { command: "move-up" });
    assert.deepEqual(shortcutFor(key("ArrowDown", { altKey: true, shiftKey: true })), { command: "move-down" });
    assert.deepEqual(shortcutFor(key("D", { ctrlKey: true, shiftKey: true, code: "KeyD" })), { command: "duplicate" });
    assert.deepEqual(shortcutFor(key("k", { ctrlKey: true })), { command: "link" });
    assert.deepEqual(shortcutFor(key("/", { ctrlKey: true, code: "Slash" })), { command: "shortcuts" });
    assert.deepEqual(shortcutFor(key("-", { ctrlKey: true, code: "Slash" })), { command: "shortcuts" }, "no teclado PT a tecla física de «/» (US) escreve «-»");
    assert.equal(shortcutFor(key("-", { ctrlKey: true, code: "Minus" })), null, "Ctrl+- continua a ser o zoom do browser");
    assert.equal(shortcutFor(key("V", { ctrlKey: true, shiftKey: true, code: "KeyV" })), null, "Ctrl+Shift+V fica para o evento paste (texto simples)");
    for (const letter of "abcdefghijklmnopqrstuvwxyz0123456789") {
        const result = shortcutFor(key(letter, { ctrlKey: true, altKey: true, code: /\d/.test(letter) ? `Digit${letter}` : `Key${letter.toUpperCase()}` }));
        assert.ok(result === null, `Ctrl+Alt+${letter} não pode ser atalho novo (AltGr)`);
    }
});

test("Ctrl+F abre o painel de procura, Esc fecha e devolve o foco ao editor com a ocorrência selecionada", () => {
    const ctx = setup("um **dois** um");
    ctx.editor.setSelection(0);
    const event = ctx.press({ key: "f", ctrlKey: true });
    assert.equal(event.defaultPrevented, true);
    assert.equal(ctx.find.panel.hidden, false);
    assert.equal(ctx.doc.activeElement, ctx.find.searchInput);
    ctx.find.searchInput.value = "um";
    ctx.find.searchInput.dispatch("input");
    assert.equal(ctx.find.countElement.textContent, "1 de 2");
    ctx.find.searchInput.dispatch("keydown", key("Enter"));
    assert.equal(ctx.find.countElement.textContent, "2 de 2");
    ctx.find.searchInput.dispatch("keydown", key("Escape"));
    assert.equal(ctx.find.panel.hidden, true);
    assert.equal(ctx.doc.activeElement, ctx.live);
    assert.deepEqual([ctx.state().selectionStart, ctx.state().selectionEnd], [12, 14]);
});

test("Ctrl+H mostra substituir; «substituir tudo» desfaz-se com um só Ctrl+Z", () => {
    const ctx = setup("ana e ana e ana");
    ctx.press({ key: "h", ctrlKey: true });
    assert.equal(ctx.find.replaceRow.hidden, false);
    ctx.find.searchInput.value = "ana";
    ctx.find.searchInput.dispatch("input");
    ctx.find.replaceInput.value = "Rita";
    ctx.find.replaceAllButton.dispatch("click");
    assert.equal(ctx.editor.getValue(), "Rita e Rita e Rita");
    ctx.find.searchInput.dispatch("keydown", key("Escape"));
    ctx.press({ key: "z", ctrlKey: true });
    assert.equal(ctx.editor.getValue(), "ana e ana e ana");
});

test("F3 sem painel aberto abre a procura; em modo Markdown cru o Ctrl+F fica para o browser", () => {
    const ctx = setup("x");
    ctx.press({ key: "F3" });
    assert.equal(ctx.find.panel.hidden, false);
    ctx.find.searchInput.dispatch("keydown", key("Escape"));
    ctx.editor.toggleRaw();
    const event = ctx.textarea.dispatch("keydown", key("f", { ctrlKey: true }));
    assert.equal(event.defaultPrevented, false);
});

test("Alt+Shift+↑/↓ movem a linha ou o item e Ctrl+Shift+D duplica; cada um é um passo de desfazer", () => {
    const ctx = setup("1. a\n2. b\n3. c");
    ctx.editor.setSelection(1);
    ctx.press({ key: "ArrowDown", altKey: true, shiftKey: true });
    assert.equal(ctx.editor.getValue(), "1. b\n2. a\n3. c");
    ctx.press({ key: "D", code: "KeyD", ctrlKey: true, shiftKey: true });
    assert.equal(ctx.editor.getValue(), "1. b\n2. a\n3. a\n4. c");
    ctx.press({ key: "z", ctrlKey: true });
    ctx.press({ key: "z", ctrlKey: true });
    assert.equal(ctx.editor.getValue(), "1. a\n2. b\n3. c");
});
