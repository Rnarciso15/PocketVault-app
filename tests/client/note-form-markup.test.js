// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
const drawerCss = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/drawer.css", import.meta.url), "utf8");
const editorFiles = await Promise.all(["security/markdown-note-editor.js", "ui/markdown-live-view.js", "ui/markdown-editing.js", "ui/markdown-model.js", "ui/markdown-history.js"]
    .map(name => readFile(new URL(`../../src/PocketVault.Web/Client/${name}`, import.meta.url), "utf8")));

const noteForm = razor.match(/<article[^>]*data-vault-note-form[\s\S]*?<\/article>/)?.[0] ?? "";

test("a barra expõe os comandos de formatação com rótulo, ícone e dica com o atalho", () => {
    assert.ok(noteForm, "Formulário da nota não encontrado");
    for (const kind of ["bold", "italic", "strike", "heading", "bullet", "ordered", "task", "quote", "link", "code", "rule"]) {
        const control = noteForm.match(new RegExp(`<(?:button|select)[^>]*data-vault-note-format="${kind}"[^>]*>`))?.[0];
        assert.ok(control, `Falta data-vault-note-format="${kind}"`);
        assert.match(control, /aria-label="[^"]+"/, `${kind} sem aria-label`);
        assert.match(control, /title="[^"]+"/, `${kind} sem dica`);
    }
    for (const icon of ["bold", "italic", "strikethrough", "list", "list-ordered", "checklist", "quote", "link", "code", "rule", "undo", "redo"])
        assert.match(noteForm, new RegExp(`data-pv-icon="${icon}"`), `ícone ${icon}`);
    for (const [kind, shortcut] of [["bold", "Ctrl\\+B"], ["italic", "Ctrl\\+I"], ["strike", "Ctrl\\+Shift\\+X"], ["bullet", "Ctrl\\+Shift\\+8"], ["ordered", "Ctrl\\+Shift\\+7"], ["task", "Ctrl\\+Shift\\+9"], ["quote", "Ctrl\\+Shift\\+\\."], ["link", "Ctrl\\+K"]])
        assert.match(noteForm, new RegExp(`data-vault-note-format="${kind}"[^>]*title="[^"]*${shortcut}`), `dica de ${kind}`);
});

test("os botões de alternar têm aria-pressed e o nome nunca depende do estado", () => {
    for (const kind of ["bold", "italic", "strike", "inline-code", "bullet", "ordered", "task", "quote", "raw"])
        assert.match(noteForm, new RegExp(`data-markdown-command="${kind}"[^>]*aria-pressed="false"`), `${kind} sem aria-pressed`);
    // O JS só mexe em aria-pressed; nunca reescreve aria-label/título dos comandos (nome constante).
    const shell = editorFiles[0].slice(editorFiles[0].indexOf("export function createMarkdownNoteEditor"));
    assert.doesNotMatch(shell, /setAttribute\("aria-label"|\.title\s*=|setAttribute\("title"/);
});

test("o editor ao vivo é uma caixa de texto multilinha com nome, descrição e ordem de foco normal", () => {
    const live = noteForm.match(/<div[^>]*data-vault-note-live[^>]*>/)?.[0] ?? "";
    assert.ok(live, "falta o painel ao vivo");
    assert.match(live, /role="textbox"/);
    assert.match(live, /aria-multiline="true"/);
    assert.match(live, /aria-labelledby="vault-note-content-label"/);
    assert.match(live, /aria-describedby="[^"]*vault-note-live-help/);
    assert.match(live, /tabindex="0"/);
    assert.match(live, /\shidden[\s>]/, "escondido até o JS confirmar suporte; sem JS fica a textarea");
    assert.match(noteForm, /id="vault-note-content-label"/);
    assert.match(noteForm, /id="vault-note-live-help"/);
    assert.doesNotMatch(noteForm, /tabindex="[1-9]/, "nenhum tabindex positivo");
    assert.doesNotMatch(noteForm, /role="tab"|role="tablist"|data-vault-note-preview|data-vault-note-tab/, "um só painel");
    assert.match(noteForm, /<textarea[^>]*data-vault-note-form-content[^>]*maxlength="262144"/, "a textarea é a rede de segurança");
});

test("o estado vive num único elemento aria-live e Guardar tem ícone e atalho; os anúncios do editor têm o seu", () => {
    assert.match(noteForm, /<p[^>]*data-vault-note-state[^>]*aria-live="polite"/);
    assert.equal((noteForm.match(/data-vault-note-state/g) ?? []).length, 1);
    assert.match(noteForm, /<p[^>]*class="pv-sr-only"[^>]*role="status"[^>]*aria-live="polite"[^>]*data-vault-note-announce/);
    assert.match(client, /"Por guardar"/);
    // «Guardado» vive na região viva do painel de leitura (o formulário fecha ao guardar).
    assert.match(client, /noticeNote\(t\("Nota guardada\."\), true\)/);
    assert.doesNotMatch(client, /noteEditorStatus\.textContent = "Guardado"/);
    assert.match(noteForm, /data-vault-note-form-save[^>]*title="Guardar \(Ctrl\+S\)"/);
    assert.match(noteForm, /data-pv-icon="save"/);
});

test("Ctrl+S / Meta+S guarda só nos modos de nota, sem animação, e escrever «/» no editor não salta para a pesquisa", () => {
    const key = client.match(/function globalKey\(event\) \{([\s\S]*?)\n    \}/)?.[1] ?? "";
    assert.match(key, /\(event\.ctrlKey \|\| event\.metaKey\)[^)]*"s"/i);
    assert.match(key, /mode === "new-note" \|\| mode === "edit-note"/);
    const branch = key.match(/mode === "new-note" \|\| mode === "edit-note"[\s\S]*?\n        \}/)?.[0] ?? "";
    assert.match(branch, /event\.preventDefault\(\)/);
    assert.match(branch, /void submitNote\(\)/);
    assert.doesNotMatch(branch, /motion\./);
    assert.match(key, /isContentEditable === true/, "o editor ao vivo é contenteditable");
});

test("o editor anima só pelo motion injetado e nenhum módulo insere HTML", () => {
    assert.doesNotMatch(client, /from "[^"]*(?:motion|gsap)[^"]*"/);
    assert.match(client, /onModeChange:[^\n]*motion\.enter\(/);
    for (const source of editorFiles) assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|createContextualFragment|DOMParser|execCommand|document\.write/);
    assert.doesNotMatch(client.match(/createMarkdownNoteEditor\(\{[\s\S]*?\}\);/)?.[0] ?? "", /innerHTML/);
    assert.doesNotMatch(drawerCss, /\.pv-md-[^{]*\{[^}]*(?:transition|animation)\s*:/, "o editor não acrescenta movimento próprio");
});
