// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { localizeHtml } from "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { createSavePromptSettings } from "../src/popup/save-prompt-settings.js";
import { SAVE_PROMPT_ORIGINS } from "../src/save-prompt/origins.js";

class Node {
    constructor(tag = "div") { this.tag = tag; this.children = []; this.listeners = {}; this.attributes = {}; this.textContent = ""; this.hidden = false; this.disabled = false; this.checked = false; }
    addEventListener(type, listener) { this.listeners[type] = listener; }
    setAttribute(name, value) { this.attributes[name] = String(value); }
    append(...nodes) { this.children.push(...nodes); }
    replaceChildren() { this.children = []; }
}
const flush = () => new Promise(resolve => setImmediate(resolve));

function harness({ settings = { ok: true, enabled: false, available: true, neverSites: [] }, setEnabled = { ok: true, state: "ENABLED" }, grant = true } = {}) {
    const calls = [];
    const checkbox = new Node("input");
    const message = new Node("p");
    const neverList = new Node("ul");
    const document = { createElement: tag => new Node(tag) };
    const request = async (type, fields = {}) => {
        calls.push(["request", type, fields]);
        if (type === "SAVE_PROMPT_SETTINGS") return settings;
        if (type === "SAVE_PROMPT_SET_ENABLED") return setEnabled;
        if (type === "SAVE_PROMPT_NEVER_REMOVE") return { ok: true, neverSites: [] };
        return null;
    };
    const permissions = {
        async request(value) { calls.push(["permissions.request", value]); return grant; },
        async remove(value) { calls.push(["permissions.remove", value]); return true; }
    };
    const controller = createSavePromptSettings({ checkbox, message, neverList, request, permissions, document });
    return { calls, checkbox, message, neverList, controller, change: async () => { await checkbox.listeners.change(); await flush(); } };
}

test("indisponível: a opção fica desativada e nunca se pede permissão", async () => {
    const h = harness({ settings: { ok: true, enabled: false, available: false, neverSites: [] } });
    await h.controller.refresh();
    assert.equal(h.checkbox.disabled, true);
    assert.equal(h.checkbox.checked, false);
    assert.match(h.message.textContent, /Indisponível nesta versão/);
    assert.equal(h.calls.some(call => call[0].startsWith("permissions")), false);
});

test("MUTATION GUARD: ativar pede primeiro a permissão opcional exata e só depois ativa no worker", async () => {
    const h = harness();
    await h.controller.refresh();
    h.checkbox.checked = true;
    await h.change();
    assert.deepEqual(h.calls.slice(1).map(call => call[0] === "request" ? call[1] : call[0]), ["permissions.request", "SAVE_PROMPT_SET_ENABLED"]);
    assert.deepEqual(h.calls[1][1], { origins: [...SAVE_PROMPT_ORIGINS] });
    assert.equal(h.checkbox.checked, true);
    assert.match(h.message.textContent, /Ativo/);
});

test("permissão recusada: nada é ativado e a caixa volta a desligada", async () => {
    const h = harness({ grant: false });
    await h.controller.refresh();
    h.checkbox.checked = true;
    await h.change();
    assert.equal(h.calls.some(call => call[1] === "SAVE_PROMPT_SET_ENABLED"), false);
    assert.equal(h.checkbox.checked, false);
    assert.match(h.message.textContent, /Sem a permissão/);
});

test("MUTATION GUARD: se o worker não ativa, a permissão concedida é devolvida", async () => {
    const h = harness({ setEnabled: { ok: true, state: "WRITE_UNAVAILABLE" } });
    await h.controller.refresh();
    h.checkbox.checked = true;
    await h.change();
    assert.equal(h.checkbox.checked, false);
    assert.deepEqual(h.calls.at(-1), ["permissions.remove", { origins: [...SAVE_PROMPT_ORIGINS] }]);
});

test("desativar remove o registo primeiro e depois a permissão", async () => {
    const h = harness({ settings: { ok: true, enabled: true, available: true, neverSites: [] } });
    await h.controller.refresh();
    assert.equal(h.checkbox.checked, true);
    h.checkbox.checked = false;
    await h.change();
    assert.deepEqual(h.calls.slice(1).map(call => call[0] === "request" ? `${call[1]}:${call[2].enabled}` : call[0]), ["SAVE_PROMPT_SET_ENABLED:false", "permissions.remove"]);
    assert.match(h.message.textContent, /Desativado/);
});

test("a lista «Nunca» usa só texto e permite voltar a perguntar", async () => {
    const h = harness({ settings: { ok: true, enabled: true, available: true, neverSites: ["bank.example", "<img src=x>"] } });
    await h.controller.refresh();
    assert.equal(h.neverList.hidden, false);
    const [first, second] = h.neverList.children;
    assert.equal(second.children[0].textContent, "<img src=x>");
    assert.equal(first.children[1].attributes["aria-label"], "Voltar a perguntar em bank.example");
    await first.children[1].listeners.click();
    await flush();
    assert.deepEqual(h.calls.at(-1), ["request", "SAVE_PROMPT_NEVER_REMOVE", { host: "bank.example" }]);
    assert.equal(h.neverList.hidden, true);
});

test("a opção arranca desativada no HTML e o módulo não usa HTML dinâmico nem storage", async () => {
    const html = localizeHtml(await readFile(new URL("../src/popup/index.html", import.meta.url), "utf8"));
    assert.match(html, /<input id="save-prompt-enabled" type="checkbox" role="switch" disabled>/);
    assert.doesNotMatch(html, /\sstyle=/);
    const source = await readFile(new URL("../src/popup/save-prompt-settings.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|localStorage|sessionStorage|chrome\.storage|console\./);
});
