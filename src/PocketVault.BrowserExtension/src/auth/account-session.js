// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { normalizeServerOrigin, endpoint } from "./server-origin.js";

const TOKEN_KEY = "accessToken";
const DEADLINE_KEY = "expiresAt";
const SCOPE_KEY = "accessScope";
const VAULT_ID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const MAX_VAULT_API_RESPONSE_BYTES = 1_100_000;
// A vault entry can use the 1 MiB server envelope limit. Its base64url representation plus
// the JSON wrapper fits below this fixed bound, while a page is limited to one entry server-side.
const MAX_VAULT_ENTRY_RESPONSE_BYTES = 1_500_000;

async function readBoundedJson(response, maximumBytes, onBytesRead = null, signal = null) {
    const contentLength = response.headers?.get?.("content-length");
    if (contentLength !== null && contentLength !== undefined
        && (!/^\d+$/.test(contentLength) || Number(contentLength) > maximumBytes)) {
        try { await response.body?.cancel?.(); } catch { /* A resposta permanece recusada. */ }
        throw new Error("INVALID_SERVER_RESPONSE");
    }

    const reader = response.body?.getReader?.();
    if (!reader) throw new Error("INVALID_SERVER_RESPONSE");
    const buffer = new Uint8Array(maximumBytes);
    let total = 0;
    const cancelReader = () => { void Promise.resolve(reader.cancel()).catch(() => {}); };
    signal?.addEventListener("abort", cancelReader, { once: true });
    try {
        while (true) {
            if (signal?.aborted) throw new Error("OPERATION_CANCELLED");
            const { done, value } = await reader.read();
            if (signal?.aborted) throw new Error("OPERATION_CANCELLED");
            if (done) break;
            if (!(value instanceof Uint8Array) || value.byteLength > maximumBytes - total) {
                try { await reader.cancel(); } catch { /* A resposta já está recusada. */ }
                throw new Error("INVALID_SERVER_RESPONSE");
            }
            buffer.set(value, total);
            total += value.byteLength;
            onBytesRead?.(total);
        }

        try {
            const text = new TextDecoder("utf-8", { fatal: true }).decode(buffer.subarray(0, total));
            return JSON.parse(text);
        } catch {
            throw new Error("INVALID_SERVER_RESPONSE");
        }
    } finally {
        signal?.removeEventListener("abort", cancelReader);
        buffer.fill(0);
        try { reader.releaseLock(); } catch { /* O stream pode já estar fechado. */ }
    }
}

export function createAccountSession({ storage, fetch: fetchImpl = globalThis.fetch, now = () => Date.now() }) {
    if (!storage?.session) throw new TypeError("SESSION_STORAGE_UNAVAILABLE");
    const store = storage.session;
    let locked = false;
    let generation = 0;
    let storageQueue = Promise.resolve();

    function enqueueStorageMutation(operation) {
        const result = storageQueue.then(operation, operation);
        storageQueue = result.catch(() => {});
        return result;
    }

    async function clear() {
        locked = true;
        generation++;
        await enqueueStorageMutation(() => store.remove([TOKEN_KEY, DEADLINE_KEY, SCOPE_KEY]));
    }

    return {
        async initialize() {
            locked = false;
            if (typeof store.setAccessLevel !== "function") throw new TypeError("SESSION_ACCESS_CONTROL_UNAVAILABLE");
            await store.setAccessLevel({ accessLevel: "TRUSTED_CONTEXTS" });
            const values = await store.get([TOKEN_KEY, DEADLINE_KEY]);
            if (!validStored(values) || values[DEADLINE_KEY] <= now()) {
                await clear();
                return { status: "SIGNED_OUT" };
            }
            return { status: "AUTHENTICATED", expiresAt: values[DEADLINE_KEY] };
        },
        beginAuthorizationAttempt() {
            return ++generation;
        },
        async storeAccessToken(token, expiresAt, expectedGeneration = generation, scope = "vault.read") {
            if (scope !== "vault.read" && scope !== "vault.read vault.entries.write") throw new TypeError("INVALID_TOKEN_RESPONSE");
            if (typeof token !== "string" || token.length < 1 || token.length > 4096 || !Number.isSafeInteger(expiresAt) || expiresAt <= now()) throw new TypeError("INVALID_TOKEN_RESPONSE");
            if (expectedGeneration !== generation) throw new Error("AUTHORIZATION_CANCELLED");
            return enqueueStorageMutation(async () => {
                if (expectedGeneration !== generation) throw new Error("AUTHORIZATION_CANCELLED");
                await store.set({ [TOKEN_KEY]: token, [DEADLINE_KEY]: expiresAt, ...(scope !== "vault.read" ? { [SCOPE_KEY]: scope } : {}) });
                if (scope === "vault.read") await store.remove([SCOPE_KEY]);
                if (expectedGeneration !== generation) {
                    await store.remove([TOKEN_KEY, DEADLINE_KEY, SCOPE_KEY]);
                    throw new Error("AUTHORIZATION_CANCELLED");
                }
                locked = false;
                return { status: "AUTHENTICATED", expiresAt };
            });
        },
        async getAccessToken() {
            if (locked) return null;
            const values = await store.get([TOKEN_KEY, DEADLINE_KEY]);
            if (locked) return null;
            if (!validStored(values) || values[DEADLINE_KEY] <= now()) {
                await clear();
                return null;
            }
            return values[TOKEN_KEY];
        },
        async getAccessScope() {
            if (locked) return null;
            const values = await store.get([TOKEN_KEY, DEADLINE_KEY, SCOPE_KEY]);
            if (locked || !validStored(values) || values[DEADLINE_KEY] <= now()) return null;
            return values[SCOPE_KEY] === "vault.read vault.entries.write" ? values[SCOPE_KEY] : "vault.read";
        },
        async logout({ revoke = false, serverOrigin } = {}) {
            const captureToken = !locked;
            generation++;
            locked = true;
            let token = null;
            if (captureToken) {
                try {
                    const values = await store.get([TOKEN_KEY, DEADLINE_KEY]);
                    if (validStored(values) && values[DEADLINE_KEY] > now()) token = values[TOKEN_KEY];
                } catch { /* A falha de leitura não pode desfazer o bloqueio local. */ }
            }
            await enqueueStorageMutation(() => store.remove([TOKEN_KEY, DEADLINE_KEY, SCOPE_KEY]));
            if (!revoke || !token) return;
            let url;
            try { url = endpoint(normalizeServerOrigin(serverOrigin), "/connect/revoke"); } catch { return; }
            try {
                void Promise.resolve(fetchImpl(url, { method: "POST", credentials: "omit", cache: "no-store", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ token }) })).catch(() => {});
            } catch { /* Revocation is best effort after local logout. */ }
        },
        async accountStatus() {
            return (await this.getAccessToken()) ? { status: "AUTHENTICATED" } : { status: "SIGNED_OUT" };
        }
    };
}

function validStored(values) {
    return !!values && typeof values[TOKEN_KEY] === "string" && values[TOKEN_KEY].length > 0 && Number.isSafeInteger(values[DEADLINE_KEY]);
}

export function createVaultApi({ account, fetch: fetchImpl = globalThis.fetch, serverOrigin }) {
    const origin = normalizeServerOrigin(serverOrigin);
    const pending = new Set();
    async function authorizedFetch(url, maximumBytes, { signal, onBytesRead } = {}) {
        if (signal?.aborted) throw new Error("OPERATION_CANCELLED");
        const controller = new AbortController();
        const cancel = () => controller.abort();
        pending.add(controller);
        signal?.addEventListener("abort", cancel, { once: true });
        try {
            const token = await account.getAccessToken();
            if (!token) throw new Error("SIGNED_OUT");
            if (controller.signal.aborted) throw new Error("OPERATION_CANCELLED");
            const response = await fetchImpl(url, { method: "GET", credentials: "omit", cache: "no-store", headers: { Authorization: `Bearer ${token}`, Accept: "application/json" }, signal: controller.signal });
            if (response.status === 401) {
                await account.logout();
                throw new Error("UNAUTHORIZED");
            }
            if (!response.ok) throw new Error("SERVER_UNAVAILABLE");
            return await readBoundedJson(response, maximumBytes, onBytesRead, controller.signal);
        } finally {
            signal?.removeEventListener("abort", cancel);
            pending.delete(controller);
        }
    }
    return {
        cancelPending() {
            for (const controller of pending) controller.abort();
            pending.clear();
        },
        async listVaults({ signal, onBytesRead } = {}) {
            const payload = await authorizedFetch(endpoint(origin, "/api/account/vaults"), MAX_VAULT_API_RESPONSE_BYTES, { signal, onBytesRead });
            if (!Array.isArray(payload?.vaults)) throw new Error("INVALID_SERVER_RESPONSE");
            return payload.vaults.map((vault) => typeof vault === "string" ? vault : vault?.vaultId)
                .filter((vaultId) => typeof vaultId === "string" && VAULT_ID_PATTERN.test(vaultId))
                .map((vaultId) => ({ vaultId }));
        },
        async getVaultHeader(vaultId) {
            if (typeof vaultId !== "string" || !VAULT_ID_PATTERN.test(vaultId)) throw new Error("INVALID_VAULT_ID");
            const payload = await authorizedFetch(endpoint(origin, `/api/vaults/${encodeURIComponent(vaultId)}/header`), MAX_VAULT_API_RESPONSE_BYTES);
            const serialized = JSON.stringify(payload);
            if (serialized.length < 2 || serialized.length > 1_100_000) throw new Error("INVALID_SERVER_RESPONSE");
            return serialized;
        },
        async listVaultEntryPage(vaultId, after = null, { signal } = {}) {
            if (typeof vaultId !== "string" || !VAULT_ID_PATTERN.test(vaultId)) throw new Error("INVALID_VAULT_ID");
            if (after !== null && (typeof after !== "string" || !VAULT_ID_PATTERN.test(after))) throw new Error("INVALID_CURSOR");
            const query = after === null ? "" : `?after=${encodeURIComponent(after)}`;
            let responseBytes = 0;
            const payload = await authorizedFetch(endpoint(origin, `/api/vaults/${encodeURIComponent(vaultId)}/entries${query}`), MAX_VAULT_ENTRY_RESPONSE_BYTES, {
                signal, onBytesRead: count => { responseBytes = count; }
            });
            if (!Array.isArray(payload?.entries) || payload.entries.length > 1) throw new Error("INVALID_SERVER_RESPONSE");
            const entries = payload.entries.map((entry) => {
                if (!entry || typeof entry !== "object" || !VAULT_ID_PATTERN.test(entry.recordId)
                    || typeof entry.envelope !== "string" || entry.envelope.length < 1 || entry.envelope.length > 1_400_000
                    || !/^[A-Za-z0-9_-]+$/.test(entry.envelope)) throw new Error("INVALID_SERVER_RESPONSE");
                const revision = typeof entry.revision === "string" && /^[1-9][0-9]{0,18}$/.test(entry.revision)
                    && BigInt(entry.revision) <= 9223372036854775807n ? entry.revision : null;
                return Object.freeze({ entryId: entry.recordId, envelope: entry.envelope, ...(revision ? { revision } : {}) });
            });
            const nextAfter = payload.nextAfter;
            if (nextAfter !== null && nextAfter !== undefined && (typeof nextAfter !== "string" || !VAULT_ID_PATTERN.test(nextAfter))) throw new Error("INVALID_SERVER_RESPONSE");
            return Object.freeze({ entries, nextAfter: nextAfter ?? null, responseBytes });
        }
    };
}
