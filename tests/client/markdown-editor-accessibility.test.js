// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { shortcutFor } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";

// Verificações estáticas do editor de notas ao vivo (markup, CSS e código). Não substituem leitor de ecrã nem teclado reais.

const root = new URL("../../src/PocketVault.Web/", import.meta.url);
const razor = await readFile(new URL("Components/Pages/Vault.razor", root), "utf8");
const css = await readFile(new URL("wwwroot/css/drawer.css", root), "utf8");
const shell = await readFile(new URL("Client/security/markdown-note-editor.js", root), "utf8");
const liveView = await readFile(new URL("Client/ui/markdown-live-view.js", root), "utf8");

const noteForm = razor.match(/<article[^>]*data-vault-note-form[\s\S]*?<\/article>/)?.[0] ?? "";
const controls = [...noteForm.matchAll(/<(button|select)\b([^>]*)>/g)].map(match => ({ tag: match[1], attributes: match[2] }))
    .filter(control => /data-markdown-command=|data-vault-note-heading|data-vault-note-language/.test(control.attributes));

test("todos os controlos da barra têm nome acessível próprio e único", () => {
    assert.ok(controls.length >= 15, `só ${controls.length} controlos`);
    const names = controls.map(control => control.attributes.match(/aria-label="([^"]+)"/)?.[1]);
    assert.equal(names.every(Boolean), true, "falta aria-label");
    assert.equal(new Set(names).size, names.length, "nomes repetidos");
});

test("o estado de um botão nunca muda o seu nome: só aria-pressed varia", () => {
    const pressed = controls.filter(control => /aria-pressed=/.test(control.attributes));
    assert.ok(pressed.length >= 9);
    for (const control of pressed) assert.match(control.attributes, /aria-pressed="false"/);
    const dynamic = shell.slice(shell.indexOf("export function createMarkdownNoteEditor"));
    assert.doesNotMatch(dynamic, /aria-label|\.title\b|textContent = .*Ver Markdown/);
});

test("as dicas dos botões anunciam atalhos que shortcutFor reconhece", () => {
    const key = (name, extra) => ({ key: name, code: "", ctrlKey: true, metaKey: false, altKey: false, shiftKey: false, ...extra });
    const table = {
        bold: key("b"), italic: key("i"), "inline-code": key("e"), link: key("k"), undo: key("z"), redo: key("y"),
        strike: key("X", { shiftKey: true }), ordered: key("&", { shiftKey: true, code: "Digit7" }), bullet: key("(", { shiftKey: true, code: "Digit8" }),
        task: key(")", { shiftKey: true, code: "Digit9" }), quote: key(">", { shiftKey: true, code: "Period" }),
        raw: { key: "M", code: "KeyM", ctrlKey: false, metaKey: false, altKey: true, shiftKey: true }
    };
    for (const [command, event] of Object.entries(table)) {
        assert.equal(shortcutFor(event)?.command, command, command);
        assert.match(noteForm, new RegExp(`data-markdown-command="${command}"[^>]*title="[^"]*\\(`), `a dica de ${command} devia mostrar o atalho`);
    }
});

test("sem armadilha de foco: nenhum tabindex positivo, Tab só é capturado em listas e Escape devolve o foco à barra", () => {
    assert.doesNotMatch(noteForm, /tabindex="[1-9]/);
    assert.equal((noteForm.match(/tabindex="0"/g) ?? []).length, 2, "só a barra (região rolável) e o editor entram na ordem Tab");
    const tab = shell.match(/event\.key === "Tab"[\s\S]*?const next = indentLines\([\s\S]*?return;\s*\}/)?.[0] ?? "";
    assert.match(tab, /const cell = moveCell\([\s\S]*?if \(cell\) \{\s*event\.preventDefault\(\)/, "Web 2: em tabelas, preventDefault só quando moveCell atuou");
    assert.match(tab, /const next = indentLines\(/);
    assert.match(tab, /if \(next\) \{ event\.preventDefault\(\)/, "preventDefault só quando indentLines atuou");
    assert.match(shell, /event\.key === "Escape"[\s\S]*?\.focus\(\)/);
    assert.match(shell, /event\.isComposing \|\| event\.keyCode === 229/, "nada durante a composição de um IME");
});

test("o editor ao vivo cancela o que é do browser e não fica à espera de composição que não termina", () => {
    assert.match(liveView, /event\.preventDefault\(\);\s*const selection = currentSelection\(\)/, "beforeinput cancelado antes de aplicar a operação");
    assert.match(liveView, /root\.addEventListener\("compositionstart"/);
    assert.match(liveView, /root\.addEventListener\("compositionend"/);
    assert.match(liveView, /root\.addEventListener\("blur", onBlur\)/);
    assert.match(liveView, /text\/plain/);
    // o HTML da área de transferência só é lido para o conversor por lista de permissão (nunca chega ao DOM).
    assert.equal(liveView.match(/text\/html/g)?.length, 1, "um único ponto de leitura de HTML");
    assert.match(liveView, /choosePaste\(\{ html: plainOnly \|\| inCode \? "" : read\(event, "text\/html"\)/);
});

test("CSP: sem estilos em linha no markup nem no código do editor", () => {
    assert.doesNotMatch(noteForm, /\sstyle="/);
    assert.doesNotMatch(liveView + shell, /\.style\b|setAttribute\(["']style["']|cssText|CSSStyleSheet|\.insertRule\(/);
});

test("CSS do editor: sem movimento próprio, com alto contraste e alvos de toque", () => {
    const block = css.slice(css.indexOf("Editor de notas ao vivo (um só painel)"));
    assert.ok(block.length > 500, "bloco do editor ao vivo não encontrado");
    assert.doesNotMatch(block.replace(/\/\*[\s\S]*?\*\//g, ""), /transition|animation/);
    assert.match(block, /@media \(forced-colors: active\)[\s\S]*?\.pv-md-box/);
    assert.match(block, /\.pv-md-box::before \{ content: ""; position: absolute; inset: -6px; \}/);
    assert.match(block, /\.pv-md-live:focus-visible \{ outline:/);
    assert.match(block, /@media \(max-width: 720px\)[\s\S]*?font-size: 16px/);
    assert.doesNotMatch(css, /pv-note-editor__preview|pv-note-editor__tab\b/, "restos do painel dividido");
});

test("os marcadores escondidos usam display:none (fora da árvore de acessibilidade) e só se mostram no elemento ativo", () => {
    assert.match(css, /\.pv-md-m \{ display: none;/);
    assert.match(css, /\.pv-md-line\.is-active > \.pv-md-m,\s*\.pv-md-i\.is-active > \.pv-md-m \{ display: inline; \}/);
});
