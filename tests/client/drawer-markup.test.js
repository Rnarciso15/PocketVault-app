// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
const markdownEditor = await readFile(new URL("../../src/PocketVault.Web/Client/security/markdown-note-editor.js", import.meta.url), "utf8");
const formCss = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/signin.css", import.meta.url), "utf8");
const drawerCss = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/drawer.css", import.meta.url), "utf8");

test("drawer has a focus fallback and each detail view has a programmatic heading", () => {
    assert.match(razor, /<aside[^>]*data-vault-drawer[^>]*aria-label="Detalhe"[^>]*tabindex="-1"/);
    for (const id of ["vault-entry-heading", "vault-note-heading", "vault-document-heading", "pv-entry-form-title", "pv-note-form-title"])
        assert.ok(razor.includes(`id="${id}"`), `Missing drawer heading: ${id}`);
});

test("overlay drawer makes the background inert, traps Tab, and restores focus after closing", () => {
    assert.match(client, /setDrawerModalState\(e\.drawer, \[e\.navLandmark, e\.mainLandmark, \.\.\.root\.querySelectorAll\("\.pv-mobile-nav"\)\], drawerModal/);
    assert.match(client, /if \(drawerModal\) trapDrawerTab\(event, e\.drawer, doc\)/);
    assert.match(client, /restoreDrawerFocus\(origin, e\.search, replacement\)/);
    assert.match(client, /event\.key === "Escape" && root\.dataset\.vaultDetail === "open"/);
    assert.match(client, /const removeDrawerResizeListener = registerDrawerResizeListener\(doc\.defaultView, drawerViewportChanged\)/);
    assert.match(client, /removeDrawerResizeListener\(\)/);
    assert.match(client, /keyboardTarget\?\.removeEventListener\?\.\("keydown", globalKey\)/);
    assert.match(client, /doc\.removeEventListener\?\.\("visibilitychange", pageVisibilityChanged\)/);
    assert.match(client, /autoLock\.dispose\(\)/);
});

test("entry and note forms submit through semantic forms and associate required-field errors", () => {
    for (const [form, field, error] of [
        ["entry", "vault-entry-form-name", "pv-entry-form-error"],
        ["note", "vault-note-form-title", "pv-note-form-error"]
    ]) {
        assert.match(razor, new RegExp(`<form[^>]*data-vault-${form}-form-submit`));
        assert.match(razor, new RegExp(`<input[^>]*id="${field}"`));
        assert.match(razor, new RegExp(`data-vault-${form}-form-error`));
        assert.match(razor, new RegExp(`id="${error}"`));
    }
    assert.match(client, /entryForm\.addEventListener\("submit", event => \{ event\.preventDefault\(\); void submitEntry\(\); \}\)/);
    assert.match(client, /noteForm\.addEventListener\("submit", event => \{ event\.preventDefault\(\); void submitNote\(\); \}\)/);
    assert.match(client, /setAttribute\("aria-invalid", "true"\)/);
    assert.match(client, /setAttribute\("aria-describedby", .*FormError\.id\)/);
    assert.match(formCss, /\.pv-form :is\(input, textarea\)\[aria-invalid="true"\]\s*\{[^}]*border-color:\s*var\(--danger-text\)/);
});

test("note editor keeps Markdown as the encrypted source and clears the draft on drawer close", () => {
    assert.match(razor, /data-vault-note-editor-toolbar[^>]*role="group"/);
    assert.match(razor, /data-vault-note-form-content[^>]*maxlength="262144"/);
    assert.match(razor, /data-vault-note-live[^>]*role="textbox"[^>]*hidden/);
    assert.match(client, /import \{ createMarkdownNoteEditor, renderMarkdownPreview \} from "\.\/markdown-note-editor\.js"/);
    assert.match(client, /function clearDrawer\([\s\S]*?noteEditor\.reset\(\)/);
    assert.match(client, /content: noteEditor\.getValue\(\)/);
    assert.match(client, /session\.encryptNote\(noteId, plain\)/);
});

test("note editing uses an app-sized modal with persistent back, lock, status and save controls", () => {
    assert.match(razor, /class="pv-detail pv-note-editor-screen" data-vault-note-form/);
    assert.match(razor, /data-vault-note-editor-back/);
    assert.match(razor, />Voltar<\/button>/);
    assert.match(razor, /data-vault-note-editor-lock/);
    assert.match(razor, />Bloquear<\/button>/);
    assert.match(razor, /data-vault-note-form-save/);
    assert.match(razor, /data-vault-note-editor-status/);
    assert.match(client, /drawerModal = open && \(root\.dataset\.vaultNoteEditor === "open" \|\| doc\.defaultView/);
    assert.match(client, /noteEditorLock\.addEventListener\("click", lockByUser\)/);
    assert.match(drawerCss, /data-vault-note-editor="open"[\s\S]*?\.pv-rail,[\s\S]*?\.pv-main\s*\{[^}]*display:\s*none/s);
});

test("note editor scroll is confined to its body and list navigation state survives return", () => {
    assert.match(razor, /class="pv-note-editor__content"[^>]*data-vault-note-editor-content/);
    assert.match(drawerCss, /\.pv-note-editor__form\s*\{[^}]*min-height:\s*0/s);
    assert.match(drawerCss, /\.pv-note-editor__content\s*\{[^}]*min-height:\s*0[^}]*overflow:\s*hidden/s);
    assert.match(drawerCss, /\.pv-note-editor__content textarea\s*\{[^}]*overflow-y:\s*auto/s);
    assert.match(razor, /pv-note-editor__header[\s\S]*pv-note-editor__toolbar[\s\S]*pv-note-editor__content/);
    assert.match(razor, /data-vault-note-form-save/);
    assert.match(drawerCss, /\.pv-page\[data-vault-note-editor="open"\] \.pv-drawer\s*\{[^}]*padding:\s*0/s);
    assert.match(drawerCss, /pv-note-editor-screen\s*\{[^}]*env\(safe-area-inset-top\)[^}]*env\(safe-area-inset-right\)[^}]*env\(safe-area-inset-bottom\)[^}]*env\(safe-area-inset-left\)/s);
    const close = client.match(/function closeDrawer\(\) \{([\s\S]*?)\n    \}/)?.[1] ?? "";
    assert.match(close, /clearDrawer\(\);\s*renderList\(\);/);
    assert.doesNotMatch(close, /\b(?:nav|term)\s*=|e\.search\.value\s*=/);
    const lock = client.match(/function locked\(message = "", revoke = true\) \{([\s\S]*?)\n    \}/)?.[1] ?? "";
    assert.match(lock, /clearDrawer\(\)/);
    assert.doesNotMatch(lock, /confirmLeaveDrawer|confirmDiscard/);
});

test("a barra de formatação rola dentro do seu invólucro e o editor ao vivo vem logo a seguir", () => {
    const toolbar = razor.match(/<div class="pv-note-editor__toolbar-shell"[\s\S]*?<\/div>\s*<p[^>]*data-vault-note-toolbar-overflow[\s\S]*?<div class="pv-note-editor__content"/)?.[0] ?? "";
    assert.ok(toolbar, "Expected a toolbar shell with a separate overflow hint");
    assert.match(toolbar, /data-vault-note-editor-toolbar[^>]*tabindex="0"/);
    assert.ok(razor.indexOf("data-vault-note-live") > razor.indexOf("data-vault-note-toolbar-overflow"));
    assert.doesNotMatch(razor, /role="tab"|role="tablist"|data-vault-note-preview|pv-note-editor__mode-row/, "um só painel: sem separadores nem pré-visualização");
    assert.match(drawerCss, /\.pv-note-editor__toolbar-shell\s*\{[^}]*display:\s*flex/s);
    assert.match(drawerCss, /\.pv-note-editor__toolbar\s*\{[^}]*overflow-x:\s*auto/s);
    assert.match(markdownEditor, /toolbar\.addEventListener\("focusin"[\s\S]*?scrollIntoView/);
});

test("note save control exposes clean, pending, busy, and error states accessibly", () => {
    const dirty = client.match(/function refreshNoteDirty\(\) \{([\s\S]*?)\n    \}/)?.[1] ?? "";
    const saveState = client.match(/function updateNoteSaveState\(\) \{([\s\S]*?)\n    \}/)?.[1] ?? "";
    const busy = client.match(/function busyNoteSave\(on\) \{([\s\S]*?)\n    \}/)?.[1] ?? "";
    assert.match(dirty, /updateNoteSaveState\(\)/);
    assert.match(saveState, /noteFormSave\.disabled\s*=\s*savingNote \|\| !dirty/);
    assert.match(saveState, /setAttribute\("aria-busy", String\(savingNote\)\)/);
    assert.match(dirty, /setNoteDirty\(dirty\)/);
    assert.match(client, /function setNoteDirty\(value\) \{[^}]*Por guardar[^}]*Sem alterações por guardar/);
    assert.match(busy, /updateNoteSaveState\(\)/);
    assert.match(busy, /A guardar…/);
    assert.match(client, /e\.noteFormError\.textContent\s*=\s*localMessage/);
    assert.match(client, /async function submitNote\(\{ auto = false \} = \{\}\)\s*\{\s*const editing = mode === "edit-note";\s*if \(state !== "unlocked" \|\| savingNote/);
    assert.match(client, /async function submitNote\(\{ auto = false \} = \{\}\)[\s\S]*?finally\s*\{\s*if \(g === generation\) busyNoteSave\(false\)/);
    assert.match(razor, /data-vault-note-editor-status[^>]*aria-live="polite"/);
});

test("fullscreen note editor centers readable content and keeps every toolbar command reachable on mobile", () => {
    assert.match(razor, /data-vault-note-editor-toolbar[^>]*role="group"[^>]*tabindex="0"/);
    assert.ok((razor.match(/class="pv-note-editor__tool-group" role="group"/g) ?? []).length >= 4);
    assert.match(razor, /data-markdown-command="bold"/);
    assert.match(razor, /data-markdown-command="redo"/);
    assert.match(drawerCss, /pv-note-editor__content > :is\([\s\S]*?width:\s*min\(100%,\s*68rem\)/);
    assert.match(drawerCss, /pv-note-editor__content > :is\([\s\S]*?align-self:\s*center/);
    assert.match(drawerCss, /\.pv-note-editor__toolbar\s*\{[^}]*overflow-x:\s*auto/s);
    assert.match(drawerCss, /@media \(max-width:\s*720px\)[\s\S]*?pv-note-editor__toolbar[\s\S]*?flex-wrap:\s*nowrap/);
    assert.match(drawerCss, /pv-note-editor__save\s*\{[^}]*grid-column:\s*3[^}]*grid-row:\s*1/s);
    assert.match(drawerCss, /pv-note-editor__toolbar-shell :is\(button, select\):hover/);
    assert.match(drawerCss, /pv-note-editor__toolbar-shell :is\(button, select\)\[aria-pressed="true"\]/);
    assert.match(drawerCss, /pv-note-editor__toolbar-shell :is\(button, select\):is\(:disabled, \[aria-disabled="true"\]\)/);
    assert.match(drawerCss, /pv-note-editor__toolbar-shell :is\(button, select\):focus-visible/);
    assert.match(drawerCss, /pv-note-editor__identity input[\s\S]*?background:\s*var\(--surface-1\)/);
});
