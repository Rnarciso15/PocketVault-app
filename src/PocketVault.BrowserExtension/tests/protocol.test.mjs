// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { validatePopupMessage, validateWorkerMessage } from "../src/protocol/validate-message.js";
import { createWorkerMessageRouter } from "../src/worker/message-router.js";
import { createOffscreenMessageRouter } from "../src/offscreen/message-router.js";

const extensionId = "abcdefghijklmnopabcdefghijklmnop";
const runtime = { id: extensionId, getURL: (path) => `chrome-extension://${extensionId}/${path}` };
const popupSender = { id: extensionId, url: runtime.getURL("popup/index.html") };
const workerSender = { id: extensionId, url: runtime.getURL("worker/index.js") };
const offscreenSender = { id: extensionId, url: runtime.getURL("offscreen/index.html") };
const popupMessage = (type, extra = {}) => ({ protocolVersion: 1, requestId: "req_01", type, ...extra });

test("popup validator accepts only the exact popup sender and reconstructs allowed fields", () => {
    const validated = validatePopupMessage(popupMessage("GET_STATUS"), popupSender, runtime);
    assert.deepEqual(validated, { protocolVersion: 1, requestId: "req_01", type: "GET_STATUS" });
    assert.equal(validatePopupMessage(popupMessage("GET_STATUS"), { ...popupSender, tab: {} }, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("GET_STATUS"), { ...popupSender, url: "https://evil.test/" }, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("GET_STATUS"), { ...popupSender, id: "external" }, runtime), null);
});

test("popup schemas reject unknown versions, types, extra fields, malformed and oversized values", () => {
    assert.equal(validatePopupMessage({ ...popupMessage("GET_STATUS"), protocolVersion: 2 }, popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("UNKNOWN"), popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("GET_STATUS", { token: "secret" }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("LOCK"), popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("AUTH_LOGOUT"), popupSender, runtime), null);
    assert.deepEqual(validatePopupMessage(popupMessage("AUTH_LOGOUT", { generation: 0 }), popupSender, runtime), { protocolVersion: 1, requestId: "req_01", type: "AUTH_LOGOUT", generation: 0 });
    assert.equal(validatePopupMessage(popupMessage("VAULT_UNLOCK", { vaultId: "x".repeat(129), password: "synthetic" }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("VAULT_UNLOCK", { vaultId: "vault-1", password: "p".repeat(4097) }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("VAULT_UNLOCK", { vaultId: "vault-1", password: ["x"] }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(popupMessage("AUTH_START", { nested: [] }), popupSender, runtime), null);
});

test("subdomain scope is an explicit boolean on both popup and offscreen boundaries", () => {
    const entryId = "123e4567-e89b-12d3-a456-426614174000";
    const popup = { protocolVersion: 1, requestId: "subdomain-scope", type: "FILL_CREDENTIAL", vaultId: "vault-a", entryId,
        allowSubdomains: true };
    assert.equal(validatePopupMessage(popup, popupSender, runtime).allowSubdomains, true);
    assert.equal(validatePopupMessage({ ...popup, allowSubdomains: "true" }, popupSender, runtime), null);

    const offscreen = { protocolVersion: 1, requestId: "subdomain-scope", type: "GET_CREDENTIAL_FOR_FILL", generation: 1,
        vaultId: "vault-a", pageUrl: "https://login.example.com", entryId, envelope: "AA", allowSubdomains: true };
    assert.equal(validateWorkerMessage(offscreen, workerSender, runtime).allowSubdomains, true);
    assert.equal(validateWorkerMessage({ ...offscreen, allowSubdomains: 1 }, workerSender, runtime), null);
});

test("worker schemas accept only allowlisted worker-to-offscreen messages and exact sender", () => {
    const message = { protocolVersion: 1, requestId: "req_02", type: "GET_VAULT_STATUS", generation: 0 };
    assert.deepEqual(validateWorkerMessage(message, workerSender, runtime), message);
    assert.equal(validateWorkerMessage(message, offscreenSender, runtime), null);
    assert.equal(validateWorkerMessage(message, { ...workerSender, url: "chrome-extension://bad/worker/index.js" }, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, target: "https://evil.test" }, offscreenSender, runtime), null);
    assert.equal(validateWorkerMessage({ ...message, generation: -1 }, offscreenSender, runtime), null);
});

test("worker router rejects replay and stale generations before invoking handlers", async () => {
    const calls = [];
    let generation = 0;
    const router = createWorkerMessageRouter({ runtime, getGeneration: () => generation, handlers: { GET_STATUS: (m) => calls.push(m) } });
    const msg = popupMessage("GET_STATUS");
    assert.deepEqual(await router(msg, popupSender), { ok: true, requestId: "req_01" });
    assert.deepEqual(await router(msg, popupSender), { ok: false, requestId: "req_01", error: "INVALID_MESSAGE" });
    generation++;
    assert.deepEqual(await router(popupMessage("GET_STATUS", { generation: 0 }), popupSender), { ok: false, requestId: "req_01", error: "INVALID_MESSAGE" });
    assert.equal(calls.length, 1);
});

test("lock invalidates the generation before the async handler starts", async () => {
    let generation = 4;
    let generationAtHandler = -1;
    const router = createWorkerMessageRouter({
        runtime,
        getGeneration: () => generation,
        invalidateGeneration: () => { generation++; },
        handlers: { LOCK: async () => { generationAtHandler = generation; await Promise.resolve(); return { token: "secret" }; } }
    });
    const response = await router(popupMessage("LOCK", { generation: 4 }), popupSender);
    assert.equal(generationAtHandler, 5);
    assert.deepEqual(response, { ok: true, requestId: "req_01" });
});

test("offscreen router rejects replay and stale generation without exposing handler result", async () => {
    let generation = 2;
    let calls = 0;
    const router = createOffscreenMessageRouter({ runtime, getGeneration: () => generation, handlers: { GET_VAULT_STATUS: () => { calls++; return { token: "must-not-escape", state: "LOCKED" }; } } });
    const msg = { protocolVersion: 1, requestId: "off_01", type: "GET_VAULT_STATUS", generation: 2 };
    assert.deepEqual(await router(msg, workerSender), { protocolVersion: 1, requestId: "off_01", type: "VAULT_STATUS", state: "LOCKED", generation: 2 });
    assert.deepEqual(await router(msg, workerSender), { ok: false, requestId: "off_01", error: "INVALID_MESSAGE" });
    assert.equal(calls, 1);
});

test("offscreen lock adopts the newer generation before awaiting its handler", async () => {
    let generation = 2;
    let generationAtHandler = -1;
    const router = createOffscreenMessageRouter({
        runtime,
        getGeneration: () => generation,
        invalidateGeneration: (next) => { generation = next; },
        handlers: { LOCK_VAULT: async (message) => { generationAtHandler = message.generation; await Promise.resolve(); return {}; } }
    });
    const response = await router({ protocolVersion: 1, requestId: "off_lock", type: "LOCK_VAULT", generation: 3 }, workerSender);
    assert.equal(generationAtHandler, 3);
    assert.deepEqual(response, { protocolVersion: 1, requestId: "off_lock", type: "VAULT_LOCKED", state: "LOCKED", generation: 3 });
});

test("offscreen unlock requires an explicit successful result before reporting unlocked", async () => {
    let generation = 0;
    const createRouter = (result) => createOffscreenMessageRouter({
        runtime,
        now: () => 100,
        getGeneration: () => generation,
        handlers: { PREPARE_VAULT_UNLOCK: async () => ({ ok: true, state: "PREPARED" }), UNLOCK_VAULT: async () => result }
    });
    const run = async (result, id) => {
        const router = createRouter(result);
        const operationId = `operation_${id.padEnd(16, "x")}`;
        await router({ protocolVersion: 1, requestId: `prep_${id}`, type: "PREPARE_VAULT_UNLOCK", generation: 0, operationId, expiresAt: 60_100, vaultId: "vault-1", header: "ciphertext" }, workerSender);
        return router({ protocolVersion: 1, requestId: `unlock_${id}`, type: "UNLOCK_VAULT", generation: 0, operationId, password: "synthetic" }, workerSender);
    };
    const success = await run({ ok: true, state: "UNLOCKED" }, "success");
    assert.deepEqual(success, { protocolVersion: 1, requestId: "unlock_success", type: "VAULT_UNLOCKED", state: "UNLOCKED", generation: 0 });
    const rejected = await run({ ok: false, state: "LOCKED" }, "rejected");
    assert.deepEqual(rejected, { protocolVersion: 1, requestId: "unlock_rejected", type: "ERROR", code: "OPERATION_FAILED", generation: 0 });
    const locked = await run({ state: "LOCKED" }, "locked");
    assert.deepEqual(locked, { protocolVersion: 1, requestId: "unlock_locked", type: "ERROR", code: "OPERATION_FAILED", generation: 0 });
});

test("unlock admitted before preparation expiry may finish after KDF latency unless a lock changes generation", async () => {
    let clock = 1_000;
    const worker = createWorkerMessageRouter({ runtime, now: () => clock, randomBytes: () => new Uint8Array(16).fill(8), getGeneration: () => 0,
        handlers: {
            PREPARE_VAULT_UNLOCK: async message => ({ type: "VAULT_PREPARED", operationId: message.operationId, generation: 0, expiresAt: message.expiresAt }),
            VAULT_UNLOCK: async () => { clock = 61_001; return { ok: true, state: "UNLOCKED" }; }
        }
    });
    const prepared = await worker({ ...popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-1" }), requestId: "slow_kdf_prepare" }, popupSender);
    const workerResult = await worker({ protocolVersion: 1, requestId: "slow_kdf_unlock", type: "VAULT_UNLOCK", operationId: prepared.operationId, generation: 0, password: "synthetic" }, popupSender);
    assert.equal(workerResult.type, "VAULT_UNLOCKED");

    clock = 1_000;
    const offscreen = createOffscreenMessageRouter({ runtime, now: () => clock, getGeneration: () => 0,
        handlers: {
            PREPARE_VAULT_UNLOCK: async () => ({ ok: true, state: "PREPARED" }),
            UNLOCK_VAULT: async () => { clock = 61_001; return { ok: true, state: "UNLOCKED" }; }
        }
    });
    const operationId = "operation_slow_kdf_01";
    await offscreen({ protocolVersion: 1, requestId: "slow_kdf_offscreen_prepare", type: "PREPARE_VAULT_UNLOCK", generation: 0, operationId, expiresAt: 61_000, vaultId: "vault-1", header: "synthetic-header" }, workerSender);
    const offscreenResult = await offscreen({ protocolVersion: 1, requestId: "slow_kdf_offscreen_unlock", type: "UNLOCK_VAULT", generation: 0, operationId, password: "synthetic" }, workerSender);
    assert.equal(offscreenResult.type, "VAULT_UNLOCKED");
});

test("popup preparation contains only vaultId and returns only an offscreen-confirmed operation", async () => {
    const { validatePopupMessage } = await import("../src/protocol/validate-message.js");
    const { createWorkerMessageRouter } = await import("../src/worker/message-router.js");
    const prepare = popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-1" });
    assert.deepEqual(validatePopupMessage(prepare, popupSender, runtime), prepare);
    assert.equal(validatePopupMessage({ ...prepare, password: "synthetic" }, popupSender, runtime), null);
    assert.equal(validatePopupMessage({ ...prepare, header: "ciphertext" }, popupSender, runtime), null);

    const router = createWorkerMessageRouter({
        runtime, now: () => 1_000, randomBytes: () => new Uint8Array(16).fill(7), getGeneration: () => 3,
        handlers: { PREPARE_VAULT_UNLOCK: async (message) => ({ type: "VAULT_PREPARED", operationId: message.operationId, generation: 3, expiresAt: message.expiresAt }) }
    });
    const ack = await router(prepare, popupSender);
    assert.deepEqual(Object.keys(ack).sort(), ["expiresAt", "generation", "ok", "operationId", "requestId", "type"].sort());
    assert.equal(ack.type, "VAULT_PREPARED");
    assert.equal(ack.generation, 3);
    assert.equal(ack.expiresAt, 61_000);
    assert.equal(ack.operationId, "BwcHBwcHBwcHBwcHBwcHBw");
});

test("worker accepts password only for current acknowledged preparation and never returns secrets", async () => {
    let generation = 2;
    const calls = [];
    const router = createWorkerMessageRouter({
        runtime, now: () => 5_000, randomBytes: () => new Uint8Array(16).fill(8), getGeneration: () => generation,
        handlers: {
            PREPARE_VAULT_UNLOCK: async (m) => ({ type: "VAULT_PREPARED", operationId: m.operationId, generation, expiresAt: m.expiresAt }),
            VAULT_UNLOCK: async (m) => { calls.push(m); return { ok: true, state: "UNLOCKED", key: "secret" }; }
        }
    });
    const prep = await router(popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-1" }), popupSender);
    const submitted = { protocolVersion: 1, requestId: "unlock_1", type: "VAULT_UNLOCK", operationId: prep.operationId, generation: prep.generation, password: "synthetic" };
    assert.deepEqual(await router(submitted, popupSender), { ok: true, requestId: "unlock_1", type: "VAULT_UNLOCKED", generation: 2 });
    assert.equal(calls.length, 1);
    assert.equal(JSON.stringify(await router({ ...submitted, requestId: "unlock_2" }, popupSender)).includes("synthetic"), false);
});

test("offscreen prepare ack binds exact operation generation and expiry; cancel and expiry fail closed", async () => {
    let generation = 0;
    let now = 100;
    const router = createOffscreenMessageRouter({ runtime, now: () => now, getGeneration: () => generation,
        handlers: {
            PREPARE_VAULT_UNLOCK: async () => ({ ok: true, state: "PREPARED" }),
            CANCEL_PREPARED_UNLOCK: async () => ({ ok: true, state: "LOCKED" }),
            UNLOCK_VAULT: async () => ({ ok: true, state: "UNLOCKED" })
        }
    });
    const prepare = { protocolVersion: 1, requestId: "off_p1", type: "PREPARE_VAULT_UNLOCK", generation: 0, operationId: "operation_1234567890123456", expiresAt: 60_100, vaultId: "vault-1", header: "ciphertext" };
    assert.deepEqual(await router(prepare, workerSender), { protocolVersion: 1, requestId: "off_p1", type: "VAULT_PREPARED", operationId: prepare.operationId, generation: 0, expiresAt: 60_100 });
    const unlock = { protocolVersion: 1, requestId: "off_u1", type: "UNLOCK_VAULT", generation: 0, operationId: prepare.operationId, password: "synthetic" };
    now = 60_100;
    assert.equal((await router(unlock, workerSender)).ok, false);
});

test("replacement preparation, cancel, lock and delayed responses cannot revive an old operation", async () => {
    let generation = 0;
    let resolveOld;
    const router = createWorkerMessageRouter({
        runtime, now: () => 1_000, randomBytes: (() => { let n = 1; return () => new Uint8Array(16).fill(n++); })(),
        getGeneration: () => generation, invalidateGeneration: () => { generation++; },
        handlers: {
            PREPARE_VAULT_UNLOCK: async (message) => message.vaultId === "vault-a"
                ? new Promise((resolve) => { resolveOld = () => resolve({ type: "VAULT_PREPARED", operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt }); })
                : ({ type: "VAULT_PREPARED", operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt }),
            CANCEL_PREPARED_UNLOCK: async () => ({ ok: true, state: "LOCKED" }),
            VAULT_UNLOCK: async () => ({ ok: true, state: "UNLOCKED" }),
            LOCK: async () => ({})
        }
    });
    const oldPromise = router({ ...popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-a" }), requestId: "replace_a" }, popupSender);
    const latest = await router({ ...popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-b" }), requestId: "replace_b" }, popupSender);
    resolveOld();
    assert.equal((await oldPromise).ok, false);
    assert.equal(latest.type, "VAULT_PREPARED");
    const cancel = await router(popupMessage("CANCEL_PREPARED_UNLOCK", { operationId: latest.operationId, generation: 0 }), popupSender);
    assert.equal(cancel.ok, true);
    assert.equal((await router({ protocolVersion: 1, requestId: "late_unlock", type: "VAULT_UNLOCK", operationId: latest.operationId, generation: 0, password: "synthetic" }, popupSender)).ok, false);

    const pending = await router(popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-c" }), popupSender);
    await router({ ...popupMessage("LOCK", { generation: 0 }), requestId: "replace_lock" }, popupSender);
    const late = await router({ protocolVersion: 1, requestId: "old_generation_unlock", type: "VAULT_UNLOCK", operationId: pending.operationId, generation: 0, password: "synthetic" }, popupSender);
    assert.equal(late.ok, false);
});

test("unlock response arriving after lock is rejected and contains no secret material", async () => {
    let generation = 0;
    let finishUnlock;
    const router = createWorkerMessageRouter({ runtime, now: () => 1_000, randomBytes: () => new Uint8Array(16).fill(9), getGeneration: () => generation, invalidateGeneration: () => { generation++; },
        handlers: {
            PREPARE_VAULT_UNLOCK: async (m) => ({ type: "VAULT_PREPARED", operationId: m.operationId, generation, expiresAt: m.expiresAt }),
            VAULT_UNLOCK: async () => new Promise((resolve) => { finishUnlock = () => resolve({ ok: true, state: "UNLOCKED", plaintext: "sensitive" }); }),
            LOCK: async () => ({})
        }
    });
    const prep = await router({ ...popupMessage("PREPARE_VAULT_UNLOCK", { vaultId: "vault-1" }), requestId: "lateprep" }, popupSender);
    const unlocking = router({ protocolVersion: 1, requestId: "during_unlock", type: "VAULT_UNLOCK", operationId: prep.operationId, generation: 0, password: "synthetic" }, popupSender);
    await router({ ...popupMessage("LOCK", { generation: 0 }), requestId: "latelock" }, popupSender);
    finishUnlock();
    const response = await unlocking;
    assert.equal(response.ok, false);
    assert.equal(JSON.stringify(response).includes("sensitive"), false);
});

test("offscreen cancellation during unlock invalidates the delayed completion", async () => {
    let finishUnlock;
    const router = createOffscreenMessageRouter({ runtime, now: () => 100, getGeneration: () => 0,
        handlers: {
            PREPARE_VAULT_UNLOCK: async () => ({ ok: true, state: "PREPARED" }),
            UNLOCK_VAULT: async () => new Promise((resolve) => { finishUnlock = () => resolve({ ok: true, state: "UNLOCKED", key: "synthetic" }); }),
            CANCEL_PREPARED_UNLOCK: async () => ({ ok: true, state: "LOCKED" })
        }
    });
    const operationId = "operation_cancel_inflight";
    await router({ protocolVersion: 1, requestId: "cancel_prep", type: "PREPARE_VAULT_UNLOCK", generation: 0, operationId, expiresAt: 60_100, vaultId: "vault-1", header: "ciphertext" }, workerSender);
    const unlock = router({ protocolVersion: 1, requestId: "cancel_unlock", type: "UNLOCK_VAULT", generation: 0, operationId, password: "synthetic" }, workerSender);
    const cancel = await router({ protocolVersion: 1, requestId: "cancel_cancel", type: "CANCEL_PREPARED_UNLOCK", generation: 0, operationId }, workerSender);
    assert.equal(cancel.type, "VAULT_LOCKED");
    finishUnlock();
    const late = await unlock;
    assert.equal(late.type, "ERROR");
    assert.equal(JSON.stringify(late).includes("synthetic"), false);
});

test("offscreen accepts only one in-flight unlock for a prepared operation", async () => {
    const finishUnlock = [];
    let unlockCalls = 0;
    const router = createOffscreenMessageRouter({ runtime, now: () => 100, getGeneration: () => 0,
        handlers: {
            PREPARE_VAULT_UNLOCK: async () => ({ ok: true, state: "PREPARED" }),
            UNLOCK_VAULT: async () => {
                unlockCalls++;
                return new Promise((resolve) => { finishUnlock.push(() => resolve({ ok: true, state: "UNLOCKED" })); });
            }
        }
    });
    const operationId = "operation_duplicate_guard";
    await router({ protocolVersion: 1, requestId: "duplicate_prep", type: "PREPARE_VAULT_UNLOCK", generation: 0, operationId, expiresAt: 60_100, vaultId: "vault-1", header: "ciphertext" }, workerSender);
    const first = router({ protocolVersion: 1, requestId: "duplicate_unlock_1", type: "UNLOCK_VAULT", generation: 0, operationId, password: "synthetic" }, workerSender);
    const second = await router({ protocolVersion: 1, requestId: "duplicate_unlock_2", type: "UNLOCK_VAULT", generation: 0, operationId, password: "synthetic" }, workerSender);
    assert.equal(unlockCalls, 1);
    assert.equal(second.ok, false);
    for (const finish of finishUnlock) finish();
    const firstResult = await first;
    assert.equal(firstResult.type, "VAULT_UNLOCKED");
    assert.equal(second.type, undefined);
});
