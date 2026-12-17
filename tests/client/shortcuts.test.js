// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { isTextEntry, shortcutFor, workspaceShortcutFor, WORKSPACE_SHORTCUT_LABELS } from "../../src/PocketVault.Web/Client/security/vault-page.js";

// Atalhos de uma só tecla do cofre Web (C, U, N). O comportamento com foco, seleção e área de transferência
// está no harness experiments/PocketVault.WebCryptoProof/vault-page-test.mjs; aqui ficam as regras puras da tecla
// e o contrato do markup e do código (nenhum segredo em atributos, um só ponto de leitura, sem movimento).

const read = async path => (await readFile(new URL(path, import.meta.url), "utf8")).replaceAll("\r\n", "\n");
const razor = await read("../../src/PocketVault.Web/Components/Pages/Vault.razor");
const page = await read("../../src/PocketVault.Web/Client/security/vault-page.js");

const key = (name, extra = {}) => ({ key: name, ...extra });

function functionBody(source, name) {
    const start = source.indexOf(`function ${name}(`);
    assert.ok(start >= 0, `${name} não encontrada`);
    const end = source.indexOf("\n    }\n", start);
    return source.slice(start, end);
}

test("C, U e N (qualquer capitalização) são as únicas teclas de atalho", () => {
    assert.equal(shortcutFor(key("c")), "copy-password");
    assert.equal(shortcutFor(key("C")), "copy-password");
    assert.equal(shortcutFor(key("u")), "copy-username");
    assert.equal(shortcutFor(key("U")), "copy-username");
    assert.equal(shortcutFor(key("n")), "new-entry");
    assert.equal(shortcutFor(key("N")), "new-entry");
    for (const other of ["a", "x", "/", "Enter", " ", "ArrowDown", "Escape", "F2", "Dead", "ç", "cc", ""]) assert.equal(shortcutFor(key(other)), null, `«${other}» não é atalho`);
    assert.equal(shortcutFor(undefined), null);
    assert.equal(shortcutFor({}), null);
});

test("modificadores do browser, composição, repetição e eventos já tratados nunca disparam o atalho", () => {
    const blocked = [
        { ctrlKey: true }, { altKey: true }, { metaKey: true }, { shiftKey: true },
        { ctrlKey: true, altKey: true }, // AltGr no Windows chega como Ctrl+Alt
        { ctrlKey: true, shiftKey: true }, // Ctrl+Shift+C é o Inspecionar do browser
        { isComposing: true }, { keyCode: 229 }, { repeat: true }, { defaultPrevented: true }
    ];
    for (const extra of blocked) for (const name of ["c", "u", "n"]) assert.equal(shortcutFor(key(name, extra)), null, `${name} com ${JSON.stringify(extra)}`);
});

test("campos de texto e editáveis são reconhecidos; botões não", () => {
    for (const tagName of ["INPUT", "TEXTAREA", "SELECT"]) assert.equal(isTextEntry({ tagName }), true, tagName);
    assert.equal(isTextEntry({ tagName: "DIV", isContentEditable: true }), true);
    for (const role of ["textbox", "searchbox", "combobox"]) assert.equal(isTextEntry({ tagName: "DIV", getAttribute: name => (name === "role" ? role : null) }), true, role);
    assert.equal(isTextEntry({ tagName: "BUTTON", getAttribute: () => null }), false);
    assert.equal(isTextEntry({ tagName: "BUTTON", getAttribute: name => (name === "role" ? "option" : null) }), false);
    assert.equal(isTextEntry(null), false);
    assert.equal(isTextEntry(undefined), false);
});

test("os botões de copiar e de nova password anunciam o atalho em aria-keyshortcuts e no title", () => {
    const button = attribute => razor.split("\n").find(line => line.includes("<button") && line.includes(attribute));
    const password = button("data-vault-copy-password");
    assert.match(password, /aria-keyshortcuts="C"/);
    assert.match(password, /aria-label="Copiar a palavra-passe"/);
    assert.match(password, /title="Copiar a palavra-passe \(C\)"/);
    const user = button("data-vault-copy-username");
    assert.match(user, /aria-keyshortcuts="U"/);
    assert.match(user, /aria-label="Copiar o utilizador"/);
    assert.match(user, /title="Copiar o utilizador \(U\)"/);
    const create = button("data-vault-new");
    assert.match(create, /aria-keyshortcuts="N Alt\+Shift\+P"/);
    assert.match(create, /title="Nova palavra-passe \(N na lista; Alt \+ Shift \+ P\)"/);
});

test("aria-keyshortcuts só contém teclas literais, nunca valores do cofre", () => {
    const declared = [...razor.matchAll(/aria-keyshortcuts="([^"]*)"/g)].map(match => match[1]);
    assert.ok(declared.length >= 4);
    for (const value of declared) assert.match(value, /^(Control\+S|Control\+K|Alt\+Shift\+L|N Alt\+Shift\+P|C|U|N)$/, value);
    // No código só se escrevem com literais, e nunca perto de dados de entradas.
    for (const line of page.split("\n").filter(text => text.includes("aria-keyshortcuts") || /\.title\s*=|setAttribute\("title"/.test(text))) {
        assert.doesNotMatch(line, /\b(selectedEntry|entry|item)\b\s*[.?]/, line.trim());
        assert.doesNotMatch(line, /\.(password|username)\b/, line.trim());
    }
});

test("a tecla chega ao mesmo caminho de cópia: um só ponto de leitura do segredo e uma só escrita no clipboard", () => {
    assert.equal(page.match(/\.writeText\(/g)?.length, 1, "uma só escrita na área de transferência");
    const calls = page.match(/\bcopyValue\(/g)?.length;
    assert.equal(calls, 3, "definição, e uma chamada por campo dentro de copySelected");
    const copySelected = functionBody(page, "copySelected");
    assert.match(copySelected, /selectedEntry/);
    // Os cliques dos botões e as teclas chamam a mesma função.
    assert.match(page, /e\.copyUser\.addEventListener\("click", \(\) => void copySelected\("username"\)\)/);
    assert.match(page, /e\.copyPassword\.addEventListener\("click", \(\) => void copySelected\("password"\)\)/);
});

test("o tratamento da tecla não lê segredos, não escreve no clipboard e não usa movimento", () => {
    for (const name of ["shortcutKey", "entryShortcut", "newEntryShortcut"]) {
        const body = functionBody(page, name);
        assert.doesNotMatch(body, /\.password|\.username|writeText|clipboard|\.value\b|textContent/, name);
        assert.doesNotMatch(body, /motion|\.animate\(|layer\(|leave\(/, `${name} não anima`);
    }
    // Abrir a nova entrada por tecla pede explicitamente à gaveta que não se anime.
    assert.match(functionBody(page, "newEntryShortcut"), /openNewEntry\(\{ animate: false \}\)/);
});

test("a tecla só é ouvida na lista e no detalhe, nunca no documento", () => {
    assert.match(page, /e\.list\.addEventListener\("keydown", listKey\)/);
    const list = functionBody(page, "listKey");
    assert.match(list, /shortcutKey\(event, "list"\)/);
    assert.match(page, /e\.drawer\.addEventListener\("keydown", event => \{[^}]*shortcutKey\(event, "detail"\)/s);
    const global = functionBody(page, "globalKey");
    assert.doesNotMatch(global, /shortcutKey|copySelected|openNewEntry\(/, "os atalhos de uma tecla não vivem no ouvinte global");
});

const alt = (code, extra = {}) => ({ code, altKey: true, shiftKey: true, ...extra });

test("Alt+Shift+P/N/D/G/L são os atalhos de área de trabalho, por event.code (qualquer disposição de teclado)", () => {
    assert.equal(workspaceShortcutFor(alt("KeyP")), "new-entry");
    assert.equal(workspaceShortcutFor(alt("KeyN")), "new-note");
    assert.equal(workspaceShortcutFor(alt("KeyD")), "new-document");
    assert.equal(workspaceShortcutFor(alt("KeyG")), "generate");
    assert.equal(workspaceShortcutFor(alt("KeyL")), "lock");
    for (const code of ["KeyM", "KeyT", "KeyB", "KeyA", "KeyI", "ArrowUp", "ArrowDown", "Digit1", "Slash", ""]) assert.equal(workspaceShortcutFor(alt(code)), null, code);
});

test("os atalhos de área de trabalho recusam AltGr, Ctrl, Meta, só Alt, só Shift, composição, repetição e eventos tratados", () => {
    for (const extra of [{ ctrlKey: true }, { metaKey: true }, { altKey: false }, { shiftKey: false }, { isComposing: true }, { keyCode: 229 }, { repeat: true }, { defaultPrevented: true }])
        assert.equal(workspaceShortcutFor(alt("KeyP", extra)), null, JSON.stringify(extra));
    assert.equal(workspaceShortcutFor(undefined), null);
    assert.equal(workspaceShortcutFor({ key: "p", altKey: true, shiftKey: true }), null); // sem event.code não há atalho
});

test("globalKey só dispara atalhos de área de trabalho fora de campos de texto e de modais, e a pesquisa continua em Ctrl+K", () => {
    const body = functionBody(page, "globalKey");
    assert.match(body, /workspaceShortcutFor\(event\)/);
    assert.match(body, /typing \|\| isTextEntry\(doc\.activeElement\) \|\| doc\.querySelector\("dialog\[open\]"\)/);
    assert.match(body, /event\.ctrlKey \|\| event\.metaKey\) && \(event\.key === "k"/);
    assert.ok(body.indexOf("if (state !== \"unlocked\") return;") >= 0, "só com o cofre desbloqueado");
});

test("as etiquetas dos atalhos usam «Ctrl + K» e «Alt + Shift + X» com espaços e a pesquisa nunca mostra um «K» isolado", () => {
    for (const label of Object.values(WORKSPACE_SHORTCUT_LABELS)) assert.match(label, /^Alt \+ Shift \+ [A-Z]$/);
    assert.match(razor, /<kbd>Ctrl \+ K<\/kbd>/);
    assert.doesNotMatch(razor, /<kbd>K<\/kbd>/);
    assert.doesNotMatch(razor, /<kbd>Ctrl K<\/kbd>/);
});
