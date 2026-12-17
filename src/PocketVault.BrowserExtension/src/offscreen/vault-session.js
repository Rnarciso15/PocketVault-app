// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createBrowserVaultSession } from "../../../PocketVault.BrowserCore/src/sessions/browser-vault-session.js";
import { unlockVaultInBrowser } from "../../../PocketVault.BrowserCore/src/sessions/browser-unlock.js";
import { createMasterKeyDeriver } from "../../../PocketVault.BrowserCore/src/kdf/argon2id-loader.js";

const IDLE_MS = 5 * 60 * 1000;
const TTL_MS = 60_000;

function bytes(value) {
    const binary = atob(value.replace(/-/g, "+").replace(/_/g, "/"));
    return Uint8Array.from(binary, character => character.charCodeAt(0));
}

export function decodeVaultHeader(serialized) {
    const value = JSON.parse(serialized);
    if (!value || typeof value !== "object" || Array.isArray(value)) throw new Error("INVALID_HEADER");
    return {
        formatVersion: value.formatVersion,
        schemaVersion: value.schemaVersion,
        vaultId: bytes(value.vaultId),
        kdfAlgorithm: value.kdfAlgorithm,
        kdfParameters: { memoryKiB: value.kdfMemoryKiB, iterations: value.kdfIterations, parallelism: value.kdfParallelism },
        salt: bytes(value.salt),
        vaultKeyId: bytes(value.vaultKeyId),
        wrappedVaultKey: bytes(value.wrappedVaultKey)
    };
}

export function createOffscreenVaultSession({
    now = Date.now, setTimeout: schedule = globalThis.setTimeout, clearTimeout: cancel = globalThis.clearTimeout,
    WorkerType = globalThis.Worker, runtime = globalThis.chrome?.runtime,
    createSession = options => createBrowserVaultSession(options), createWorker = () => new WorkerType(new URL("./argon2id-worker.js", import.meta.url), { type: "module", name: "pocketvault-argon2id" }),
    deriveMasterKey = null, onIdleExpired = () => {}
} = {}) {
    let generation = 0;
    let current = null;
    let prepared = null;
    let idleDeadline = null;
    let idleTimer = null;
    let preparedTimer = null;
    let pendingWorker = null;
    let operation = 0;
    let activeUnlock = null;
    let activeVaultId = null;

    function identifierToGuid(identifier) {
        const hex = Array.from(identifier, value => value.toString(16).padStart(2, "0")).join("");
        return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
    }

    function clearIdleTimer() { if (idleTimer !== null) cancel(idleTimer); idleTimer = null; }
    function clearPreparedTimer() { if (preparedTimer !== null) cancel(preparedTimer); preparedTimer = null; }
    function stopWorker() { const pending = pendingWorker; pendingWorker = null; if (pending) { try { pending.cancel(); } catch {} } }
    function stop() {
        operation++;
        stopWorker();
        clearIdleTimer();
        clearPreparedTimer();
        idleDeadline = null;
        current?.lock();
        current = null;
        prepared = null;
        activeUnlock = null;
        activeVaultId = null;
    }
    function expireIfNeeded() {
        if (idleDeadline !== null && now() >= idleDeadline) {
            const expiredGeneration = generation;
            stop();
            onIdleExpired(expiredGeneration);
            return true;
        }
        if (prepared && now() >= prepared.expiresAt) { prepared = null; clearPreparedTimer(); return true; }
        return false;
    }
    function scheduleIdle() {
        clearIdleTimer();
        if (idleDeadline === null) return;
        idleTimer = schedule(() => {
            idleTimer = null;
            if (!expireIfNeeded() && idleDeadline !== null) scheduleIdle();
        }, Math.max(0, idleDeadline - now()));
    }
    function workerDeriver() {
        if (deriveMasterKey) return deriveMasterKey;
        return (passwordBytes, salt, kdfParameters) => {
            const worker = createWorker();
            const requestId = crypto.randomUUID();
            return new Promise((resolve, reject) => {
                let settled = false;
                const finish = (callback, value) => {
                    if (settled) return;
                    settled = true;
                    if (pendingWorker?.worker === worker) pendingWorker = null;
                    try { worker.terminate(); } catch {}
                    callback(value);
                };
                pendingWorker = { worker, cancel: () => finish(reject, new Error("KDF_CANCELLED")) };
                worker.addEventListener("message", event => {
                    if (event.data?.requestId !== requestId) return;
                    if (settled) { if (event.data.masterKeyBuffer instanceof ArrayBuffer) new Uint8Array(event.data.masterKeyBuffer).fill(0); return; }
                    if (event.data.result !== "PASS" || !(event.data.masterKeyBuffer instanceof ArrayBuffer)) { finish(reject, new Error("KDF_FAILED")); return; }
                    finish(resolve, new Uint8Array(event.data.masterKeyBuffer));
                });
                worker.addEventListener("error", () => finish(reject, new Error("KDF_FAILED")), { once: true });
                const pass = passwordBytes.slice();
                const saltCopy = salt.slice();
                try { worker.postMessage({ type: "DERIVE_MASTER_KEY", requestId, passwordBytes: pass, salt: saltCopy, kdfParameters: { ...kdfParameters } }, [pass.buffer, saltCopy.buffer]); }
                catch { pass.fill(0); saltCopy.fill(0); finish(reject, new Error("KDF_FAILED")); }
                finally { passwordBytes.fill(0); salt.fill(0); }
            });
        };
    }
    function makeSession() {
        const derive = workerDeriver();
        return createSession({ unlock: (password, header) => unlockVaultInBrowser(password, header, derive), timeoutMinutes: 5, now, setTimeout: schedule, clearTimeout: cancel });
    }
    return Object.freeze({
        async prepareVaultUnlock({ header, operationId, generation: requestedGeneration, expiresAt }) {
            expireIfNeeded();
            if (!Number.isSafeInteger(requestedGeneration) || requestedGeneration < generation || !Number.isSafeInteger(expiresAt) || expiresAt <= now() || expiresAt > now() + TTL_MS) return { state: "LOCKED" };
            stop();
            generation = requestedGeneration;
            try {
                const decoded = decodeVaultHeader(header);
                activeVaultId = identifierToGuid(decoded.vaultId).toLowerCase();
                prepared = { operationId, generation, expiresAt, header: decoded };
                clearPreparedTimer();
                preparedTimer = schedule(() => { preparedTimer = null; expireIfNeeded(); }, Math.max(0, expiresAt - now()));
                return { state: "PREPARED" };
            } catch { prepared = null; return { state: "LOCKED" }; }
        },
        async unlockPreparedVault({ password, operationId, generation: requestedGeneration }) {
            expireIfNeeded();
            const record = prepared;
            if (!record || record.operationId !== operationId || record.generation !== requestedGeneration || requestedGeneration !== generation || now() >= record.expiresAt) return { ok: false, state: "LOCKED" };
            prepared = null;
            clearPreparedTimer();
            const attempt = ++operation;
            activeUnlock = record;
            const session = makeSession();
            current = session;
            let pass = password;
            try {
                await session.unlock(pass, record.header);
                pass = "";
                if (attempt !== operation || current !== session || generation !== requestedGeneration) { session.lock(); return { ok: false, state: "LOCKED" }; }
                idleDeadline = now() + IDLE_MS;
                activeUnlock = null;
                scheduleIdle();
                return { ok: true, state: "UNLOCKED" };
            } catch {
                pass = "";
                if (attempt === operation && current === session) { session.lock(); current = null; }
                if (activeUnlock === record) activeUnlock = null;
                return { ok: false, state: "LOCKED" };
            } finally { pass = ""; stopWorker(); }
        },
        cancelPreparedUnlock({ operationId, generation: requestedGeneration }) {
            const record = prepared ?? activeUnlock;
            if (!record || record.operationId !== operationId || record.generation !== requestedGeneration) return { state: "LOCKED" };
            stop();
            generation = Math.max(generation, requestedGeneration);
            return { state: "LOCKED" };
        },
        lockVault({ generation: requestedGeneration }) {
            if (Number.isSafeInteger(requestedGeneration) && requestedGeneration >= generation) generation = requestedGeneration;
            stop();
            return { state: "LOCKED" };
        },
        getVaultStatus() {
            expireIfNeeded();
            return { state: current?.isUnlocked ? "UNLOCKED" : "LOCKED", generation };
        },
        get isUnlocked() { expireIfNeeded(); return current?.isUnlocked === true; },
        getVaultId() { expireIfNeeded(); return current?.isUnlocked ? activeVaultId : null; },
        async decryptEntry(entryId, envelope) {
            expireIfNeeded();
            const activeSession = current;
            const operationGeneration = generation;
            if (!activeSession?.isUnlocked) throw new Error("VAULT_LOCKED");

            let entry = await activeSession.decryptEntry(entryId, envelope);
            if (current !== activeSession || generation !== operationGeneration || !activeSession.isUnlocked) {
                if (entry && typeof entry === "object") {
                    for (const key of ["name", "username", "password", "url", "notes", "category"]) {
                        if (typeof entry[key] === "string") entry[key] = "";
                    }
                    if (Array.isArray(entry.tags)) entry.tags.fill("");
                }
                entry = null;
                throw new Error("OPERATION_STALE");
            }

            idleDeadline = now() + IDLE_MS;
            scheduleIdle();
            return entry;
        },
        async encryptEntry(entryId, entry) {
            expireIfNeeded();
            const activeSession = current;
            const operationGeneration = generation;
            if (!activeSession?.isUnlocked) throw new Error("VAULT_LOCKED");
            const envelope = await activeSession.encryptEntry(entryId, entry);
            if (current !== activeSession || generation !== operationGeneration || !activeSession.isUnlocked) {
                if (envelope instanceof Uint8Array) envelope.fill(0);
                throw new Error("OPERATION_STALE");
            }
            idleDeadline = now() + IDLE_MS;
            scheduleIdle();
            return envelope;
        },
        adoptGeneration(requestedGeneration) {
            expireIfNeeded();
            if (!Number.isSafeInteger(requestedGeneration) || requestedGeneration < generation || current?.isUnlocked || prepared || activeUnlock) return false;
            generation = requestedGeneration;
            return true;
        },
        recordAuthorizedActivity() {
            expireIfNeeded();
            if (!current?.isUnlocked) return false;
            idleDeadline = now() + IDLE_MS;
            scheduleIdle();
            return true;
        },
        dispose() { stop(); },
        get runtime() { return runtime; }
    });
}
