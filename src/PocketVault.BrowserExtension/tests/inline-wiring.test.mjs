// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { INLINE_ICON_ORIGINS, INLINE_ICON_SCRIPT_ID, createInlineIconRegistration, createInlinePasswordDelivery } from "../src/worker/inline-icon-wiring.js";

const SERVER = "https://vault.example.test";
const GENERATED = "Synthetic-Generated-1!";

function browser({ granted = false, registered = [] } = {}) {
    const state = { granted, registered: [...registered], calls: [] };
    return {
        state,
        permissions: { async contains(request) { state.calls.push(["contains", request]); return state.granted; } },
        scripting: {
            async getRegisteredContentScripts({ ids }) { return state.registered.filter(script => ids.includes(script.id)); },
            async registerContentScripts(scripts) { state.calls.push(["register", scripts]); state.registered.push(...scripts); },
            async unregisterContentScripts({ ids }) { state.calls.push(["unregister", ids]); state.registered = state.registered.filter(script => !ids.includes(script.id)); }
        }
    };
}

test("origens de desenvolvimento: HTTPS mais loopback, nunca http público nem todos os URLs", () => {
    assert.deepEqual([...INLINE_ICON_ORIGINS], ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"]);
    assert.equal(INLINE_ICON_ORIGINS.some(origin => /^http:\/\/\*|<all_urls>|\*:\/\/|^file:/.test(origin)), false);
});

test("ativar regista um content script de frame de topo, mundo isolado, que exclui o servidor PocketVault", async () => {
    const api = browser({ granted: true });
    const registration = createInlineIconRegistration({ ...api, serverOrigin: SERVER });
    assert.equal(await registration.isEnabled(), false);
    assert.equal(await registration.enable(), "ENABLED");
    const [script] = api.state.registered;
    assert.equal(script.id, INLINE_ICON_SCRIPT_ID);
    assert.deepEqual(script.js, ["save-prompt/form-detection.js", "inline/field-detection.js", "inline/content.js"]);
    assert.deepEqual(script.matches, [...INLINE_ICON_ORIGINS]);
    assert.deepEqual(script.excludeMatches, ["https://vault.example.test:443/*"]);
    assert.equal(script.allFrames, false);
    assert.equal(script.world, "ISOLATED");
    assert.equal(script.runAt, "document_idle");
    assert.equal(await registration.isEnabled(), true);
    assert.equal(await registration.enable(), "ENABLED", "idempotente");
    assert.equal(api.state.registered.length, 1);
    await registration.disable();
    assert.equal(await registration.isEnabled(), false);
});

test("MUTATION GUARD: permissão recusada ou em falta nunca regista o script", async () => {
    const api = browser({ granted: false });
    const registration = createInlineIconRegistration({ ...api, serverOrigin: SERVER });
    assert.equal(await registration.enable(), "PERMISSION_MISSING");
    assert.equal(api.state.registered.length, 0);
    assert.equal(await registration.isEnabled(), false);
});

test("build dormente (sem origens): indisponível e nunca pede nem regista nada", async () => {
    const api = browser({ granted: true });
    const registration = createInlineIconRegistration({ ...api, serverOrigin: SERVER, origins: [] });
    assert.equal(registration.available, false);
    assert.equal(await registration.enable(), "UNAVAILABLE");
    assert.equal(await registration.isEnabled(), false);
    assert.deepEqual(api.state.registered, []);
});

test("permissão revogada: reconcile remove o registo; com permissão mantém-no", async () => {
    const api = browser({ granted: true });
    const registration = createInlineIconRegistration({ ...api, serverOrigin: SERVER });
    await registration.enable();
    await registration.reconcile();
    assert.equal(api.state.registered.length, 1);
    api.state.granted = false;
    await registration.reconcile();
    assert.equal(api.state.registered.length, 0);
    assert.equal(await registration.isEnabled(), false);
});

function deliveryFor({ tab = { id: 7, url: "https://example.com/signup" }, response = { ok: true } } = {}) {
    const sent = [];
    const tabs = { async query() { return [tab]; }, async sendMessage(tabId, message, options) { sent.push({ tabId, message: { ...message }, options }); return response; } };
    return { sent, deliver: createInlinePasswordDelivery({ tabs }) };
}

test("a password gerada só segue para o frame de topo do separador ativo do menu", async () => {
    const { sent, deliver } = deliveryFor();
    assert.deepEqual(await deliver({ tabId: 7, password: GENERATED }), { state: "FILLED" });
    assert.deepEqual(sent.map(item => [item.tabId, item.message.type, item.options]), [[7, "INLINE_APPLY_PASSWORD", { frameId: 0 }]]);
});

test("ADR-0107 B2: a entrega fixa o documento de topo que reivindicou o menu", async () => {
    const { sent, deliver } = deliveryFor();
    await deliver({ tabId: 7, password: GENERATED, documentId: "doc-top" });
    assert.deepEqual(sent[0].options, { frameId: 0, documentId: "doc-top" });
});

test("MUTATION GUARD: separador diferente do ativo, URL insegura ou password fora de limites nunca entregam", async () => {
    for (const [options, state] of [
        [{ tab: { id: 8, url: "https://example.com/" } }, "UNSUPPORTED_PAGE"],
        [{ tab: { id: 7, url: "http://example.com/" } }, "UNSUPPORTED_PAGE"],
        [{ tab: { id: 7, url: "https://u:p@example.com/" } }, "UNSUPPORTED_PAGE"],
        [{ tab: { id: 7, url: "chrome://settings" } }, "UNSUPPORTED_PAGE"]
    ]) {
        const { sent, deliver } = deliveryFor(options);
        assert.equal((await deliver({ tabId: 7, password: GENERATED })).state, state);
        assert.equal(sent.length, 0);
    }
    const { sent, deliver } = deliveryFor();
    for (const password of ["curta", "x".repeat(65), undefined, 7]) assert.equal((await deliver({ tabId: 7, password })).state, "STALE");
    assert.equal((await deliver({ tabId: "7", password: GENERATED })).state, "STALE");
    assert.equal(sent.length, 0);
    const loopback = deliveryFor({ tab: { id: 7, url: "http://127.0.0.1:8080/x" } });
    assert.equal((await loopback.deliver({ tabId: 7, password: GENERATED })).state, "FILLED", "loopback de ensaio");
});

test("sem formulário aberto o content script recusa e a falha de envio é estável", async () => {
    assert.equal((await deliveryFor({ response: { ok: false } }).deliver({ tabId: 7, password: GENERATED })).state, "NO_FORM");
    const failing = createInlinePasswordDelivery({ tabs: { async query() { return [{ id: 7, url: "https://example.com/" }]; }, async sendMessage() { throw new Error("sem receptor"); } } });
    assert.deepEqual(await failing({ tabId: 7, password: GENERATED }), { state: "STALE" });
});
