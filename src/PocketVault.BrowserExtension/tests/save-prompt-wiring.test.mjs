// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import {
    createCandidateLookup, createCredentialWriter, createSavePromptRegistration, SAVE_PROMPT_ORIGINS, SAVE_PROMPT_SCRIPT_ID
} from "../src/worker/save-prompt-wiring.js";
import { createWorkerMessageRouter } from "../src/worker/message-router.js";

const SECRET = "Synthetic-Secret-1";
const VAULT = "0f8fad5b-d9cb-469f-a165-70867728950e";
const ENTRY_A = "00000000-0000-4000-8000-00000000000a";
const ENTRY_B = "00000000-0000-4000-8000-00000000000b";
const SERVER = "https://vault.example.test";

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

test("requested origins are HTTPS plus loopback HTTP only", () => {
    assert.deepEqual([...SAVE_PROMPT_ORIGINS], ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"]);
    assert.equal(SAVE_PROMPT_ORIGINS.some(origin => /^http:\/\/\*|<all_urls>|\*:\/\//.test(origin)), false);
});

test("enabling registers a top-frame, isolated-world script that excludes the PocketVault server", async () => {
    const api = browser({ granted: true });
    const registration = createSavePromptRegistration({ ...api, serverOrigin: SERVER, isWriteAvailable: () => true });
    assert.equal(await registration.isEnabled(), false);
    assert.equal(await registration.enable(), "ENABLED");
    const [script] = api.state.registered;
    assert.equal(script.id, SAVE_PROMPT_SCRIPT_ID);
    assert.deepEqual(script.js, ["save-prompt/form-detection.js", "save-prompt/content.js"]);
    assert.deepEqual(script.matches, [...SAVE_PROMPT_ORIGINS]);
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

test("MUTATION GUARD: never registers without the granted host permission", async () => {
    const api = browser({ granted: false });
    const registration = createSavePromptRegistration({ ...api, serverOrigin: SERVER, isWriteAvailable: () => true });
    assert.equal(await registration.enable(), "PERMISSION_MISSING");
    assert.equal(api.state.registered.length, 0);
});

test("MUTATION GUARD: never registers while the vault cannot be written", async () => {
    const api = browser({ granted: true });
    const registration = createSavePromptRegistration({ ...api, serverOrigin: SERVER, isWriteAvailable: () => false });
    assert.equal(await registration.enable(), "WRITE_UNAVAILABLE");
    assert.equal(api.state.registered.length, 0);
});

test("reconcile removes a stale registration when the permission or the writer is gone", async () => {
    const stale = [{ id: SAVE_PROMPT_SCRIPT_ID }];
    const revoked = browser({ granted: false, registered: stale });
    await createSavePromptRegistration({ ...revoked, serverOrigin: SERVER, isWriteAvailable: () => true }).reconcile();
    assert.equal(revoked.state.registered.length, 0);
    const readOnly = browser({ granted: true, registered: stale });
    await createSavePromptRegistration({ ...readOnly, serverOrigin: SERVER, isWriteAvailable: () => false }).reconcile();
    assert.equal(readOnly.state.registered.length, 0);
    const healthy = browser({ granted: true, registered: stale });
    await createSavePromptRegistration({ ...healthy, serverOrigin: SERVER, isWriteAvailable: () => true }).reconcile();
    assert.equal(healthy.state.registered.length, 1);
});

test("disabling invalidates pending prompts immediately before unregistering the script", async () => {
    const api = browser({ granted: true, registered: [{ id: SAVE_PROMPT_SCRIPT_ID }] });
    const order = [];
    const getRegistered = api.scripting.getRegisteredContentScripts;
    api.scripting.getRegisteredContentScripts = async request => {
        order.push("query");
        return getRegistered(request);
    };
    const unregister = api.scripting.unregisterContentScripts;
    api.scripting.unregisterContentScripts = async request => {
        order.push("unregister");
        return unregister(request);
    };
    const registration = createSavePromptRegistration({
        ...api, serverOrigin: SERVER, isWriteAvailable: () => true, onBeforeDisable: () => order.push("invalidate")
    });

    await registration.disable();

    assert.deepEqual(order, ["query", "invalidate", "unregister"]);
});

function vault(entries) {
    return async (vaultId, after) => {
        assert.equal(vaultId, VAULT);
        const index = after === null ? 0 : entries.findIndex(entry => entry.entryId === after) + 1;
        const entry = entries[index];
        return { entries: entry ? [entry] : [], nextAfter: index + 1 < entries.length ? entry.entryId : null, responseBytes: 10 };
    };
}

test("lookup sends the candidate password only for entries of the same host", async () => {
    const sent = [];
    const lookup = createCandidateLookup({
        listVaultEntryPage: vault([{ entryId: ENTRY_A, envelope: "AAAA" }, { entryId: ENTRY_B, envelope: "BBBB" }]),
        sendOffscreen: async (type, fields) => {
            sent.push({ type, fields: { ...fields } });
            const id = fields.entries[0].entryId;
            if (type === "FIND_MATCHING_ENTRIES") return { type: "MATCHING_ENTRIES", entries: id === ENTRY_B ? [{ entryId: id }] : [] };
            return { type: "SAVE_CANDIDATE_COMPARISON", matches: [{ entryId: id, name: "Example", sameUsername: true, samePassword: false }] };
        }
    });
    const result = await lookup({ vaultId: VAULT, pageUrl: "https://login.example.com/", username: "ana", password: SECRET });
    assert.deepEqual(result.matches, [{ entryId: ENTRY_B, name: "Example", sameUsername: true, samePassword: false, envelope: "BBBB" }]);
    const withPassword = sent.filter(call => JSON.stringify(call).includes(SECRET));
    assert.equal(withPassword.length, 1);
    assert.equal(withPassword[0].type, "COMPARE_SAVE_CANDIDATE");
    assert.equal(withPassword[0].fields.entries[0].entryId, ENTRY_B);
    assert.equal(sent.filter(call => call.type === "FIND_MATCHING_ENTRIES").every(call => call.fields.allowSubdomains === false), true);
});

test("lookup fails closed on a locked offscreen, a page limit or a cursor loop", async () => {
    const entries = [{ entryId: ENTRY_A, envelope: "AAAA" }, { entryId: ENTRY_B, envelope: "BBBB" }];
    const request = { vaultId: VAULT, pageUrl: "https://login.example.com/", username: "ana", password: SECRET };
    await assert.rejects(createCandidateLookup({ listVaultEntryPage: vault(entries), sendOffscreen: async () => ({ ok: false, state: "LOCKED" }) })(request), error => !error.message.includes(SECRET));
    const none = async () => ({ type: "MATCHING_ENTRIES", entries: [] });
    await assert.rejects(createCandidateLookup({ listVaultEntryPage: vault(entries), sendOffscreen: none, maxPages: 1 })(request), /LOOKUP_LIMIT/);
    const loop = async () => ({ entries: [entries[0]], nextAfter: ENTRY_A, responseBytes: 1 });
    await assert.rejects(createCandidateLookup({ listVaultEntryPage: loop, sendOffscreen: none })(request), /INVALID_SERVER_RESPONSE/);
});

test("there is no writer without an upload port (read-only Cloud access)", () => {
    assert.equal(createCredentialWriter({ sendOffscreen: async () => ({}), upload: null }), null);
    assert.equal(createCredentialWriter({ sendOffscreen: async () => ({}) }), null);
});

test("writer encrypts in the offscreen and uploads only the ciphertext", async () => {
    const offscreen = [];
    const uploads = [];
    const writer = createCredentialWriter({
        sendOffscreen: async (type, fields) => { offscreen.push({ type, fields: { ...fields } }); return { type: "SAVE_CANDIDATE_ENCRYPTED", entryId: fields.entryId ?? ENTRY_A, envelope: "Q0lQSEVS" }; },
        upload: async request => { uploads.push({ ...request }); return { ok: true }; }
    });
    const saved = await writer.save({ vaultId: VAULT, entryId: null, existingEnvelope: null, url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" });
    assert.deepEqual(saved, { ok: true });
    assert.equal(offscreen[0].type, "ENCRYPT_SAVE_CANDIDATE");
    assert.equal("entryId" in offscreen[0].fields, false);
    assert.deepEqual(uploads, [{ vaultId: VAULT, entryId: ENTRY_A, envelope: "Q0lQSEVS", update: false }]);
    assert.equal(JSON.stringify(uploads).includes(SECRET), false, "MUTATION GUARD: a password nunca vai para a rede");
    await writer.save({ vaultId: VAULT, entryId: ENTRY_B, existingEnvelope: "BBBB", url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" });
    assert.equal(offscreen[1].fields.existingEnvelope, "BBBB");
    assert.deepEqual(uploads[1], { vaultId: VAULT, entryId: ENTRY_B, envelope: "Q0lQSEVS", update: true, expectedRevision: null });
});

test("writer reports failure without uploading when encryption fails or answers for another entry", async () => {
    const uploads = [];
    const upload = async request => { uploads.push(request); return { ok: true }; };
    const request = { vaultId: VAULT, entryId: ENTRY_B, existingEnvelope: "BBBB", url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" };
    const lockedWriter = createCredentialWriter({ sendOffscreen: async () => ({ ok: false, state: "LOCKED" }), upload });
    assert.deepEqual(await lockedWriter.save(request), { ok: false });
    const confused = createCredentialWriter({ sendOffscreen: async () => ({ type: "SAVE_CANDIDATE_ENCRYPTED", entryId: ENTRY_A, envelope: "Q0lQ" }), upload });
    assert.deepEqual(await confused.save(request), { ok: false });
    assert.equal(uploads.length, 0);
});

const runtime = { id: "ext-id", getURL: path => `chrome-extension://ext-id/${path}` };
const popup = { id: "ext-id", url: runtime.getURL("popup/index.html") };

test("popup settings answers are reduced to validated, non-sensitive fields", async () => {
    const router = createWorkerMessageRouter({
        runtime,
        handlers: {
            SAVE_PROMPT_SETTINGS: async () => ({ enabled: true, available: true, neverSites: ["example.com", 7, "x".repeat(300)], secret: SECRET }),
            SAVE_PROMPT_SET_ENABLED: async message => ({ state: message.enabled ? "ENABLED" : "DISABLED", secret: SECRET }),
            SAVE_PROMPT_NEVER_REMOVE: async () => ({ neverSites: [] })
        }
    });
    const settings = await router({ protocolVersion: 1, requestId: "p1", type: "SAVE_PROMPT_SETTINGS" }, popup);
    assert.deepEqual(settings, { ok: true, requestId: "p1", enabled: true, available: true, neverSites: ["example.com"] });
    const enabled = await router({ protocolVersion: 1, requestId: "p2", type: "SAVE_PROMPT_SET_ENABLED", enabled: true }, popup);
    assert.deepEqual(enabled, { ok: true, requestId: "p2", state: "ENABLED" });
    const fromPage = await router({ protocolVersion: 1, requestId: "p3", type: "SAVE_PROMPT_SET_ENABLED", enabled: true }, { id: "ext-id", url: "https://evil.example/", tab: { id: 1 } });
    assert.equal(fromPage.ok, false, "MUTATION GUARD: uma página não liga a funcionalidade");
});

test("worker composition: save-prompt messages bypass the popup router and lock paths invalidate candidates", async () => {
    const source = await readFile(new URL("../src/worker/index.js", import.meta.url), "utf8");
    assert.match(source, /savePrompt\.handles\(message\)[\s\S]*router\(message, sender\)/);
    assert.match(source, /invalidateGeneration: \(\) => \{[^}]*savePrompt\.invalidate\(\)/);
    assert.match(source, /SESSION_IDLE_EXPIRED[\s\S]*?savePrompt\.invalidate\(\)/);
    assert.match(source, /ENTRY_WRITES_CONFIGURED \? createEntryUpload/, "sem build aprovado não há porta de envio");
    assert.match(source, /credentialWriter !== null && entryWriteAvailable/, "sem scope validado não há captura");
    assert.doesNotMatch(source, /console\./);
    assert.match(source, /isEnabled: \(\) => savePromptRegistration\.isEnabled\(\)/, "I1: o servico consulta o registo real, nao uma copia em memoria");
    assert.match(source, /onBeforeDisable:\s*\(\)\s*=>\s*savePrompt\.invalidate\(\)/, "I1: invalida os pedidos antes de retirar o registo");
});
