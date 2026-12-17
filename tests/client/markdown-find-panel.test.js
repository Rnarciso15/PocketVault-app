// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createFindPanel } from "../../src/PocketVault.Web/Client/ui/markdown-find-panel.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// Painel de procurar e substituir com um anfitrião simulado (o editor real está em markdown-note-editor-web2.test.js).

function setup(value) {
    const doc = new FakeDocument();
    const make = (tag, type) => { const element = doc.createElement(tag); if (type) element.type = type; return element; };
    const parts = {
        panel: make("div"), searchInput: make("input", "search"), replaceInput: make("input", "text"), replaceRow: make("div"),
        caseBox: make("input", "checkbox"), wordBox: make("input", "checkbox"), countElement: make("p"),
        previousButton: make("button"), nextButton: make("button"), replaceButton: make("button"), replaceAllButton: make("button"), closeButton: make("button")
    };
    parts.panel.hidden = true;
    const host = {
        state: { value, selectionStart: 0, selectionEnd: 0 }, applied: 0, focused: 0, highlights: null,
        getState() { return { ...this.state }; },
        apply(next) { this.state = { ...next }; this.applied++; return true; },
        select(start, end) { this.state = { ...this.state, selectionStart: start, selectionEnd: end }; },
        focusEditor() { this.focused++; },
        highlight(matches, current) { this.highlights = { count: matches.length, current }; },
        clearHighlight() { this.highlights = null; }
    };
    const announcements = [];
    const panel = createFindPanel({ doc, ...parts, host, announce: message => announcements.push(message), debounceMs: 0 });
    const typeSearch = text => { parts.searchInput.value = text; parts.searchInput.dispatch("input"); };
    const key = (target, init) => target.dispatch("keydown", { key: "", shiftKey: false, ctrlKey: false, metaKey: false, altKey: false, ...init });
    const selected = () => host.state.value.slice(host.state.selectionStart, host.state.selectionEnd);
    return { doc, ...parts, panelElement: parts.panel, host, panel, announcements, typeSearch, key, selected };
}

test("abrir mostra o painel com o texto selecionado, conta «1 de 3» e foca a procura", () => {
    const ctx = setup("ana e Ana e ana");
    ctx.host.state = { ...ctx.host.state, selectionStart: 6, selectionEnd: 9 };
    ctx.panel.open(false);
    assert.equal(ctx.panel.isOpen(), true);
    assert.equal(ctx.panelElement.hidden, false);
    assert.equal(ctx.replaceRow.hidden, true);
    assert.equal(ctx.searchInput.value, "Ana");
    assert.equal(ctx.doc.activeElement, ctx.searchInput);
    assert.equal(ctx.countElement.textContent, "2 de 3");
    assert.deepEqual(ctx.host.highlights, { count: 3, current: 1 });
});

test("Enter/F3 seguinte, Shift+Enter/Shift+F3 anterior, com volta ao início; maiúsculas e palavra inteira", () => {
    const ctx = setup("ana e Ana e banana");
    ctx.panel.open(false);
    ctx.typeSearch("ana");
    assert.equal(ctx.countElement.textContent, "1 de 3");
    ctx.key(ctx.searchInput, { key: "Enter" });
    assert.equal(ctx.countElement.textContent, "2 de 3");
    ctx.key(ctx.searchInput, { key: "F3" });
    assert.equal(ctx.countElement.textContent, "3 de 3");
    ctx.key(ctx.searchInput, { key: "Enter" });
    assert.equal(ctx.countElement.textContent, "1 de 3", "volta ao início");
    ctx.key(ctx.searchInput, { key: "F3", shiftKey: true });
    assert.equal(ctx.countElement.textContent, "3 de 3");
    ctx.caseBox.checked = true;
    ctx.caseBox.dispatch("change");
    assert.equal(ctx.countElement.textContent.endsWith("de 2"), true);
    ctx.wordBox.checked = true;
    ctx.wordBox.dispatch("change");
    assert.equal(ctx.countElement.textContent, "1 de 1");
    ctx.typeSearch("zzz");
    assert.equal(ctx.countElement.textContent, "Sem resultados");
    assert.equal(ctx.countElement.getAttribute("aria-live") ?? "polite", "polite");
});

test("substituir troca a ocorrência atual e avança; substituir tudo é uma só aplicação e anuncia as que ficaram de fora", () => {
    const ctx = setup("ana **ana** an**a** ana");
    ctx.panel.open(true);
    assert.equal(ctx.replaceRow.hidden, false);
    ctx.typeSearch("ana");
    ctx.replaceInput.value = "Rita";
    ctx.replaceButton.dispatch("click");
    assert.equal(ctx.host.state.value, "Rita **ana** an**a** ana");
    assert.equal(ctx.countElement.textContent, "1 de 3");
    ctx.host.applied = 0;
    ctx.replaceAllButton.dispatch("click");
    assert.equal(ctx.host.applied, 1, "um só passo de desfazer");
    assert.equal(ctx.host.state.value, "Rita **Rita** an**a** Rita");
    assert.ok(ctx.announcements.some(message => /2 substituições.*1 .*formatação/.test(message)), ctx.announcements.join(" | "));
});

test("Esc fecha, limpa o realce e devolve o foco ao editor com a ocorrência atual selecionada", () => {
    const ctx = setup("um dois um");
    ctx.panel.open(false);
    ctx.typeSearch("um");
    ctx.key(ctx.searchInput, { key: "Enter" });
    const event = ctx.key(ctx.searchInput, { key: "Escape" });
    assert.equal(event.defaultPrevented, true);
    assert.equal(ctx.panel.isOpen(), false);
    assert.equal(ctx.panelElement.hidden, true);
    assert.equal(ctx.host.highlights, null);
    assert.equal(ctx.host.focused, 1);
    assert.equal(ctx.selected(), "um");
    assert.equal(ctx.host.state.selectionStart, 8);
});

test("quando a nota muda com o painel aberto, a contagem é refeita", () => {
    const ctx = setup("a a");
    ctx.panel.open(false);
    ctx.typeSearch("a");
    assert.equal(ctx.countElement.textContent, "1 de 2");
    ctx.host.state = { value: "a a a", selectionStart: 0, selectionEnd: 0 };
    ctx.panel.refresh();
    assert.equal(ctx.countElement.textContent.endsWith("de 3"), true);
});
