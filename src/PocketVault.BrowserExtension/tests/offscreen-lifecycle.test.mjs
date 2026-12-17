// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createOffscreenMessageListener, createOffscreenMessageRouter } from "../src/offscreen/message-router.js";
import { createOffscreenSessionHandlers } from "../src/offscreen/handlers.js";
import { createOffscreenClient } from "../src/worker/offscreen-client.js";
import { createWorkerMessageRouter } from "../src/worker/message-router.js";

const id = "abcdefghijklmnopabcdefghijklmnop";
const runtime = { id, getURL: path => `chrome-extension://${id}/${path}` };
const workerSender = { id, url: runtime.getURL("worker/index.js") };
const header = "encrypted-header-synthetic";
const prep = (requestId, generation, operationId = "operation_1234567890") => ({ protocolVersion: 1, requestId, type: "PREPARE_VAULT_UNLOCK", generation, operationId, expiresAt: Date.now() + 60_000, vaultId: "vault-synthetic", header });

test("offscreen runtime listener ignores popup messages so its INVALID_MESSAGE cannot win the worker response race", async () => {
    let routed = 0;
    let responded = false;
    const listener = createOffscreenMessageListener({ runtime, route: async () => { routed++; return { ok: true }; } });
    const result = listener({ protocolVersion: 1, requestId: "popup_request_unique_123", type: "GET_STATUS" },
        { id, url: runtime.getURL("popup/index.html") }, () => { responded = true; });
    assert.equal(result, false);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(routed, 0);
    assert.equal(responded, false);

    let workerResponse;
    const accepted = listener({ protocolVersion: 1, requestId: "worker_request_unique_123", type: "GET_VAULT_STATUS", generation: 0 }, workerSender, value => { workerResponse = value; });
    assert.equal(accepted, true);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(routed, 1);
    assert.deepEqual(workerResponse, { ok: true });
});

test("actual offscreen handlers and router acknowledge a prepared vault", async () => {
    let generation = 0;
    const session = { prepareVaultUnlock: async () => ({ state: "PREPARED" }), getVaultStatus: () => ({ state: "LOCKED", generation }) };
    const handlers = createOffscreenSessionHandlers({ session, setGeneration: value => { generation = value; } });
    const route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => generation, invalidateGeneration: value => { generation = value; } });
    const result = await route(prep("prepare_real_route", 0), workerSender);
    assert.equal(result.type, "VAULT_PREPARED");
});

test("new locked offscreen adopts only the worker generation before prepare; restart can confirm existing state", async () => {
    let contexts = [];
    let workerGeneration = 0;
    let route;
    let offscreenGeneration = 0;
    const session = { state: "LOCKED", prepareVaultUnlock: async () => ({ state: "PREPARED" }), unlockPreparedVault: async () => { session.state = "UNLOCKED"; return { ok: true, state: "UNLOCKED" }; },
        lockVault: () => { session.state = "LOCKED"; return { state: "LOCKED" }; }, getVaultStatus: () => ({ state: session.state, generation: offscreenGeneration }),
        adoptGeneration: value => { if (session.state !== "LOCKED" || value < offscreenGeneration) return false; offscreenGeneration = value; return true; } };
    const makeRoute = () => {
        offscreenGeneration = 0;
        session.state = "LOCKED";
        const handlers = createOffscreenSessionHandlers({ session, setGeneration: value => { offscreenGeneration = value; } });
        route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => offscreenGeneration, invalidateGeneration: value => { offscreenGeneration = value; } });
    };
    makeRoute();
    const runtimeApi = { ...runtime, async getContexts() { return contexts; }, async sendMessage(message) { return route(message, workerSender); } };
    const offscreen = { async createDocument() { contexts = [{ documentUrl: runtime.getURL("offscreen/index.html") }]; makeRoute(); }, async closeDocument() { contexts = []; } };
    const client = createOffscreenClient({ runtime: runtimeApi, offscreen, getGeneration: () => workerGeneration });
    let result = await client.send("PREPARE_VAULT_UNLOCK", { operationId: "operation_1234567890", expiresAt: Date.now() + 60_000, vaultId: "vault-synthetic", header }, { create: true });
    assert.equal(result.type, "VAULT_PREPARED");
    workerGeneration++;
    assert.equal((await client.send("LOCK_VAULT")).type, "VAULT_LOCKED");
    await client.close();
    result = await client.send("PREPARE_VAULT_UNLOCK", { operationId: "operation_abcdefghijkl", expiresAt: Date.now() + 60_000, vaultId: "vault-synthetic", header }, { create: true });
    assert.equal(result.type, "VAULT_PREPARED");
    assert.equal(result.generation, 1);
    const unlocked = await client.send("UNLOCK_VAULT", { operationId: "operation_abcdefghijkl", password: "synthetic" });
    assert.equal(unlocked.type, "VAULT_UNLOCKED");
    let restartedGeneration = 0;
    const restartedWorker = createOffscreenClient({ runtime: runtimeApi, offscreen, getGeneration: () => restartedGeneration });
    const restartedRouter = createWorkerMessageRouter({ runtime, getGeneration: () => restartedGeneration, invalidateGeneration: () => { restartedGeneration++; }, handlers: {
        GET_VAULT_STATUS: async () => {
            const status = await restartedWorker.send("GET_VAULT_STATUS");
            if (status?.type === "VAULT_STATUS" && status.generation >= restartedGeneration) restartedGeneration = status.generation;
            return status;
        }
    } });
    const restartedStatus = await restartedRouter({ protocolVersion: 1, requestId: "popup_status_restart", type: "GET_VAULT_STATUS" }, { id, url: runtime.getURL("popup/index.html") });
    assert.equal(restartedStatus.vaultStatus, "UNLOCKED");
    assert.equal(restartedStatus.generation, 1);
});

test("unlock fails closed if the offscreen dies after preparation", async () => {
    let contexts = [{ documentUrl: runtime.getURL("offscreen/index.html") }];
    let sends = 0;
    const runtimeApi = { ...runtime, async getContexts() { return contexts; }, async sendMessage(message) { sends++; return { type: "VAULT_PREPARED", operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt }; } };
    const client = createOffscreenClient({ runtime: runtimeApi, offscreen: { async createDocument() {}, async closeDocument() {} }, getGeneration: () => 0 });
    const popupSender = { id, url: runtime.getURL("popup/index.html") };
    const router = createWorkerMessageRouter({ runtime, randomBytes: () => new Uint8Array(16).fill(3), handlers: {
        PREPARE_VAULT_UNLOCK: message => client.send("PREPARE_VAULT_UNLOCK", { operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt, vaultId: message.vaultId, header }),
        VAULT_UNLOCK: message => client.send("UNLOCK_VAULT", message)
    } });
    const prepared = await router({ protocolVersion: 1, requestId: "popup_prepare", type: "PREPARE_VAULT_UNLOCK", vaultId: "vault-synthetic" }, popupSender);
    assert.equal(prepared.type, "VAULT_PREPARED");
    const sendsBeforeDeath = sends;
    contexts = [];
    const result = await router({ protocolVersion: 1, requestId: "popup_unlock", type: "VAULT_UNLOCK", generation: prepared.generation, operationId: prepared.operationId, password: "synthetic" }, popupSender);
    assert.deepEqual(result, { ok: false, requestId: "popup_unlock", error: "OPERATION_FAILED" });
    assert.equal(sends, sendsBeforeDeath);
});

test("generation bootstrap rejects stale generations and any unlocked session", async () => {
    let generation = 2;
    let invoked = 0;
    const session = { locked: true, adoptGeneration(value) { invoked++; return this.locked && value >= generation; } };
    const handlers = createOffscreenSessionHandlers({ session, setGeneration: value => { generation = value; } });
    const route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => generation, invalidateGeneration: value => { generation = value; } });
    const stale = await route({ protocolVersion: 1, requestId: "sync_stale", type: "SYNC_LOCKED_GENERATION", generation: 1 }, workerSender);
    assert.equal(stale.error, "INVALID_MESSAGE");
    assert.equal(invoked, 0);
    session.locked = false;
    const unlocked = await route({ protocolVersion: 1, requestId: "sync_unlocked", type: "SYNC_LOCKED_GENERATION", generation: 3 }, workerSender);
    assert.equal(unlocked.error, "INVALID_MESSAGE");
    assert.equal(generation, 2);
});
