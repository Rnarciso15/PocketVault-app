// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile, readdir } from "node:fs/promises";
import test from "node:test";

// Auditoria estática do código que corre em páginas arbitrárias e no iframe do menu (ADR-0107).
const read = name => readFile(new URL(`../src/inline/${name}`, import.meta.url), "utf8");
const files = (await readdir(new URL("../src/inline/", import.meta.url))).filter(name => name.endsWith(".js"));

test("nada em inline/ usa eval, código remoto, HTML dinâmico nem armazenamento", async () => {
    for (const name of files) {
        const source = (await read(name)).replace(/\/\/.*$/gm, "");
        assert.doesNotMatch(source, /\beval\s*\(|new Function|importScripts|innerHTML|outerHTML|insertAdjacentHTML|document\.write|fetch\(|XMLHttpRequest|WebSocket|localStorage|sessionStorage|indexedDB|Math\.random/, name);
        assert.doesNotMatch(source, /import\s*\(/, name);
    }
});

test("o content script só reage a eventos confiáveis, usa shadow DOM fechado e nunca cria <style> nem estilos em linha", async () => {
    const source = await read("content.js");
    assert.match(source, /attachShadow\(\{ mode: "closed" \}\)/);
    assert.doesNotMatch(source, /createElement\("style"\)|setAttribute\("style"|\.style\.cssText|adoptedStyleSheets/);
    for (const listener of ["click", "pointerdown", "keydown"]) assert.match(source, new RegExp(`${listener}[\\s\\S]{0,160}isTrusted`), listener);
    assert.match(source, /event\.source !== menu\.frame\.contentWindow \|\| event\.origin !== extensionOrigin/);
    assert.match(source, /sender\?\.id !== runtime\.id \|\| sender\.tab !== undefined/);
    assert.match(source, /window\.top !== window/);
    assert.match(source, /current\?\.target\.kind === "register"/);
    // Só envia ao worker o que o worker precisa: nenhum valor de campo nem URL (o worker usa o sender).
    assert.doesNotMatch(source, /sendMessage\([^)]*(?:\.value|location|href)/);
    // Só escreve `.value` (a password gerada, com o setter nativo): nunca lê o que o utilizador digitou.
    assert.deepEqual([...source.matchAll(/\.value\b(?!\s*=[^=])/g)].map(match => match[0]), [], "o content script não lê valores de campos");
});

test("o content script e o menu não expõem a password gerada à página (sem postMessage com password)", async () => {
    const menu = await read("menu-controller.js");
    for (const call of menu.matchAll(/postMessage\([^;]*;/g)) assert.doesNotMatch(call[0], /password|suggestion/i);
    const content = await read("content.js");
    // O único postMessage do content script entrega o nonce de abertura ao iframe, dirigido à origem da extensão.
    for (const call of content.matchAll(/postMessage\([^;]*;/g)) assert.doesNotMatch(call[0], /password|suggestion/i);
    assert.match(content, /postMessage\(\{ type: MESSAGE_TYPE, action: "init", nonce \}, extensionOrigin\)/);
});
