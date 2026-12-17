// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { localizeHtml } from "./helpers/i18n.mjs";
import { createInlineIconSettings } from "../src/popup/inline-icon-settings.js";
import { createSavePromptSettings } from "../src/popup/save-prompt-settings.js";
import { INLINE_ICON_ORIGINS } from "../src/inline/origins.js";
import { SAVE_PROMPT_ORIGINS } from "../src/save-prompt/origins.js";

class Node {
    constructor(tag = "div") { this.tag = tag; this.children = []; this.listeners = {}; this.attributes = {}; this.textContent = ""; this.hidden = false; this.disabled = false; this.checked = false; }
    addEventListener(type, listener) { this.listeners[type] = listener; }
    setAttribute(name, value) { this.attributes[name] = String(value); }
    append(...nodes) { this.children.push(...nodes); }
    replaceChildren() { this.children = []; }
}
const flush = () => new Promise(resolve => setImmediate(resolve));

function harness({ settings = { ok: true, enabled: false, available: true }, setEnabled = { ok: true, state: "ENABLED" }, grant = true, keeps = false } = {}) {
    const calls = [];
    const checkbox = new Node("input");
    const message = new Node("p");
    const request = async (type, fields = {}) => { calls.push(["request", type, fields]); return type === "INLINE_ICON_SETTINGS" ? settings : type === "INLINE_ICON_SET_ENABLED" ? setEnabled : null; };
    const permissions = {
        async request(value) { calls.push(["permissions.request", value]); return grant; },
        async remove(value) { calls.push(["permissions.remove", value]); return true; }
    };
    const controller = createInlineIconSettings({ checkbox, message, request, permissions, keepsPermission: async () => keeps });
    return { calls, checkbox, message, controller, change: async () => { await checkbox.listeners.change(); await flush(); } };
}

test("a opção é desligada por omissão e mostra o estado vindo do worker", async () => {
    const h = harness();
    await h.controller.refresh();
    assert.equal(h.checkbox.checked, false);
    assert.equal(h.checkbox.disabled, false);
    assert.match(h.message.textContent, /Desativado/);
    const on = harness({ settings: { ok: true, enabled: true, available: true } });
    await on.controller.refresh();
    assert.equal(on.checkbox.checked, true);
    assert.match(on.message.textContent, /Ativo/);
});

test("build dormente: indisponível, desativada e nunca pede permissão", async () => {
    const h = harness({ settings: { ok: true, enabled: false, available: false } });
    await h.controller.refresh();
    assert.equal(h.checkbox.disabled, true);
    assert.match(h.message.textContent, /Indisponível nesta versão/);
    assert.equal(h.calls.some(call => call[0].startsWith("permissions")), false);
});

test("MUTATION GUARD: ligar pede primeiro a permissão opcional e só depois regista no worker", async () => {
    const h = harness();
    await h.controller.refresh();
    h.checkbox.checked = true;
    await h.change();
    assert.deepEqual(h.calls.filter(call => call[0] !== "request" || call[1] !== "INLINE_ICON_SETTINGS").map(call => call.slice(0, 2)), [["permissions.request", { origins: [...INLINE_ICON_ORIGINS] }], ["request", "INLINE_ICON_SET_ENABLED"]]);
    assert.deepEqual(h.calls.find(call => call[1] === "INLINE_ICON_SET_ENABLED")[2], { enabled: true });
    assert.equal(h.checkbox.checked, true);
    assert.match(h.message.textContent, /Ativo/);
});

test("permissão recusada: a opção volta a desligada, nada é registado e a explicação é mostrada", async () => {
    const h = harness({ grant: false });
    await h.controller.refresh();
    h.checkbox.checked = true;
    await h.change();
    assert.equal(h.checkbox.checked, false);
    assert.match(h.message.textContent, /Sem a permissão/);
    assert.equal(h.calls.some(call => call[1] === "INLINE_ICON_SET_ENABLED"), false);
    assert.equal(h.calls.some(call => call[0] === "permissions.remove"), false);
});

test("falha no worker depois da permissão: devolve a permissão e desliga", async () => {
    const h = harness({ setEnabled: { ok: true, state: "PERMISSION_MISSING" } });
    await h.controller.refresh();
    h.checkbox.checked = true;
    await h.change();
    assert.equal(h.checkbox.checked, false);
    assert.deepEqual(h.calls.at(-1), ["permissions.remove", { origins: [...INLINE_ICON_ORIGINS] }]);
});

test("desligar remove o registo e devolve a permissão, exceto se o «Guardar password?» a usar", async () => {
    const h = harness({ settings: { ok: true, enabled: true, available: true } });
    await h.controller.refresh();
    h.checkbox.checked = false;
    await h.change();
    assert.deepEqual(h.calls.find(call => call[1] === "INLINE_ICON_SET_ENABLED")[2], { enabled: false });
    assert.equal(h.calls.some(call => call[0] === "permissions.remove"), true);
    const shared = harness({ settings: { ok: true, enabled: true, available: true }, keeps: true });
    await shared.controller.refresh();
    shared.checkbox.checked = false;
    await shared.change();
    assert.equal(shared.calls.some(call => call[0] === "permissions.remove"), false, "a permissão partilhada fica");
});

test("o «Guardar password?» também não devolve a permissão partilhada enquanto o ícone a usa", async () => {
    for (const [keeps, removes] of [[true, false], [false, true]]) {
        const calls = [];
        const checkbox = new Node("input");
        const request = async (type, fields) => { calls.push([type, fields]); return type === "SAVE_PROMPT_SETTINGS" ? { ok: true, enabled: true, available: true, neverSites: [] } : { ok: true, state: "DISABLED" }; };
        const permissions = { async request() { return true; }, async remove() { calls.push(["permissions.remove"]); return true; } };
        const controller = createSavePromptSettings({ checkbox, message: new Node("p"), neverList: new Node("ul"), request, permissions, document: { createElement: tag => new Node(tag) }, keepsPermission: async () => keeps });
        await controller.refresh();
        checkbox.checked = false;
        await checkbox.listeners.change();
        await flush();
        assert.equal(calls.some(call => call[0] === "permissions.remove"), removes);
    }
    assert.deepEqual([...SAVE_PROMPT_ORIGINS].slice(0, 1), [...INLINE_ICON_ORIGINS].slice(0, 1));
});

test("o popup tem a definição, desligada por omissão e com mensagem de estado acessível", async () => {
    const html = localizeHtml(await readFile(new URL("../src/popup/index.html", import.meta.url), "utf8"));
    assert.match(html, /<input id="inline-icon-enabled" type="checkbox" disabled>/);
    assert.match(html, /Mostrar o ícone nos campos de login/);
    assert.match(html, /<p id="inline-icon-message"[^>]*role="status"[^>]*aria-live="polite"/);
});
