// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { applyLinkEdit, linkAt, normalizeLinkUrl, smartTypography } from "../../src/PocketVault.Web/Client/ui/markdown-extras.js";
import { SHORTCUTS } from "../../src/PocketVault.Web/Client/ui/markdown-shortcuts.js";
import { createMarkdownNoteEditor, shortcutFor } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// Extras do editor: diálogo de ligação, aspas/travessões tipográficos opcionais, mapa de atalhos, zoom e foco.

const at = (value, start, end = start) => ({ value, selectionStart: start, selectionEnd: end });

test("normalizeLinkUrl: http, https e mailto; sem esquema assume https; correio vira mailto; o resto é recusado", () => {
    assert.equal(normalizeLinkUrl("https://exemplo.test/a"), "https://exemplo.test/a");
    assert.equal(normalizeLinkUrl("exemplo.test/a"), "https://exemplo.test/a");
    assert.equal(normalizeLinkUrl("ana@exemplo.test"), "mailto:ana@exemplo.test");
    for (const bad of ["javascript:alert(1)", "data:text/html,x", "vbscript:x", "file:///c:/x", "https://u:p@exemplo.test", "", "   ", "a b"]) assert.equal(normalizeLinkUrl(bad), null, bad);
});

test("linkAt encontra a ligação sob o cursor ou usa a seleção; applyLinkEdit cria, edita e remove num só passo", () => {
    const value = "ver [site](https://a.test) já";
    const target = linkAt(at(value, 6));
    assert.deepEqual(target, { from: 4, to: 26, text: "site", url: "https://a.test" });
    assert.equal(applyLinkEdit(at(value, 6), target, "novo", "https://b.test/").value, "ver [novo](https://b.test/) já");
    assert.equal(applyLinkEdit(at(value, 6), target, "site", "").value, "ver site já", "URL vazio remove a ligação e mantém o texto");
    const fresh = linkAt(at("um dois", 3, 7));
    assert.deepEqual(fresh, { from: 3, to: 7, text: "dois", url: "" });
    const created = applyLinkEdit(at("um dois", 3, 7), fresh, "do[is]", "https://c.test/");
    assert.equal(created.value, "um [do\\[is\\]](https://c.test/)");
    assert.equal(applyLinkEdit(at("x", 1), linkAt(at("x", 1)), "", "https://d.test/").value, "x[https://d.test/](https://d.test/)");
});

test("aspas e travessões tipográficos: só quando ligado pelo chamador e nunca em código", () => {
    const typed = (value, data) => smartTypography(at(value, value.length), data);
    assert.equal(typed("disse \"", "\"").value, "disse “");
    assert.equal(typed("disse “olá\"", "\"").value, "disse “olá”");
    assert.equal(typed("d'", "'").value, "d’");
    assert.equal(typed("'", "'").value, "‘");
    assert.equal(typed("a -- ", " ").value, "a — ");
    assert.equal(typed("--", "-"), null);
    assert.equal(typed("---", "-"), null, "linhas horizontais intactas");
    assert.equal(typed("- ", " "), null, "listas intactas");
    assert.equal(typed("`a \"", "\""), null, "dentro de código em linha não muda");
    assert.equal(smartTypography(at("```\n\"", 5), "\""), null, "dentro de bloco de código não muda");
});

test("o mapa de atalhos cobre o contrato comum e cada entrada é reconhecida por shortcutFor", () => {
    const commands = SHORTCUTS.map(item => item.command);
    for (const required of ["find", "replace", "find-next", "find-previous", "move-up", "move-down", "duplicate", "link", "shortcuts", "plain-paste"]) assert.ok(commands.includes(required), required);
    for (const item of SHORTCUTS.filter(entry => entry.event)) assert.equal(shortcutFor({ key: "", code: "", ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, ...item.event })?.command, item.command, item.keys);
    for (const item of SHORTCUTS) assert.doesNotMatch(item.keys, /Ctrl\+Alt\+[A-Z]$/, "nenhum atalho de letra com Ctrl+Alt (AltGr)");
});

test("títulos em Ctrl+Shift+1 a 6 como no Desktop, nenhum Ctrl+Alt, «Texto» como parágrafo e sem F3 duplicado", async () => {
    const keys = SHORTCUTS.map(item => item.keys);
    assert.ok(keys.includes("Ctrl+Shift+1 a 6"));
    assert.ok(!keys.some(k => /Ctrl\+Alt/.test(k)), "AltGr é Ctrl+Alt no teclado PT");
    assert.equal(keys.filter(k => k.includes("Shift+F3")).length, 1, "Shift+F3 aparece uma só vez");
    const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    assert.match(razor, /title="Estilo de parágrafo \(Ctrl\+Shift\+1 a 6\)"/);
    assert.match(razor, /<option value="">Texto<\/option>/);
    assert.doesNotMatch(razor, /Ctrl\+Alt/);
});

function setup(markdown = "", extra = {}) {
    const doc = new FakeDocument();
    const container = doc.createElement("div");
    const textarea = doc.createElement("textarea");
    const live = doc.createElement("div");
    const toolbar = doc.createElement("div");
    const focusRoot = doc.createElement("article");
    const buttons = {};
    for (const name of ["zoom-in", "zoom-out", "focus-mode", "typography", "shortcuts", "link"]) {
        const button = doc.createElement("button");
        button.setAttribute("data-markdown-command", name);
        toolbar.append(button);
        buttons[name] = button;
    }
    const stored = new Map(Object.entries(extra.stored ?? {}));
    const preferences = { get: key => stored.get(key) ?? null, set: (key, value) => stored.set(key, value) };
    const announceElement = doc.createElement("p");
    const editor = createMarkdownNoteEditor({ textarea, live, toolbar, announceElement, dialogContainer: container, focusRoot, preferences });
    editor.reset(markdown);
    const click = name => toolbar.dispatch("click", { target: buttons[name] });
    const press = init => live.dispatch("keydown", { key: "", code: "", ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, ...init });
    return { doc, container, textarea, live, toolbar, focusRoot, buttons, stored, editor, click, press, announceElement };
}
const dialogOf = ctx => ctx.container.childNodes.find(node => node.tagName === "DIALOG") ?? null;
const has = (node, name) => (node.className ?? "").split(" ").includes(name);

test("Ctrl+K abre o diálogo de ligação com texto e URL; URL inválido mostra erro; válido aplica e devolve o foco", () => {
    const ctx = setup("um dois");
    ctx.editor.setSelection(3, 7);
    ctx.press({ key: "k", ctrlKey: true });
    const dialog = dialogOf(ctx);
    assert.ok(dialog, "diálogo aberto");
    const [text, url] = dialog.querySelectorAll("input");
    assert.equal(text.value, "dois");
    assert.equal(ctx.doc.activeElement, url);
    url.value = "javascript:alert(1)";
    dialog.querySelector("form").dispatch("submit");
    assert.match(dialog.querySelector("[data-link-error]").textContent, /http, https ou mailto/);
    assert.equal(ctx.editor.getValue(), "um dois");
    url.value = "exemplo.test";
    dialog.querySelector("form").dispatch("submit");
    assert.equal(ctx.editor.getValue(), "um [dois](https://exemplo.test/)");
    assert.equal(dialogOf(ctx), null, "o diálogo é removido");
    assert.equal(ctx.doc.activeElement, ctx.live);
});

test("Ctrl+/ abre o mapa de atalhos com todas as entradas; Fechar devolve o foco", () => {
    const ctx = setup("x");
    ctx.press({ key: "/", code: "Slash", ctrlKey: true });
    const dialog = dialogOf(ctx);
    assert.ok(dialog);
    assert.equal(dialog.querySelectorAll("tr").length, SHORTCUTS.length + 1);
    assert.equal(dialog.getAttribute("aria-labelledby") !== null, true);
    dialog.querySelector("button").dispatch("click");
    assert.equal(dialogOf(ctx), null);
    assert.equal(ctx.doc.activeElement, ctx.live);
});

test("zoom por botões e Ctrl+roda, guardado como preferência local; modo de foco alterna um atributo", () => {
    const ctx = setup("x", { stored: { "pv.notes.zoom": "120" } });
    assert.ok(has(ctx.live, "pv-md-zoom-120"), "lê a preferência guardada");
    ctx.click("zoom-in");
    assert.ok(has(ctx.live, "pv-md-zoom-130") && has(ctx.textarea, "pv-md-zoom-130"));
    assert.equal(ctx.stored.get("pv.notes.zoom"), "130");
    const wheel = ctx.live.dispatch("wheel", { ctrlKey: true, deltaY: 100 });
    assert.equal(wheel.defaultPrevented, true);
    assert.ok(has(ctx.live, "pv-md-zoom-120"));
    assert.equal(ctx.live.dispatch("wheel", { ctrlKey: false, deltaY: 100 }).defaultPrevented, false, "rolar sem Ctrl continua a rolar");
    for (let index = 0; index < 20; index++) ctx.click("zoom-out");
    assert.ok(has(ctx.live, "pv-md-zoom-80"), "limite inferior");
    ctx.click("focus-mode");
    assert.equal(ctx.focusRoot.getAttribute("data-focus-mode"), "on");
    assert.equal(ctx.buttons["focus-mode"].getAttribute("aria-pressed"), "true");
    ctx.click("focus-mode");
    assert.equal(ctx.focusRoot.hasAttribute("data-focus-mode"), false);
});

test("aspas tipográficas: desligadas por omissão; ligadas pelo botão (preferência guardada) alteram o que se escreve", () => {
    const ctx = setup("");
    ctx.live.dispatch("beforeinput", { inputType: "insertText", data: "\"", isComposing: false, getTargetRanges: () => [] });
    assert.equal(ctx.editor.getValue(), "\"", "por omissão o texto guardado não muda");
    ctx.click("typography");
    assert.equal(ctx.stored.get("pv.notes.typography"), "on");
    assert.equal(ctx.buttons.typography.getAttribute("aria-pressed"), "true");
    ctx.editor.reset("");
    ctx.live.dispatch("beforeinput", { inputType: "insertText", data: "\"", isComposing: false, getTargetRanges: () => [] });
    assert.equal(ctx.editor.getValue(), "“");
});

test("os novos módulos não usam innerHTML nem estilos em linha", async () => {
    for (const name of ["markdown-extras.js", "markdown-shortcuts.js", "markdown-dialogs.js"]) {
        const source = await readFile(new URL(`../../src/PocketVault.Web/Client/ui/${name}`, import.meta.url), "utf8");
        assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|\.style\b|setAttribute\(["']style|execCommand/, name);
    }
});
