// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createAutofillVaultOperations } from "../src/offscreen/autofill-operations.js";
import { createOffscreenMessageRouter } from "../src/offscreen/message-router.js";
import { createOffscreenSessionHandlers } from "../src/offscreen/handlers.js";
import { validatePopupMessage, validateWorkerMessage } from "../src/protocol/validate-message.js";

const entryId = "123e4567-e89b-12d3-a456-426614174000";
const encoded = value => btoa(value).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");
const SECRET = "Synthetic-Secret-1";
const runtime = { id: "ext-id", getURL: path => `chrome-extension://ext-id/${path}` };
const worker = { id: "ext-id", url: "chrome-extension://ext-id/worker/index.js" };
const popup = { id: "ext-id", url: "chrome-extension://ext-id/popup/index.html" };

function session(entry) {
    return { isUnlocked: true, async decryptEntry() { return { notes: "private", tags: [], ...entry }; }, lock() {} };
}

test("comparison returns only booleans for exact-host entries, never passwords", async () => {
    const operations = createAutofillVaultOperations({ session: session({ name: "Example", username: "ana", password: "Old-Synthetic", url: "https://login.example.com/" }), getGeneration: () => 3 });
    const request = { generation: 3, pageUrl: "https://login.example.com/signin", entries: [{ entryId, envelope: encoded("opaque") }], username: "ana", password: SECRET };
    const result = await operations.compareSaveCandidate(request);
    assert.deepEqual(result, [{ entryId, name: "Example", sameUsername: true, samePassword: false }]);
    assert.equal(JSON.stringify(result).includes("Old-Synthetic"), false);
    assert.equal(JSON.stringify(result).includes(SECRET), false);
    const other = await operations.compareSaveCandidate({ ...request, pageUrl: "https://www.example.com/" });
    assert.deepEqual(other, [], "subdomínio diferente não conta");
});

test("comparison detects identical saved credentials", async () => {
    const operations = createAutofillVaultOperations({ session: session({ name: "Example", username: "ana", password: SECRET, url: "https://login.example.com/" }), getGeneration: () => 3 });
    const result = await operations.compareSaveCandidate({ generation: 3, pageUrl: "https://login.example.com/", entries: [{ entryId, envelope: encoded("opaque") }], username: "ana", password: SECRET });
    assert.deepEqual(result, [{ entryId, name: "Example", sameUsername: true, samePassword: true }]);
});

test("protocol accepts COMPARE_SAVE_CANDIDATE only from the worker with a bounded shape", () => {
    const message = { protocolVersion: 1, requestId: "req-1", type: "COMPARE_SAVE_CANDIDATE", generation: 3, vaultId: "vault-1", pageUrl: "https://login.example.com/", entries: [{ entryId, envelope: encoded("opaque") }], username: "ana", password: SECRET };
    assert.ok(validateWorkerMessage(message, worker, runtime));
    assert.equal(validateWorkerMessage(message, popup, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, password: "" }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, password: "x".repeat(4097) }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, username: 7 }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, pageUrl: "http://login.example.com/" }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, extra: 1 }, worker, runtime), null);
});

test("offscreen router answers comparisons for the selected vault only", async () => {
    let generation = 3;
    const autofill = createAutofillVaultOperations({ session: session({ name: "Example", username: "ana", password: "Old", url: "https://login.example.com/" }), getGeneration: () => generation });
    const handlers = createOffscreenSessionHandlers({ session: { getVaultId: () => "vault-1", adoptGeneration: () => true }, setGeneration: value => { generation = value; }, autofill });
    const route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => generation });
    const base = { protocolVersion: 1, type: "COMPARE_SAVE_CANDIDATE", generation: 3, pageUrl: "https://login.example.com/", entries: [{ entryId, envelope: encoded("opaque") }], username: "ana", password: SECRET };
    const ok = await route({ ...base, requestId: "r1", vaultId: "vault-1" }, worker);
    assert.equal(ok.type, "SAVE_CANDIDATE_COMPARISON");
    assert.deepEqual(ok.matches, [{ entryId, name: "Example", sameUsername: true, samePassword: false }]);
    const wrongVault = await route({ ...base, requestId: "r2", vaultId: "vault-2" }, worker);
    assert.equal(wrongVault.type, "ERROR");
    assert.equal(JSON.stringify(wrongVault).includes(SECRET), false);
});

test("popup settings messages are validated", () => {
    const base = { protocolVersion: 1, requestId: "req-1" };
    assert.ok(validatePopupMessage({ ...base, type: "SAVE_PROMPT_SETTINGS" }, popup, runtime));
    assert.ok(validatePopupMessage({ ...base, type: "SAVE_PROMPT_SET_ENABLED", enabled: true }, popup, runtime));
    assert.equal(validatePopupMessage({ ...base, type: "SAVE_PROMPT_SET_ENABLED", enabled: "yes" }, popup, runtime), null);
    assert.ok(validatePopupMessage({ ...base, type: "SAVE_PROMPT_NEVER_REMOVE", host: "example.com" }, popup, runtime));
    assert.equal(validatePopupMessage({ ...base, type: "SAVE_PROMPT_NEVER_REMOVE", host: "https://example.com/" }, popup, runtime), null);
    assert.equal(validatePopupMessage({ ...base, type: "SAVE_PROMPT_SETTINGS" }, { id: "ext-id", url: "https://evil.example/", tab: { id: 1 } }, runtime), null);
});

function writableSession(previous = null) {
    const sealed = [];
    return {
        sealed, isUnlocked: true, lock() {},
        async decryptEntry() { if (!previous) throw new Error("NO_ENTRY"); return { ...previous, tags: [...previous.tags] }; },
        async encryptEntry(id, entry) { sealed.push({ id: [...id], entry: structuredClone(entry) }); return Uint8Array.from([1, 2, 3, 250]); }
    };
}

test("encryption builds a new entry with the accepted model and a CSPRNG identifier", async () => {
    const session = writableSession();
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 3 });
    const result = await operations.encryptSaveCandidate({ generation: 3, url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" });
    assert.match(result.entryId, /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    assert.equal(result.envelope, "AQID-g");
    assert.equal(JSON.stringify(result).includes(SECRET), false, "a resposta só leva o envelope cifrado");
    assert.deepEqual(session.sealed[0].entry, { id: result.entryId, name: "Example", username: "ana", password: SECRET, url: "https://login.example.com/", notes: "", category: null, tags: [], isFavorite: false });
});

test("update only replaces the password of an entry of the same host and the same username", async () => {
    const previous = { id: entryId, name: "Example", username: "ana", password: "Old-Synthetic", url: "https://login.example.com/", notes: "keep", category: "Work", tags: ["a"], isFavorite: true };
    const session = writableSession(previous);
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 3 });
    const request = { generation: 3, entryId, existingEnvelope: encoded("opaque"), url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" };
    const result = await operations.encryptSaveCandidate(request);
    assert.equal(result.entryId, entryId);
    assert.deepEqual(session.sealed[0].entry, { ...previous, password: SECRET });
    await assert.rejects(operations.encryptSaveCandidate({ ...request, url: "https://evil.example/" }), /NOT_AUTHORIZED/);
    assert.equal(session.sealed.length, 1, "MUTATION GUARD: nunca regrava uma entrada de outro site");
    await assert.rejects(operations.encryptSaveCandidate({ ...request, username: "eve" }), /NOT_AUTHORIZED/);
    assert.equal(session.sealed.length, 1, "MUTATION GUARD (I3): nunca poe a password de outro utilizador numa entrada existente");
});

test("MUTATION GUARD: encryption refuses a locked or stale session", async () => {
    const locked = { ...writableSession(), isUnlocked: false };
    const request = { generation: 3, url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" };
    await assert.rejects(createAutofillVaultOperations({ session: locked, getGeneration: () => 3 }).encryptSaveCandidate(request), /VAULT_LOCKED/);
    assert.equal(locked.sealed.length, 0);
    const stale = writableSession();
    await assert.rejects(createAutofillVaultOperations({ session: stale, getGeneration: () => 4 }).encryptSaveCandidate(request), /OPERATION_STALE/);
    assert.equal(stale.sealed.length, 0);
});

test("protocol bounds ENCRYPT_SAVE_CANDIDATE and refuses non-HTTPS targets other than loopback", () => {
    const message = { protocolVersion: 1, requestId: "req-1", type: "ENCRYPT_SAVE_CANDIDATE", generation: 3, vaultId: "vault-1", url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" };
    assert.ok(validateWorkerMessage(message, worker, runtime));
    assert.ok(validateWorkerMessage({ ...message, url: "http://localhost:8080/" }, worker, runtime));
    assert.ok(validateWorkerMessage({ ...message, entryId, existingEnvelope: encoded("opaque") }, worker, runtime));
    assert.equal(validateWorkerMessage({ ...message, url: "http://login.example.com/" }, worker, runtime), null, "MUTATION GUARD: HTTP fora de loopback");
    assert.equal(validateWorkerMessage({ ...message, url: "https://user:pw@login.example.com/" }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, entryId }, worker, runtime), null, "atualizar exige o envelope existente");
    assert.equal(validateWorkerMessage({ ...message, name: "" }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, password: "" }, worker, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, extra: 1 }, worker, runtime), null);
    assert.equal(validateWorkerMessage(message, popup, runtime), null);
    assert.equal(validateWorkerMessage(message, { id: "ext-id", url: "https://evil.example/", tab: { id: 1 } }, runtime), null);
});

test("offscreen router seals only for the unlocked vault and never echoes the password", async () => {
    let generation = 3;
    const session = writableSession();
    const autofill = createAutofillVaultOperations({ session, getGeneration: () => generation });
    const handlers = createOffscreenSessionHandlers({ session: { getVaultId: () => "vault-1", adoptGeneration: () => true }, setGeneration: value => { generation = value; }, autofill });
    const route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => generation });
    const base = { protocolVersion: 1, type: "ENCRYPT_SAVE_CANDIDATE", generation: 3, url: "https://login.example.com/", name: "Example", username: "ana", password: SECRET, category: "" };
    const ok = await route({ ...base, requestId: "e1", vaultId: "vault-1" }, worker);
    assert.equal(ok.type, "SAVE_CANDIDATE_ENCRYPTED");
    assert.deepEqual(Object.keys(ok).sort(), ["entryId", "envelope", "generation", "protocolVersion", "requestId", "type"]);
    assert.equal(JSON.stringify(ok).includes(SECRET), false);
    const wrongVault = await route({ ...base, requestId: "e2", vaultId: "vault-2" }, worker);
    assert.equal(wrongVault.type, "ERROR");
    assert.equal(session.sealed.length, 1);
    const stale = await route({ ...base, requestId: "e3", vaultId: "vault-1", generation: 2 }, worker);
    assert.equal(stale.ok, false);
});

test("vault status tells the worker which vault is unlocked, and nothing when locked", async () => {
    const generation = 3;
    let vaultId = "0f8fad5b-d9cb-469f-a165-70867728950e";
    const handlers = { GET_VAULT_STATUS: () => ({ state: vaultId ? "UNLOCKED" : "LOCKED", generation, vaultId }) };
    const route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => generation });
    const unlocked = await route({ protocolVersion: 1, requestId: "s1", type: "GET_VAULT_STATUS", generation: 3 }, worker);
    assert.equal(unlocked.vaultId, vaultId);
    vaultId = null;
    const lockedStatus = await route({ protocolVersion: 1, requestId: "s2", type: "GET_VAULT_STATUS", generation: 3 }, worker);
    assert.equal("vaultId" in lockedStatus, false);
});
