// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createLiveView } from "../../src/PocketVault.Web/Client/ui/markdown-live-view.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// Tabelas desenhadas no editor ao vivo (DOM simulado). Caret real e grelha CSS só se veem num browser.

function setup(markdown) {
    const doc = new FakeDocument();
    const root = doc.createElement("div");
    const announcements = [];
    const view = createLiveView({ root, now: () => 0, onAnnounce: message => announcements.push(message) });
    view.setValue(markdown);
    const input = (inputType, extra = {}) => root.dispatch("beforeinput", { inputType, isComposing: false, getTargetRanges: () => [], ...extra });
    return { doc, root, view, input, announcements, type: data => input("insertText", { data }), lines: () => root.childNodes };
}
const has = (node, name) => (node.className ?? "").split(" ").includes(name);
const cellsOf = line => line.childNodes.filter(node => has(node, "pv-md-cell"));
const table = "| Nome | Valor |\n| :--- | ---: |\n| a | **1** |\n|  | 2 |";

test("uma tabela GFM válida desenha-se em grelha, célula a célula, sem perder um byte do texto", () => {
    const ctx = setup(`antes\n${table}\ndepois`);
    const lines = ctx.lines();
    assert.equal(ctx.view.getMarkdown(), `antes\n${table}\ndepois`);
    assert.deepEqual(lines.map(line => line.textContent), `antes\n${table}\ndepois`.split("\n"));
    assert.ok(has(lines[1], "pv-md-trow") && has(lines[1], "pv-md-thead") && has(lines[1], "pv-md-cols-2"));
    assert.ok(has(lines[2], "pv-md-tdelim"));
    assert.ok(has(lines[4], "pv-md-tbody") && has(lines[4], "pv-md-tlast"));
    assert.deepEqual(cellsOf(lines[3]).map(cell => cell.textContent), ["a", "**1**"]);
    assert.ok(has(cellsOf(lines[3])[0], "pv-md-al-left"));
    assert.ok(has(cellsOf(lines[3])[1], "pv-md-al-right"));
    assert.ok(cellsOf(lines[3])[1].all().some(node => has(node, "pv-md-strong")), "formatação em linha dentro da célula");
    assert.equal(cellsOf(lines[4])[0].childNodes[0].tagName, "BR", "célula vazia tem onde pôr o cursor");
    assert.ok(!has(lines[0], "pv-md-trow") && !has(lines[5], "pv-md-trow"));
});

test("uma tabela malformada fica texto cru", () => {
    const ctx = setup("| A | B |\n| --- |\n| 1 | 2 |");
    assert.ok(ctx.lines().every(line => !has(line, "pv-md-trow")));
});

test("escrever a linha de alinhamento transforma o cabeçalho acima em tabela; apagá-la volta a texto", () => {
    const ctx = setup("| A | B |\n");
    ctx.view.setSelection(10);
    ctx.type("|---|---|");
    assert.ok(has(ctx.lines()[0], "pv-md-trow"), "o cabeçalho (linha anterior) é redesenhado");
    assert.ok(has(ctx.lines()[1], "pv-md-tdelim"));
    ctx.view.setSelection(10, 19);
    ctx.input("deleteContentBackward");
    assert.equal(ctx.view.getMarkdown(), "| A | B |\n");
    assert.ok(!has(ctx.lines()[0], "pv-md-trow"));
});

test("uma barra escrita numa célula fica escapada; Enter numa célula vai para a linha seguinte", () => {
    const ctx = setup(table);
    const at = table.indexOf("a |");
    ctx.view.setSelection(at + 1);
    ctx.type("|");
    assert.ok(ctx.view.getMarkdown().includes("| a\\| |"));
    assert.ok(has(ctx.lines()[2], "pv-md-trow"), "a tabela continua válida");
    ctx.view.setSelection(2);
    ctx.input("insertParagraph");
    const state = ctx.view.getState();
    assert.equal(state.value.slice(state.selectionStart, state.selectionEnd), "a\\|");
    assert.equal(ctx.view.getMarkdown().split("\n").length, 4, "Enter na tabela não parte a linha");
});

test("o cursor numa célula vazia fica na própria célula (não num marcador escondido)", () => {
    const ctx = setup(table);
    const empty = table.lastIndexOf("|  |") + 2;
    ctx.view.setSelection(empty);
    const cell = cellsOf(ctx.lines()[3])[0];
    assert.equal(ctx.doc.selection.anchorNode, cell);
    assert.equal(ctx.view.getState().selectionStart, empty);
    const second = table.indexOf("Valor");
    ctx.view.setSelection(second);
    assert.ok(cellsOf(ctx.lines()[0])[1].contains(ctx.doc.selection.anchorNode), "início do conteúdo da célula, não o fim do marcador");
});

test("colar várias linhas numa célula junta-as e escapa as barras", () => {
    const ctx = setup(table);
    ctx.view.setSelection(table.indexOf("a |") + 1);
    ctx.root.dispatch("paste", { clipboardData: { getData: type => (type === "text/plain" ? "x|y\nz" : "") } });
    assert.ok(ctx.view.getMarkdown().includes("| ax\\|y z |"));
});

test("a pega de arrastar aparece na linha sob o ponteiro (nunca ao escrever), sem texto, e largar move o bloco num só passo", () => {
    const ctx = setup("- a\n- b\n- c");
    ctx.view.setSelection(1);
    const handles = () => ctx.root.all().filter(node => has(node, "pv-md-handle"));
    assert.equal(handles().length, 0, "mover o cursor não acrescenta a pega (medido no Chromium: dobrava o custo de escrever)");
    ctx.root.dispatch("mousemove", { target: ctx.lines()[0] });
    assert.equal(handles().length, 1);
    ctx.type("z");
    assert.equal(handles().length, 0, "escrever retira a pega");
    ctx.view.undo();
    ctx.root.dispatch("mousemove", { target: ctx.lines()[0] });
    assert.equal(handles().length, 1);
    const handle = handles()[0];
    assert.equal(handle.parentNode, ctx.lines()[0]);
    assert.equal(handle.getAttribute("contenteditable"), "false");
    assert.equal(handle.getAttribute("aria-hidden"), "true");
    assert.equal(ctx.lines()[0].textContent, "- a", "a pega não acrescenta texto à linha");
    const data = new Map();
    const dataTransfer = { setData: (type, value) => data.set(type, value), getData: type => data.get(type) ?? "", effectAllowed: "", dropEffect: "" };
    handle.dispatch("dragstart", { dataTransfer });
    const over = ctx.root.dispatch("dragover", { target: ctx.lines()[2], dataTransfer });
    assert.equal(over.defaultPrevented, true);
    ctx.root.dispatch("drop", { target: ctx.lines()[2], dataTransfer, clientY: 0 });
    assert.equal(ctx.view.getMarkdown(), "- b\n- a\n- c");
    ctx.view.undo();
    assert.equal(ctx.view.getMarkdown(), "- a\n- b\n- c");
    ctx.root.dispatch("drop", { target: ctx.lines()[2], dataTransfer: { getData: () => "texto externo" } });
    assert.equal(ctx.view.getMarkdown(), "- a\n- b\n- c", "largar conteúdo externo continua ignorado");
});
