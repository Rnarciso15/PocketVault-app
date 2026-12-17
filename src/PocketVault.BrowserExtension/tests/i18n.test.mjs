// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createI18n, loadCatalogue, localizeHtml } from "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile, readdir } from "node:fs/promises";
import { test } from "node:test";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { documentLanguage, localizeDocument, t } from "../src/i18n/i18n.js";
import { accountStatusLabel, vaultStatusLabel } from "../src/popup/status-labels.js";
import { describePrompt, resultMessage } from "../src/save-prompt/bar-model.js";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const LOCALES = ["pt_PT", "en"];
const read = file => readFile(path.join(root, file), "utf8");

async function sourceFiles(directory, extension) {
    const found = [];
    for (const entry of await readdir(path.join(root, directory), { withFileTypes: true })) {
        const relative = `${directory}/${entry.name}`;
        if (entry.isDirectory()) found.push(...await sourceFiles(relative, extension));
        else if (entry.name.endsWith(extension)) found.push(relative);
    }
    return found;
}

// Literais de texto (aspas simples/duplas e partes fixas de template) sem comentários.
function stringLiterals(source) {
    const literals = [];
    let index = 0;
    while (index < source.length) {
        const char = source[index];
        const next = source[index + 1];
        if (char === "/" && next === "/") { while (index < source.length && source[index] !== "\n") index++; continue; }
        if (char === "/" && next === "*") { index = source.indexOf("*/", index + 2); index = index < 0 ? source.length : index + 2; continue; }
        if (char === '"' || char === "'" || char === "`") {
            let value = "";
            index++;
            while (index < source.length && source[index] !== char) {
                if (source[index] === "\\") { value += source[index + 1] ?? ""; index += 2; continue; }
                if (char === "`" && source[index] === "$" && source[index + 1] === "{") {
                    let depth = 1;
                    index += 2;
                    while (index < source.length && depth > 0) { if (source[index] === "{") depth++; else if (source[index] === "}") depth--; index++; }
                    value += " ";
                    continue;
                }
                value += source[index++];
            }
            index++;
            literals.push(value);
            continue;
        }
        index++;
    }
    return literals;
}

test("os dois idiomas têm exatamente as mesmas chaves e os mesmos marcadores", () => {
    const [pt, en] = LOCALES.map(loadCatalogue);
    assert.deepEqual(Object.keys(en).sort(), Object.keys(pt).sort());
    for (const key of Object.keys(pt)) {
        assert.equal(typeof pt[key].message, "string", `${key} (pt_PT)`);
        assert.equal(typeof en[key].message, "string", `${key} (en)`);
        assert.notEqual(pt[key].message, "", `${key} (pt_PT) vazia`);
        assert.notEqual(en[key].message, "", `${key} (en) vazia`);
        assert.deepEqual(Object.keys(en[key].placeholders ?? {}).sort(), Object.keys(pt[key].placeholders ?? {}).sort(), `marcadores de ${key}`);
        assert.deepEqual(en[key].placeholders ?? {}, pt[key].placeholders ?? {}, `conteúdo dos marcadores de ${key}`);
        for (const locale of [pt, en]) {
            const used = [...locale[key].message.matchAll(/\$([A-Z0-9_]+)\$/g)].map(match => match[1].toLowerCase()).sort();
            assert.deepEqual([...new Set(used)], Object.keys(locale[key].placeholders ?? {}).map(name => name.toLowerCase()).sort(), `$MARCADORES$ de ${key}`);
            assert.doesNotMatch(locale[key].message, /[{}]/, `${key}: chavetas por substituir`);
        }
    }
});

test("o tom e o vocabulário pt-PT seguem o glossário (sem «credenciais», «iniciar sessão», formal, «sync»)", () => {
    const pt = loadCatalogue("pt_PT");
    for (const [key, entry] of Object.entries(pt)) {
        assert.doesNotMatch(entry.message, /credencia|iniciar sess|início de sess|palavra-passe|encripta|\bsync\b|\bConfirme\b|\bTente\b|\bvocê\b/i, key);
    }
});

test("as frases em inglês são em-GB (sem grafias americanas comuns) e não têm acentos portugueses", () => {
    const en = loadCatalogue("en");
    for (const [key, entry] of Object.entries(en)) {
        assert.doesNotMatch(entry.message, /[ãõçáéíóúâêôà]/i, key);
        assert.doesNotMatch(entry.message, /\b(authoriz|color|favorit|organiz|center|license\b)/i, key);
    }
});

test("o manifest usa __MSG_*__ existentes, default_locale pt_PT e descrição até 132 caracteres", async () => {
    const manifest = JSON.parse(await read("manifest.json"));
    assert.equal(manifest.default_locale, "pt_PT");
    const keys = [...JSON.stringify(manifest).matchAll(/__MSG_(\w+)__/g)].map(match => match[1]);
    assert.ok(keys.includes("extDescription") && keys.includes("actionTitle"));
    for (const locale of LOCALES) {
        const catalogue = loadCatalogue(locale);
        for (const key of keys) assert.ok(catalogue[key], `${locale}: falta ${key}`);
        assert.ok(catalogue.extDescription.message.length <= 132, `${locale}: descrição demasiado longa`);
    }
});

test("o i18n não pede permissões novas nem relaxa a CSP", async () => {
    const manifest = JSON.parse(await read("manifest.json"));
    assert.deepEqual(manifest.permissions, ["storage", "identity", "offscreen", "activeTab", "scripting"]);
    assert.deepEqual(manifest.optional_permissions, ["clipboardWrite"]);
    assert.doesNotMatch(manifest.content_security_policy.extension_pages, /unsafe-inline|(?<!wasm-)unsafe-eval|\*/);
    const module = await read("src/i18n/i18n.js");
    assert.doesNotMatch(module, /fetch\(|XMLHttpRequest|import\(|eval\(|innerHTML|insertAdjacentHTML/);
});

test("cada chave usada no código e no HTML existe e cada chave existente é usada", async () => {
    const used = new Set(["extDescription", "actionTitle", "documentLang", "barDocTitle"]);
    const files = [...await sourceFiles("src", ".js"), ...await sourceFiles("src", ".html")];
    for (const file of files) {
        const source = await read(file);
        for (const match of source.matchAll(/\bt\(\s*"(\w+)"/g)) used.add(match[1]);
        for (const match of source.matchAll(/data-i18n(?:-[a-z-]+)?="(\w+)"/g)) used.add(match[1]);
        for (const match of source.matchAll(/getMessage\?*\.?\(\s*"(\w+)"/g)) used.add(match[1]);
    }
    for (const match of (await read("manifest.json")).matchAll(/__MSG_(\w+)__/g)) used.add(match[1]);
    // Chaves escolhidas por tabela (status-labels, bar-model).
    for (const file of ["src/popup/status-labels.js", "src/save-prompt/bar-model.js", "src/inline/menu-model.js"]) {
        for (const match of (await read(file)).matchAll(/"((?:account|vault|barResult|inlineFilled)[A-Za-z]*)"/g)) used.add(match[1]);
    }
    for (const locale of LOCALES) {
        const catalogue = loadCatalogue(locale);
        for (const key of used) assert.ok(catalogue[key], `${locale}: falta a chave usada «${key}»`);
        for (const key of Object.keys(catalogue)) assert.ok(used.has(key), `${locale}: chave «${key}» não é usada em lado nenhum`);
    }
});

test("o HTML da extensão não tem texto fixo: só chaves data-i18n* (a marca PocketVault é a exceção)", async () => {
    for (const file of ["src/popup/index.html", "src/save-prompt/bar.html"]) {
        const html = await read(file);
        const text = html.replace(/<script[\s\S]*?<\/script>/g, "").replace(/<[^>]+>/g, " ").replace(/\s+/g, " ").trim();
        const withoutBrand = text.replace(/(?:PocketVault Web|PocketVault|POCKETVAULT|\d+)/g, "").replace(/\s+/g, "");
        assert.equal(withoutBrand, "", `${file}: texto fixo «${text}»`);
        assert.doesNotMatch(html, /\s(?:aria-label|aria-description|title|placeholder|alt)="[^"]*[A-Za-z]/, `${file}: atributo acessível fixo`);
    }
});

test("o código da popup e da barra não tem frases fixas (nada de texto em português nem das mensagens traduzidas)", async () => {
    const translated = new Set(LOCALES.flatMap(locale => Object.values(loadCatalogue(locale)).map(entry => entry.message)).filter(text => text.length >= 5 && text !== "PocketVault"));
    const files = [...await sourceFiles("src/popup", ".js"), ...await sourceFiles("src/save-prompt", ".js"), "src/worker/index.js", "src/worker/message-router.js"]
        .filter(file => !file.endsWith("origins.js"));
    for (const file of files) {
        for (const literal of stringLiterals(await read(file))) {
            assert.ok(!translated.has(literal.trim()), `${file}: texto traduzível fixo «${literal}»`);
            assert.doesNotMatch(literal, /[ãõçáéíóúâêô]/i, `${file}: texto em português fixo «${literal}»`);
            if (/[A-Za-z]{3,}\s+[a-z]{3,}\s+[A-Za-z]{3,}/.test(literal) && !/[#.[\]=:/<>(){}|]/.test(literal)) {
                assert.fail(`${file}: frase fixa «${literal}»`);
            }
        }
    }
});

test("t(): chave em falta devolve a chave e os marcadores são substituídos", () => {
    assert.equal(t("chaveInexistente"), "chaveInexistente");
    assert.equal(t("savedForSubdomain", "exemplo.test"), "Password guardada para exemplo.test; confirma o subdomínio atual.");
    assert.equal(t("confirmFillAria", "a.test", "Nome", "b.test"), "Confirmo o preenchimento em a.test: Nome, guardada para b.test");
});

for (const [locale, expected] of [["pt_PT", { lang: "pt-PT", signedOut: "Sem sessão", locked: "Bloqueado", title: "Guardar password?" }], ["en", { lang: "en-GB", signedOut: "Signed out", locked: "Locked", title: "Save password?" }]]) {
    test(`idioma ${locale}: lang do documento, estados e barra «Guardar password?»`, () => {
        const original = globalThis.chrome;
        globalThis.chrome = { i18n: createI18n(locale) };
        try {
            assert.equal(documentLanguage(), expected.lang);
            assert.equal(accountStatusLabel("SIGNED_OUT"), expected.signedOut);
            assert.equal(vaultStatusLabel("LOCKED"), expected.locked);
            assert.equal(describePrompt({ state: "OFFER", host: "exemplo.test", username: "ana" }).title, expected.title);
            assert.notEqual(resultMessage("SAVED"), resultMessage("FAILED"));
            assert.doesNotMatch(describePrompt({ state: "OFFER", host: "exemplo.test", username: "ana" }).description, /\$|undefined/);
        } finally {
            globalThis.chrome = original;
        }
    });
}

test("localizeDocument preenche texto, aria-label, title e lang a partir do idioma ativo", async () => {
    const make = (attributes, text = "") => {
        const store = new Map(Object.entries(attributes));
        return { textContent: text, getAttribute: name => store.get(name), setAttribute: (name, value) => store.set(name, value), store };
    };
    const heading = make({ "data-i18n": "unlockHeading" });
    const button = make({ "data-i18n-aria-label": "refresh", "data-i18n-title": "settings" });
    const doc = {
        documentElement: { lang: "pt-PT" },
        querySelectorAll: selector => selector === "[data-i18n]" ? [heading] : selector === "[data-i18n-aria-label]" || selector === "[data-i18n-title]" ? [button] : []
    };
    const original = globalThis.chrome;
    try {
        globalThis.chrome = { i18n: createI18n("en") };
        localizeDocument(doc);
        assert.equal(doc.documentElement.lang, "en-GB");
        assert.equal(heading.textContent, "Unlock to continue");
        assert.equal(button.store.get("aria-label"), "Refresh");
        assert.equal(button.store.get("title"), "Settings");
        globalThis.chrome = { i18n: createI18n("pt_PT") };
        localizeDocument(doc);
        assert.equal(doc.documentElement.lang, "pt-PT");
        assert.equal(heading.textContent, "Desbloqueia para continuar");
    } finally {
        globalThis.chrome = original;
    }
});

test("HTML localizado nos dois idiomas tem os mesmos ids e nenhum texto por preencher", async () => {
    for (const file of ["src/popup/index.html", "src/save-prompt/bar.html"]) {
        const raw = await read(file);
        const ids = html => [...html.matchAll(/\sid="([^"]+)"/g)].map(match => match[1]);
        const pt = localizeHtml(raw, "pt_PT");
        const en = localizeHtml(raw, "en");
        assert.deepEqual(ids(en), ids(pt));
        assert.doesNotMatch(pt + en, /data-i18n|\s(?:aria-label|title)=""/);
        assert.notEqual(pt, en);
    }
});

test("o build copia _locales e o módulo i18n para dist", async () => {
    const build = await read("build.mjs");
    assert.match(build, /"_locales"\), path\.join\(outputRoot, "_locales"\)/);
    assert.match(build, /"src\/i18n"\), path\.join\(outputRoot, "i18n"\)/);
});
