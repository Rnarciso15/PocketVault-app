// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createOffscreenVaultSession } from "../src/offscreen/vault-session.js";
import { readFile } from "node:fs/promises";
import { webcrypto } from "node:crypto";
import { createMasterKeyDeriver } from "../../PocketVault.BrowserCore/src/kdf/argon2id-loader.js";
import { createSyntheticUnlockFixture } from "../../../experiments/PocketVault.ExtensionSpike/src/fixture.js";

function deferred() { let resolve; let reject; const promise = new Promise((a, b) => { resolve = a; reject = b; }); return { promise, resolve, reject }; }
const header = JSON.stringify({ formatVersion: 2, schemaVersion: 1, vaultId: "AAECAwQFBgcICQoLDA0ODw", kdfAlgorithm: 1, kdfMemoryKiB: 65536, kdfIterations: 1, kdfParallelism: 1, salt: "AAECAwQFBgcICQoLDA0ODw", vaultKeyId: "AAECAwQFBgcICQoLDA0ODw", wrappedVaultKey: "AAECAwQFBgcICQoLDA0ODw" });
function serializedFixtureHeader(fixture) { return JSON.stringify({ formatVersion: fixture.header.formatVersion, schemaVersion: fixture.header.schemaVersion,
    vaultId: Buffer.from(fixture.header.vaultId, "hex").toString("base64url"), kdfAlgorithm: fixture.header.kdfAlgorithm,
    kdfMemoryKiB: fixture.header.kdfParameters.memoryKiB, kdfIterations: fixture.header.kdfParameters.iterations,
    kdfParallelism: fixture.header.kdfParameters.parallelism, salt: Buffer.from(fixture.header.salt, "hex").toString("base64url"),
    vaultKeyId: Buffer.from(fixture.header.vaultKeyId, "hex").toString("base64url"), wrappedVaultKey: Buffer.from(fixture.header.wrappedVaultKey, "hex").toString("base64url") }); }

test("session preparation is bounded and matching unlock imports only inside BrowserCore", async () => {
    let clock = 1000;
    let unlocked = false;
    let workerTerminated = false;
    const session = createOffscreenVaultSession({
        now: () => clock,
        setTimeout: () => 1, clearTimeout: () => {},
        createSession: () => ({ get isUnlocked() { return unlocked; }, unlock: async password => { assert.equal(password, "synthetic"); unlocked = true; }, lock: () => { unlocked = false; } }),
        deriveMasterKey: async () => new Uint8Array(32),
        createWorker: () => ({ terminate() { workerTerminated = true; } })
    });
    assert.deepEqual(await session.prepareVaultUnlock({ header, operationId: "operation_1234567890", generation: 3, expiresAt: 61_000 }), { state: "PREPARED" });
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_1234567890", generation: 3 }), { ok: true, state: "UNLOCKED" });
    assert.deepEqual(session.getVaultStatus(), { state: "UNLOCKED", generation: 3 });
    assert.equal(session.isUnlocked, true);
    assert.equal(workerTerminated, false);
    session.dispose();
});

test("unlocked offscreen session delegates entry decryption and denies it after lock", async () => {
    let unlocked = false;
    let calls = 0;
    const session = createOffscreenVaultSession({ setTimeout: () => 1, clearTimeout: () => {},
        createSession: () => ({ get isUnlocked() { return unlocked; }, unlock: async () => { unlocked = true; }, lock() { unlocked = false; },
            async decryptEntry() { calls++; return { name: "Synthetic", username: "ana@example.test", password: "synthetic-only", url: "https://example.test" }; } })
    });
    await session.prepareVaultUnlock({ header, operationId: "operation_entry_decrypt", generation: 0, expiresAt: Date.now() + 60_000 });
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_entry_decrypt", generation: 0 }), { ok: true, state: "UNLOCKED" });
    const entry = await session.decryptEntry(new Uint8Array(16).fill(1), new Uint8Array([1]));
    assert.equal(entry.username, "ana@example.test");
    assert.equal(calls, 1);
    session.lockVault({ generation: 1 });
    await assert.rejects(session.decryptEntry(new Uint8Array(16).fill(1), new Uint8Array([1])), /VAULT_LOCKED/);
    assert.equal(calls, 1);
});

test("lock during entry decryption discards a late result", async () => {
    let unlocked = false;
    let finishDecrypt;
    const session = createOffscreenVaultSession({ setTimeout: () => 1, clearTimeout: () => {},
        createSession: () => ({ get isUnlocked() { return unlocked; }, unlock: async () => { unlocked = true; }, lock() { unlocked = false; },
            decryptEntry: () => new Promise(resolve => { finishDecrypt = resolve; }) })
    });
    await session.prepareVaultUnlock({ header, operationId: "operation_pending_entry", generation: 2, expiresAt: Date.now() + 60_000 });
    await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_pending_entry", generation: 2 });
    const pending = session.decryptEntry(new Uint8Array(16).fill(1), new Uint8Array([1]));
    session.lockVault({ generation: 3 });
    const lateEntry = { name: "Synthetic", username: "ana@example.test", password: "synthetic-only", url: "https://example.test", notes: "synthetic note", category: "Test", tags: ["synthetic"] };
    finishDecrypt(lateEntry);
    await assert.rejects(pending, /OPERATION_STALE/);
    assert.deepEqual(lateEntry, { name: "", username: "", password: "", url: "", notes: "", category: "", tags: [""] });
});

test("BrowserCore Argon2id accepts the frozen synthetic header and rejects a wrong password generically", async () => {
    globalThis.crypto ??= webcrypto;
    const fixture = createSyntheticUnlockFixture();
    const wasmPath = new URL("../../PocketVault.Web/wwwroot/security/argon2id/dist/", import.meta.url);
    const derive = createMasterKeyDeriver(async simd => readFile(new URL(simd ? "simd.wasm" : "no-simd.wasm", wasmPath)));
    const session = createOffscreenVaultSession({ deriveMasterKey: derive, setTimeout: () => 1, clearTimeout: () => {} });
    const serialized = serializedFixtureHeader(fixture);
    assert.deepEqual(await session.prepareVaultUnlock({ header: serialized, operationId: "operation_synthetic_001", generation: 0, expiresAt: Date.now() + 60_000 }), { state: "PREPARED" });
    assert.deepEqual(await session.unlockPreparedVault({ password: fixture.password, operationId: "operation_synthetic_001", generation: 0 }), { ok: true, state: "UNLOCKED" });
    session.lockVault({ generation: 1 });
    assert.deepEqual(await session.prepareVaultUnlock({ header: serialized, operationId: "operation_synthetic_002", generation: 1, expiresAt: Date.now() + 60_000 }), { state: "PREPARED" });
    assert.deepEqual(await session.unlockPreparedVault({ password: "incorrect synthetic password", operationId: "operation_synthetic_002", generation: 1 }), { ok: false, state: "LOCKED" });
    assert.deepEqual(session.getVaultStatus(), { state: "LOCKED", generation: 1 });
    assert.equal(session.isUnlocked, false);
});

test("lock during KDF invalidates generation and delayed completion cannot unlock", async () => {
    globalThis.crypto ??= webcrypto;
    const fixture = createSyntheticUnlockFixture();
    let workerTerminated = false;
    let listener = null;
    const fakeWorker = { addEventListener(type, callback) { if (type === "message") listener = callback; }, postMessage() {}, terminate() { workerTerminated = true; } };
    const session = createOffscreenVaultSession({
        now: () => 100,
        setTimeout: () => 1, clearTimeout: () => {},
        createWorker: () => fakeWorker
    });
    await session.prepareVaultUnlock({ header: serializedFixtureHeader(fixture), operationId: "operation_1234567890", generation: 2, expiresAt: 60_100 });
    const pending = session.unlockPreparedVault({ password: fixture.password, operationId: "operation_1234567890", generation: 2 });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(typeof listener, "function");
    session.lockVault({ generation: 3 });
    assert.equal(workerTerminated, true);
    listener({ data: { requestId: "late-result", result: "PASS", masterKeyBuffer: new Uint8Array(32).buffer } });
    assert.deepEqual(await pending, { ok: false, state: "LOCKED" });
    assert.deepEqual(session.getVaultStatus(), { state: "LOCKED", generation: 3 });
});

test("preparation expiry and vault replacement fail closed", async () => {
    let clock = 100;
    const session = createOffscreenVaultSession({ now: () => clock, setTimeout: () => 1, clearTimeout: () => {}, deriveMasterKey: async () => new Uint8Array(32) });
    await session.prepareVaultUnlock({ header, operationId: "operation_1234567890", generation: 0, expiresAt: 60_100 });
    await session.prepareVaultUnlock({ header, operationId: "operation_abcdefghijkl", generation: 1, expiresAt: 60_100 });
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_1234567890", generation: 0 }), { ok: false, state: "LOCKED" });
    clock = 60_100;
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_abcdefghijkl", generation: 1 }), { ok: false, state: "LOCKED" });
});

test("a valid unlock may finish after preparation expiry while generation remains current", async () => {
    let clock = 1_000;
    let unlocked = false;
    const session = createOffscreenVaultSession({ now: () => clock, setTimeout: () => 1, clearTimeout: () => {},
        createSession: () => ({ get isUnlocked() { return unlocked; }, async unlock() { clock = 61_001; unlocked = true; }, lock() { unlocked = false; } })
    });
    await session.prepareVaultUnlock({ header, operationId: "operation_slow_kdf_001", generation: 0, expiresAt: 61_000 });
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_slow_kdf_001", generation: 0 }), { ok: true, state: "UNLOCKED" });
    assert.deepEqual(session.getVaultStatus(), { state: "UNLOCKED", generation: 0 });
});

test("Argon2id worker failure returns only a generic locked result", async () => {
    const fixture = createSyntheticUnlockFixture();
    const session = createOffscreenVaultSession({ setTimeout: () => 1, clearTimeout: () => {}, deriveMasterKey: async () => { throw new Error("synthetic KDF diagnostic"); } });
    await session.prepareVaultUnlock({ header: serializedFixtureHeader(fixture), operationId: "operation_kdf_failure", generation: 0, expiresAt: Date.now() + 60_000 });
    assert.deepEqual(await session.unlockPreparedVault({ password: fixture.password, operationId: "operation_kdf_failure", generation: 0 }), { ok: false, state: "LOCKED" });
    assert.deepEqual(session.getVaultStatus(), { state: "LOCKED", generation: 0 });
});

test("concurrent preparation leaves only the newest vault and generation eligible", async () => {
    const fixture = createSyntheticUnlockFixture();
    const serialized = serializedFixtureHeader(fixture);
    const session = createOffscreenVaultSession({ setTimeout: () => 1, clearTimeout: () => {}, deriveMasterKey: async () => new Uint8Array(32) });
    const first = session.prepareVaultUnlock({ header: serialized, operationId: "operation_concurrent_001", generation: 4, expiresAt: Date.now() + 60_000 });
    const second = session.prepareVaultUnlock({ header: serialized, operationId: "operation_concurrent_002", generation: 5, expiresAt: Date.now() + 60_000 });
    assert.deepEqual(await Promise.all([first, second]), [{ state: "PREPARED" }, { state: "PREPARED" }]);
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_concurrent_001", generation: 4 }), { ok: false, state: "LOCKED" });
    assert.deepEqual(session.getVaultStatus(), { state: "LOCKED", generation: 5 });
});

test("lock deadline is enforced synchronously even when idle timer is late", async () => {
    let clock = 0;
    let unlocked = false;
    const session = createOffscreenVaultSession({ now: () => clock, setTimeout: () => 1, clearTimeout: () => {}, createSession: () => ({ get isUnlocked() { return unlocked; }, unlock: async () => { unlocked = true; }, lock() { unlocked = false; } }) });
    await session.prepareVaultUnlock({ header, operationId: "operation_1234567890", generation: 0, expiresAt: 60_000 });
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_1234567890", generation: 0 }), { ok: true, state: "UNLOCKED" });
    clock = 5 * 60 * 1000;
    assert.deepEqual(session.getVaultStatus(), { state: "LOCKED", generation: 0 });
});

test("idle timer reports expiry to the worker after clearing the volatile session", async () => {
    let clock = 0;
    let fireIdle = null;
    let expiredGeneration = null;
    let unlocked = false;
    const session = createOffscreenVaultSession({ now: () => clock, setTimeout: callback => { fireIdle = callback; return 1; }, clearTimeout: () => {},
        onIdleExpired: value => { expiredGeneration = value; },
        createSession: () => ({ get isUnlocked() { return unlocked; }, unlock: async () => { unlocked = true; }, lock() { unlocked = false; } }) });
    await session.prepareVaultUnlock({ header, operationId: "operation_idle_expire", generation: 7, expiresAt: 60_000 });
    assert.deepEqual(await session.unlockPreparedVault({ password: "synthetic", operationId: "operation_idle_expire", generation: 7 }), { ok: true, state: "UNLOCKED" });
    clock = 5 * 60 * 1000;
    fireIdle();
    assert.equal(expiredGeneration, 7);
    assert.deepEqual(session.getVaultStatus(), { state: "LOCKED", generation: 7 });
});
